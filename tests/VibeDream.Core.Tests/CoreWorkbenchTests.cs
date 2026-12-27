using System.IO.Compression;
using VibeDream.Core.Execution;
using VibeDream.Core.IR;
using VibeDream.Core.Mods;
using VibeDream.Core.Workspace;
using Xunit;

namespace VibeDream.Core.Tests;

public sealed class CoreWorkbenchTests {
    private static string ResolveRepoModsDir() {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++) {
            string candidate = Path.Combine(dir, "mods");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "video-gen", "mod.toml"))) {
                return candidate;
            }

            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent == null) break;
            dir = parent.FullName;
        }

        throw new DirectoryNotFoundException("未能定位仓库 mods/ 目录。");
    }

    private static string CreateTempDir(string prefix) {
        string path = Path.Combine(Path.GetTempPath(), "VibeDreamTests", $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void ModRegistry_LoadsCoreAndVideoGenModAndBuiltInTemplates() {
        string modsDir = ResolveRepoModsDir();
        ModRegistryController registry = new(modsDir);

        // Core + video-gen TOML mod parsed natively via ConfigIR (code-arch / text-alchemy / ai-fsm-bt 已移除)
        Assert.True(registry.TryGetMod("core", out ModManifest? core));
        Assert.NotNull(core);
        Assert.True(core!.IsCore);
        Assert.Equal(27, core.Nodes.Count);
        Assert.Equal(5, core.Nodes.Count(n => n.Category == "行为树/组合"));
        Assert.Equal(6, core.Nodes.Count(n => n.Category == "行为树/修饰"));
        Assert.Equal(3, core.Nodes.Count(n => n.Category == "行为树/叶子"));

        Assert.True(registry.TryGetMod("video-gen", out ModManifest? videoGen));
        Assert.NotNull(videoGen);
        Assert.Contains(videoGen!.Nodes, n => n.PrototypeId == "video-gen.ref_video");

        Assert.False(registry.TryGetMod("text-alchemy", out _));
        Assert.False(registry.TryGetMod("code-arch", out _));
        Assert.False(registry.TryGetMod("ai-fsm-bt", out _));

        // Built-in root templates/ and per-mod mods/<modId>/templates/
        Assert.True(registry.TryGetTemplate("video-workflow", out TemplatePackManifest? videoTpl));
        Assert.Equal("video-gen", videoTpl!.OwnerModId);
        Assert.Contains("AI多媒体", videoTpl.Tags);

        Assert.True(registry.TryGetTemplate("blank", out TemplatePackManifest? blankTpl));
        Assert.Equal("core", blankTpl!.OwnerModId);
        Assert.Contains("基础", blankTpl.Tags);

        Assert.True(registry.TryGetTemplate("mod-authoring-workbench", out TemplatePackManifest? modAuthTpl));
        Assert.Equal("core", modAuthTpl!.OwnerModId);
        Assert.Contains("模组开发", modAuthTpl.Tags);

        Assert.True(registry.TryGetTemplate("config-studio-workbench", out TemplatePackManifest? cfgTpl));
        Assert.Equal("config-studio", cfgTpl!.OwnerModId);
        Assert.Contains("配置工程", cfgTpl.Tags);

        Assert.True(registry.TryGetTemplate("game-dev-spiral-slice", out TemplatePackManifest? gdTpl));
        Assert.Equal("game-dev", gdTpl!.OwnerModId);
        Assert.Contains("游戏开发", gdTpl.Tags);

        foreach (string stackId in new[] {
            "stack-wpf-webview2",
            "stack-photino-blazor",
            "stack-web-fullstack",
            "stack-flutter-app",
            "stack-unity-game"
        }) {
            Assert.True(registry.TryGetTemplate(stackId, out TemplatePackManifest? stackTpl));
            Assert.Equal("core", stackTpl!.OwnerModId);
            Assert.Equal("内置基础与技术栈", stackTpl.OwnerModName);
            Assert.Contains("技术栈", stackTpl.Tags);
        }

        // Project-level mod enablement isolation
        Assert.False(registry.TryGetPrototype("video-gen.ref_video", new[] { "core" }, out _));
        Assert.True(registry.TryGetPrototype("video-gen.ref_video", new[] { "core", "video-gen" }, out _));
        Assert.Empty(registry.LoadIssues);
    }

    [Fact]
    public void ModRegistry_RecordsLoadIssues_InsteadOfSwallowingBrokenTomlOrTemplate() {
        string tempMods = CreateTempDir("broken_mods");
        try {
            string badModDir = Path.Combine(tempMods, "bad-mod");
            Directory.CreateDirectory(badModDir);
            File.WriteAllText(Path.Combine(badModDir, "mod.toml"), "this is not valid [toml");

            string tplDir = Path.Combine(tempMods, "templates");
            Directory.CreateDirectory(tplDir);
            File.WriteAllText(Path.Combine(tplDir, "broken.template.json"), "{ invalid json");

            ModRegistryController registry = new(tempMods);
            Assert.Equal(2, registry.LoadIssues.Count);
            Assert.Contains(registry.LoadIssues, i => i.Kind == "mod");
            Assert.Contains(registry.LoadIssues, i => i.Kind == "template");
        }
        finally {
            if (Directory.Exists(tempMods)) Directory.Delete(tempMods, recursive: true);
        }
    }

    [Fact]
    public async Task ExecutionNode_BlackboardWrites_AutoPopulateGraphBlackboardForBehaviorTree() {
        string modsDir = ResolveRepoModsDir();
        string tempDir = CreateTempDir("dag_bb");
        try {
            ModRegistryController registry = new(modsDir);
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(tempDir, "门禁黑板实测", registry, "blank");

            Assert.True(registry.TryGetPrototype("core.execution", ws.Manifest.EnabledMods, out NodePrototypeManifest? proto));
            CanvasNodeIR gateNode = PrototypeFactoryHelper.CreateNodeFromPrototype(proto!, 100, 100, "视觉门禁");
            gateNode.Execution = new ExecutionSpecIR {
                ScriptKind = ExecutionScriptKind.PowerShell,
                ScriptContent = "$out = @{ outputKind='compare-slider'; title='门禁对比'; compareLeftPath='a.png'; compareRightPath='b.png'; blackboardWrites=@{ lastGatePassed='true'; meanDiffRgb='4.2' } }; [System.IO.File]::WriteAllText((Join-Path $env:VIBEDREAM_OUTPUT_DIR 'run_output.json'), ($out | ConvertTo-Json -Depth 4), (New-Object System.Text.UTF8Encoding($false)))",
                TimeoutMs = 15000
            };
            ws.Graph.Nodes.Add(gateNode);

            PipelineDagRunner runner = new(new ShellProcessDriver());
            ExecutionRunResult res = await runner.ExecuteSingleNodeAsync(ws.Graph, gateNode.NodeId, ws.RootDir, null, CancellationToken.None);

            Assert.True(res.Succeeded, res.Stderr);
            Assert.Equal("true", ws.Graph.Blackboard["lastGatePassed"]);
            Assert.Equal("4.2", ws.Graph.Blackboard["meanDiffRgb"]);
            Assert.NotNull(gateNode.TailAttachment);
            Assert.Equal("compare-slider", gateNode.TailAttachment!.OutputKind);
            Assert.Equal("a.png", gateNode.TailAttachment.CompareLeftPath);
            Assert.Equal("b.png", gateNode.TailAttachment.CompareRightPath);
        }
        finally {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExecutionNode_BatchScript_RunsAndProducesTailAttachment() {
        string modsDir = ResolveRepoModsDir();
        string tempDir = CreateTempDir("exec_bat");
        try {
            ModRegistryController registry = new(modsDir);
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(tempDir, "Batch实测", registry, "blank");

            Assert.True(registry.TryGetPrototype("core.execution", ws.Manifest.EnabledMods, out NodePrototypeManifest? proto));
            CanvasNodeIR execNode = PrototypeFactoryHelper.CreateNodeFromPrototype(proto!, 100, 100, "BAT执行器");
            execNode.Execution = new ExecutionSpecIR {
                ScriptKind = ExecutionScriptKind.Batch,
                ScriptContent = "@echo off\r\necho BAT_TAIL_OK_42\r\n",
                TimeoutMs = 15000
            };
            ws.Graph.Nodes.Add(execNode);

            PipelineDagRunner runner = new(new ShellProcessDriver());
            ExecutionRunResult res = await runner.ExecuteSingleNodeAsync(ws.Graph, execNode.NodeId, ws.RootDir, null, CancellationToken.None);

            Assert.True(res.Succeeded, res.Stderr);
            Assert.Equal(0, res.ExitCode);
            Assert.NotNull(execNode.TailAttachment);
            Assert.Contains("BAT_TAIL_OK_42", execNode.TailAttachment!.TextPreview);
        }
        finally {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ConfigIRModuleNode_SixTypesRoundTripAndScalarMutation() {
        string modsDir = ResolveRepoModsDir();
        string tempDir = CreateTempDir("module_ir");
        try {
            ModRegistryController registry = new(modsDir);
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(tempDir, "ModuleIR测试", registry, "blank");

            Assert.True(registry.TryGetPrototype("core.module", ws.Manifest.EnabledMods, out NodePrototypeManifest? proto));
            CanvasNodeIR modNode = PrototypeFactoryHelper.CreateNodeFromPrototype(proto!, 200, 140, "PlayerEntity");
            ConfigIR.IR starterIr = ConfigIRModuleBridge.CreateStarterClassModuleIR("PlayerEntity");
            string absIrPath = archive.SaveModuleNodeIrFile(ws.RootDir, modNode, starterIr);
            ws.Graph.Nodes.Add(modNode);
            archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph);

            Assert.True(File.Exists(absIrPath));
            Assert.True(ConfigIRModuleBridge.TryParseFromFile(absIrPath, out ConfigIR.IR? loaded, out string err), err);
            Assert.NotNull(loaded);

            List<NodeSlotIR> starterSlots = ConfigIRModuleBridge.ExtractModuleSlots(loaded!);
            Assert.Single(starterSlots);
            Assert.Contains(starterSlots, s => s.Name == "ID" && s.DataType == "String");

            // Round-trip all 6 types + vibe.widget="color" tag
            List<NodeSlotIR> customSlots = new() {
                new NodeSlotIR { Name = "Id", DataType = "String", ValuePreview = "entity_001", AllowInput = true, AllowOutput = true },
                new NodeSlotIR { Name = "Health", DataType = "Number", ValuePreview = "100", AllowInput = true, AllowOutput = true },
                new NodeSlotIR { Name = "IsActive", DataType = "Boolean", ValuePreview = "true", AllowInput = true, AllowOutput = true },
                new NodeSlotIR { Name = "PrimaryColor", DataType = "String", ValuePreview = "#7bc444", Widget = "color", AllowInput = true, AllowOutput = true },
                new NodeSlotIR { Name = "Config", DataType = "Object", AllowInput = true, AllowOutput = true, PreferredEdgeSemantic = EdgeSemanticKind.TypeAssociation },
                new NodeSlotIR { Name = "Tags", DataType = "Array", AllowInput = true, AllowOutput = true, PreferredEdgeSemantic = EdgeSemanticKind.TypeAssociation }
            };
            ConfigIR.IR richIr = ConfigIRModuleBridge.BuildIrFromModuleSlots("PlayerEntity", customSlots);
            archive.SaveModuleNodeIrFile(ws.RootDir, modNode, richIr);
            Assert.True(ConfigIRModuleBridge.TryParseFromFile(absIrPath, out ConfigIR.IR? loadedRich, out string err2), err2);
            List<NodeSlotIR> slots = ConfigIRModuleBridge.ExtractModuleSlots(loadedRich!);
            Assert.Equal(6, slots.Count);
            Assert.Contains(slots, s => s.Name == "PrimaryColor" && s.Widget == "color" && s.ValuePreview == "#7bc444");

            // Mutate scalar value and verify round-trip through workspace reopen
            NodeSlotIR healthSlot = slots.Single(s => s.Name == "Health");
            Assert.True(ConfigIRModuleBridge.TryUpdateScalarValue(loadedRich!, healthSlot.ConfigIrPath!, "250", out string setErr), setErr);
            archive.SaveModuleNodeIrFile(ws.RootDir, modNode, loadedRich!);
            archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph);

            WorkspaceOpenResult reopened = archive.OpenWorkspace(ws.RootDir);
            CanvasNodeIR reloadedNode = Assert.Single(reopened.Graph.Nodes, n => n.NodeId == modNode.NodeId);
            Assert.Contains(reloadedNode.Slots, s => s.Name == "Health" && s.ValuePreview == "250");
            Assert.Contains(reloadedNode.Slots, s => s.Name == "PrimaryColor" && s.Widget == "color");
        }
        finally {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BehaviorTreeRunner_ExplicitTrueAndFalseDualBranchRouting() {
        CanvasGraphIR graph = new() {
            GraphId = "bt_test",
            Blackboard = new Dictionary<string, string> { ["ready"] = "true" },
            Nodes = new List<CanvasNodeIR> {
                new() {
                    NodeId = "cond",
                    Title = "检查准备态",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR {
                        ControlKind = BTControlKind.Condition,
                        BlackboardKey = "ready",
                        CompareOp = "eq",
                        CompareValue = "true"
                    }
                },
                new() {
                    NodeId = "act_true",
                    Title = "执行成功分支",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR {
                        ControlKind = BTControlKind.Action,
                        WriteBlackboardKey = "branch_result",
                        WriteBlackboardValue = "WENT_TRUE"
                    }
                },
                new() {
                    NodeId = "act_false",
                    Title = "执行失败分支",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR {
                        ControlKind = BTControlKind.Action,
                        WriteBlackboardKey = "branch_result",
                        WriteBlackboardValue = "WENT_FALSE"
                    }
                }
            },
            Edges = new List<CanvasEdgeIR> {
                new() { EdgeId = "e_t", SourceNodeId = "cond", TargetNodeId = "act_true", BranchKind = EdgeBranchKind.TrueBranch },
                new() { EdgeId = "e_f", SourceNodeId = "cond", TargetNodeId = "act_false", BranchKind = EdgeBranchKind.FalseBranch }
            }
        };

        BehaviorTreeRunner runner = new();
        List<BehaviorTraceStep> trueTrace = runner.RunFromNode(graph, "cond");
        Assert.Equal(2, trueTrace.Count);
        Assert.Equal(EdgeBranchKind.TrueBranch, trueTrace[0].TakenBranch);
        Assert.Equal("act_true", trueTrace[1].NodeId);
        Assert.Equal("WENT_TRUE", graph.Blackboard["branch_result"]);

        graph.Blackboard["ready"] = "false";
        List<BehaviorTraceStep> falseTrace = runner.RunFromNode(graph, "cond");
        Assert.Equal(2, falseTrace.Count);
        Assert.Equal(EdgeBranchKind.FalseBranch, falseTrace[0].TakenBranch);
        Assert.Equal("act_false", falseTrace[1].NodeId);
        Assert.Equal("WENT_FALSE", graph.Blackboard["branch_result"]);
    }

    [Fact]
    public void WorkspaceArchive_ZipExportAndImport_ExcludesRuntimeAndPreservesModulesIr() {
        string modsDir = ResolveRepoModsDir();
        string tempDir = CreateTempDir("zip_src");
        string extractDir = CreateTempDir("zip_dst");
        string zipPath = Path.Combine(Path.GetTempPath(), "VibeDreamTests", $"archive_{Guid.NewGuid():N}.vibedream.zip");

        try {
            ModRegistryController registry = new(modsDir);
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(tempDir, "架构存档包", registry, "blank");
            Assert.True(registry.TryGetPrototype("core.module", ws.Manifest.EnabledMods, out NodePrototypeManifest? modProto));
            CanvasNodeIR mNode = PrototypeFactoryHelper.CreateNodeFromPrototype(modProto!, 120, 120, "ConfigModule");
            archive.SaveModuleNodeIrFile(ws.RootDir, mNode, ConfigIRModuleBridge.CreateStarterClassModuleIR(mNode.Title));
            ws.Graph.Nodes.Add(mNode);
            archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph);

            // Drop runtime cache file that MUST be excluded from export
            string runtimeFile = Path.Combine(ws.RootDir, ".runtime", "cache.tmp");
            Directory.CreateDirectory(Path.GetDirectoryName(runtimeFile)!);
            File.WriteAllText(runtimeFile, "do not package");

            archive.ExportWorkspaceZip(ws.RootDir, zipPath);
            Assert.True(File.Exists(zipPath));

            using (ZipArchive zip = ZipFile.OpenRead(zipPath)) {
                List<string> names = zip.Entries.Select(e => e.FullName).ToList();
                Assert.Contains("manifest.json", names);
                Assert.Contains("graph.json", names);
                Assert.Contains(names, n => n.StartsWith("modules/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".ir", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(names, n => n.StartsWith(".runtime/", StringComparison.OrdinalIgnoreCase));
            }

            WorkspaceOpenResult imported = archive.ImportWorkspaceZip(zipPath, extractDir);
            Assert.Equal("架构存档包", imported.Manifest.Title);
            Assert.Equal(ws.Graph.Nodes.Count, imported.Graph.Nodes.Count);
            Assert.Equal(ws.Graph.Edges.Count, imported.Graph.Edges.Count);
        }
        finally {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
            if (File.Exists(zipPath)) File.Delete(zipPath);
        }
    }

    [Fact]
    public void MultiCanvasWorkspace_CreatesMasterVibedreamFile_AndSupportsSwitchRenameDelete() {
        string modsDir = ResolveRepoModsDir();
        string tempDir = CreateTempDir("multi_canvas");
        try {
            ModRegistryController registry = new(modsDir);
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(tempDir, "多画布工作区", registry, "blank");

            Assert.True(File.Exists(ws.ProjectFilePath));
            Assert.EndsWith(".vibedream", ws.ProjectFilePath, StringComparison.OrdinalIgnoreCase);
            Assert.Single(ws.Manifest.Canvases);
            string firstId = ws.ActiveCanvasId;

            CanvasPageEntry second = archive.CreateCanvas(ws, "子画布A", firstId);
            Assert.Equal(second.CanvasId, ws.ActiveCanvasId);
            Assert.Equal(2, WorkspaceArchiveController.FlattenCanvases(ws.Manifest.Canvases).Count);

            Assert.True(archive.RenameCanvas(ws, second.CanvasId, "重命名画布"));
            WorkspaceOpenResult switched = archive.SwitchCanvas(ws, firstId);
            Assert.Equal(firstId, switched.ActiveCanvasId);
            Assert.Contains(WorkspaceArchiveController.FlattenCanvases(switched.Manifest.Canvases), c => c.Title == "重命名画布");

            Assert.True(archive.DeleteCanvas(switched, second.CanvasId));
            Assert.Single(WorkspaceArchiveController.FlattenCanvases(switched.Manifest.Canvases));
            // Cannot delete the last remaining canvas
            Assert.False(archive.DeleteCanvas(switched, firstId));
        }
        finally {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BehaviorTreeRunner_SupportsMomosCompositesDecoratorsAndSubTree() {
        CanvasGraphIR graph = new() {
            GraphId = "momos_bt_full",
            Blackboard = new Dictionary<string, string> { ["ok"] = "true" },
            Nodes = new List<CanvasNodeIR> {
                new() {
                    NodeId = "root_seq",
                    Title = "根顺序",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.Sequence }
                },
                new() {
                    NodeId = "inv",
                    Title = "取反器",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.Inverter }
                },
                new() {
                    NodeId = "failer",
                    Title = "恒失败",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.Failer }
                },
                new() {
                    NodeId = "rep",
                    Title = "重复2次",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Y = 100,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.Repeater, RepeatCount = 2 }
                },
                new() {
                    NodeId = "act_inc",
                    Title = "写黑板",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR {
                        ControlKind = BTControlKind.Action,
                        WriteBlackboardKey = "ran",
                        WriteBlackboardValue = "yes"
                    }
                },
                new() {
                    NodeId = "sub",
                    Title = "调用子画布",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Y = 200,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.SubTree, SubTreeId = "canvas_sub" }
                }
            },
            Edges = new List<CanvasEdgeIR> {
                new() { EdgeId = "e1", SourceNodeId = "root_seq", TargetNodeId = "inv" },
                new() { EdgeId = "e2", SourceNodeId = "inv", TargetNodeId = "failer" },
                new() { EdgeId = "e3", SourceNodeId = "root_seq", TargetNodeId = "rep" },
                new() { EdgeId = "e4", SourceNodeId = "rep", TargetNodeId = "act_inc" },
                new() { EdgeId = "e5", SourceNodeId = "root_seq", TargetNodeId = "sub" }
            }
        };

        CanvasGraphIR subCanvas = new() {
            GraphId = "canvas_sub",
            Nodes = new List<CanvasNodeIR> {
                new() {
                    NodeId = "sub_act",
                    Title = "子树动作",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.Action, OpName = "SubOk" }
                }
            }
        };

        BehaviorTreeRunner runner = new();
        List<BehaviorTraceStep> trace = runner.RunFromNode(graph, "root_seq", id => id == "canvas_sub" ? subCanvas : null);

        Assert.Equal(BTExecutionState.Success, graph.Nodes.Single(n => n.NodeId == "root_seq").ExecutionState);
        Assert.Equal(BTExecutionState.Success, graph.Nodes.Single(n => n.NodeId == "inv").ExecutionState);
        Assert.Equal(BTExecutionState.Failure, graph.Nodes.Single(n => n.NodeId == "failer").ExecutionState);
        Assert.Equal("yes", graph.Blackboard["ran"]);
        Assert.Equal(2, trace.Count(t => t.NodeId == "act_inc"));
        Assert.Contains(trace, t => t.NodeId == "sub" && t.ResultState == BTExecutionState.Success);
    }

    [Fact]
    public void ModRegistry_LoadsDeclarativeProfilesJson_AndTimeoutMsFromModToml() {
        string tempMods = CreateTempDir("declarative_profiles");
        try {
            string modDir = Path.Combine(tempMods, "demo-video");
            string profilesDir = Path.Combine(modDir, "profiles");
            Directory.CreateDirectory(profilesDir);

            File.WriteAllText(Path.Combine(modDir, "mod.toml"), """
[mod]
id = "demo-video"
name = "声明式视频模组"
version = "1.0.0"

[[settings]]
key = "python_exe"
label = "Python 路径"
type = "file"
env_var = "VIBEDREAM_PYTHON_EXE"
default = "python"
description = "本机 Python 路径"

[[nodes]]
id = "demo-video.gen"
display_name = "生成视频"
extends = "ExecutionContainer"
timeout_ms = "1200000"
default_profile_id = "local_480p"
inline_script = "Write-Output ok"
""");

            File.WriteAllText(Path.Combine(profilesDir, "index.json"), """
{
  "schema_version": "1.0",
  "mod_id": "demo-video",
  "default_profile_id": "local_480p",
  "profiles": [
    {
      "id": "local_480p",
      "name": "本机 480p",
      "file": "local_480p.json",
      "provider_id": "local_gpu",
      "category": "video",
      "status": "ready"
    }
  ]
}
""");

            File.WriteAllText(Path.Combine(profilesDir, "local_480p.json"), """
{
  "id": "local_480p",
  "name": "本机 480p 稳定版",
  "estimated_runtime_sec": 720,
  "default_ref_media_count": 3,
  "input_limits": {
    "image": 3,
    "video": 0,
    "text": 2
  },
  "parameters": {
    "resolution": "480p",
    "duration": "5s"
  },
  "options": {
    "duration": ["3s", "5s", "6.5s"],
    "mode": ["auto", "ref2va"]
  }
}
""");

            ModRegistryController registry = new(tempMods);
            Assert.Empty(registry.LoadIssues);
            Assert.True(registry.TryGetMod("demo-video", out ModManifest? mod));
            Assert.NotNull(mod);
            Assert.Equal("local_480p", mod!.DefaultProfileId);
            Assert.Single(mod.Profiles);

            ModExecutionProfile p = mod.Profiles[0];
            Assert.Equal("本机 480p 稳定版", p.Name);
            Assert.Equal(720, p.EstimatedRuntimeSec);
            Assert.Equal(3, p.DefaultRefMediaCount);
            Assert.Equal("480p", p.Parameters["resolution"]);
            Assert.Equal(new[] { "3s", "5s", "6.5s" }, p.Options["duration"]);
            Assert.Equal(3, p.InputLimits["image"]);
            Assert.Equal(0, p.InputLimits["video"]);
            Assert.Equal(2, p.InputLimits["text"]);

            ModSettingField setting = Assert.Single(mod.SettingsSchema);
            Assert.Equal("python_exe", setting.Key);
            Assert.Equal("VIBEDREAM_PYTHON_EXE", setting.EnvVar);

            NodePrototypeManifest proto = Assert.Single(mod.Nodes);
            Assert.Equal(1_200_000, proto.TimeoutMs);
            Assert.Equal("local_480p", proto.DefaultProfileId);
            Assert.Equal(modDir, registry.ResolveModRootDirectory("demo-video"));

            CanvasNodeIR created = PrototypeFactoryHelper.CreateNodeFromPrototype(proto, 0, 0);
            Assert.Equal(1_200_000, created.Execution!.TimeoutMs);
            Assert.Equal("local_480p", created.Execution.ModelPresetId);
        }
        finally {
            if (Directory.Exists(tempMods)) Directory.Delete(tempMods, recursive: true);
        }
    }

    [Fact]
    public async Task ExecutionDriver_PassesComposerPayloadAndModDir_AndParsesStructuredProgress() {
        string tempWs = CreateTempDir("exec_progress_ws");
        string fakeModDir = CreateTempDir("fake_mod_dir");
        try {
            CanvasGraphIR graph = new() {
                GraphId = "g_prog",
                Nodes = new List<CanvasNodeIR> {
                    new() {
                        NodeId = "n_vid",
                        ModId = "video-gen",
                        PrototypeId = "video-gen.ref_video",
                        PrimitiveKind = NodePrimitiveKind.ExecutionContainer,
                        Title = "测试视频执行",
                        Execution = new ExecutionSpecIR {
                            ScriptKind = ExecutionScriptKind.PowerShell,
                            ModelPresetId = "h3_local_480p",
                            ConfigProfileName = "MiniMax-H3 本机 480p",
                            PromptText = "黄昏阳台微风推进",
                            TimeoutMs = 0, // 0 = 不限时
                            Parameters = new Dictionary<string, string> {
                                ["resolution"] = "480p",
                                ["duration"] = "5s"
                            },
                            ScriptContent = """
$payload = Get-Content -LiteralPath $env:VIBEDREAM_INPUT_JSON -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Output 'VIBEDREAM_PROGRESS:{"percent":42,"stage":"sampling","step":2,"totalSteps":4,"message":"采样中","jobId":"job_42"}'
$summary = "MOD=$($env:VIBEDREAM_MOD_DIR)|PROMPT=$($payload.execution.promptText)|PRESET=$($payload.execution.modelPresetId)|RES=$($payload.execution.parameters.resolution)"
$outObj = @{ outputKind = 'video'; title = '生成视频'; textPreview = $summary; fileRelativePath = 'assets/out.mp4' }
$outPath = Join-Path $env:VIBEDREAM_OUTPUT_DIR 'run_output.json'
[System.IO.File]::WriteAllText($outPath, ($outObj | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
Write-Output $summary
"""
                        }
                    }
                }
            };

            List<ExecutionProgressEvent> progressEvents = new();
            PipelineDagRunner runner = new(new ShellProcessDriver(), modId => modId == "video-gen" ? fakeModDir : null);
            ExecutionRunResult res = await runner.ExecuteSingleNodeAsync(
                graph,
                "n_vid",
                tempWs,
                null,
                CancellationToken.None,
                ev => progressEvents.Add(ev));

            Assert.True(res.Succeeded, res.Stderr);
            Assert.Single(progressEvents);
            Assert.Equal(42, progressEvents[0].Percent);
            Assert.Equal("sampling", progressEvents[0].Stage);
            Assert.Equal(2, progressEvents[0].Step);
            Assert.Equal(4, progressEvents[0].TotalSteps);
            Assert.Equal("job_42", progressEvents[0].JobId);

            CanvasNodeIR node = graph.Nodes[0];
            Assert.NotNull(node.TailAttachment);
            Assert.Equal("video", node.TailAttachment!.OutputKind);
            Assert.Equal("assets/out.mp4", node.TailAttachment.FileRelativePath);
            Assert.Contains($"MOD={fakeModDir}", node.TailAttachment.TextPreview);
            Assert.Contains("PROMPT=黄昏阳台微风推进", node.TailAttachment.TextPreview);
            Assert.Contains("PRESET=h3_local_480p", node.TailAttachment.TextPreview);
            Assert.Contains("RES=480p", node.TailAttachment.TextPreview);
        }
        finally {
            if (Directory.Exists(tempWs)) Directory.Delete(tempWs, recursive: true);
            if (Directory.Exists(fakeModDir)) Directory.Delete(fakeModDir, recursive: true);
        }
    }
}
