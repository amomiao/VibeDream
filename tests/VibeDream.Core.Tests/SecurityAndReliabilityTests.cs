using System.IO.Compression;
using System.Text;
using VibeDream.Core.Execution;
using VibeDream.Core.Helpers;
using VibeDream.Core.IR;
using VibeDream.Core.Mods;
using VibeDream.Core.Workspace;
using Xunit;

namespace VibeDream.Core.Tests;

/// <summary>
/// 针对 VD-002 ~ VD-010 & VD-014 的安全边界、跨平台执行、ZIP 防护与行为树回归测试套件。
/// </summary>
public sealed class SecurityAndReliabilityTests {
    private static string CreateTempDir(string prefix) {
        string path = Path.Combine(Path.GetTempPath(), "VibeDreamSecTests", $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public async Task VD002_PipelineDagRunner_RejectsExternalFileContainerPath() {
        string wsDir = CreateTempDir("ws_ext_file");
        string outsideFile = Path.Combine(Path.GetTempPath(), $"outside_secret_{Guid.NewGuid():N}.txt");
        try {
            File.WriteAllText(outsideFile, "TOP_SECRET_OUTSIDE");
            CanvasGraphIR graph = new() {
                GraphId = "g1",
                Nodes = new List<CanvasNodeIR> {
                    new() {
                        NodeId = "file_node",
                        Title = "越界文件",
                        PrimitiveKind = NodePrimitiveKind.FileContainer,
                        FileSubKind = FileMediaSubKind.Text,
                        FilePath = outsideFile
                    },
                    new() {
                        NodeId = "exec_node",
                        Title = "执行节点",
                        PrimitiveKind = NodePrimitiveKind.ExecutionContainer,
                        Execution = new ExecutionSpecIR {
                            ScriptKind = ExecutionScriptKind.Python,
                            ScriptContent = "print('should not run')"
                        }
                    }
                },
                Edges = new List<CanvasEdgeIR> {
                    new() { EdgeId = "e1", SourceNodeId = "file_node", TargetNodeId = "exec_node" }
                }
            };

            PipelineDagRunner runner = new(new ShellProcessDriver());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                runner.ExecuteSingleNodeAsync(graph, "exec_node", wsDir, null, CancellationToken.None));
        }
        finally {
            if (Directory.Exists(wsDir)) Directory.Delete(wsDir, recursive: true);
            if (File.Exists(outsideFile)) File.Delete(outsideFile);
        }
    }

    [Fact]
    public async Task VD002_ShellProcessDriver_RejectsExternalAndTraversalScriptPaths() {
        string wsDir = CreateTempDir("ws_ext_script");
        string outsideScript = Path.Combine(Path.GetTempPath(), $"outside_script_{Guid.NewGuid():N}.py");
        try {
            File.WriteAllText(outsideScript, "print('pwned')");
            ShellProcessDriver driver = new();
            CanvasNodeIR node = new() {
                NodeId = "exec_ext",
                PrimitiveKind = NodePrimitiveKind.ExecutionContainer,
                Execution = new ExecutionSpecIR {
                    ScriptKind = ExecutionScriptKind.Python,
                    ScriptFilePath = outsideScript
                }
            };
            ExecutionInputPayload payload = new() { WorkspaceRoot = wsDir };

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                driver.ExecuteAsync(node, payload, Path.Combine(wsDir, ".runtime", "run1"), null, CancellationToken.None));

            node.Execution.ScriptFilePath = "../../outside.py";
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                driver.ExecuteAsync(node, payload, Path.Combine(wsDir, ".runtime", "run2"), null, CancellationToken.None));
        }
        finally {
            if (Directory.Exists(wsDir)) Directory.Delete(wsDir, recursive: true);
            if (File.Exists(outsideScript)) File.Delete(outsideScript);
        }
    }

    [Fact]
    public void VD004_ImportWorkspaceZip_EnforcesEntryAndByteLimitsAndCleansUp() {
        string tempRoot = CreateTempDir("zip_bomb");
        string zipPath = Path.Combine(tempRoot, "too_many.zip");
        string extractDir = Path.Combine(tempRoot, "extracted");
        try {
            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create)) {
                for (int i = 0; i < 6; i++) {
                    ZipArchiveEntry e = zip.CreateEntry($"file_{i}.txt");
                    using StreamWriter w = new(e.Open(), Encoding.UTF8);
                    w.Write("0123456789");
                }
            }

            WorkspaceArchiveController archive = new();
            Assert.Throws<InvalidOperationException>(() =>
                archive.ImportWorkspaceZip(zipPath, extractDir, maxEntries: 3));
            Assert.False(Directory.Exists(extractDir));

            Assert.Throws<InvalidOperationException>(() =>
                archive.ImportWorkspaceZip(zipPath, extractDir, maxEntries: 100, maxSingleFileBytes: 5));
            Assert.False(Directory.Exists(extractDir));
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void VD005_InstallModZip_SucceedsWithTrailingSlashAndBlocksZipSlip() {
        string tempRoot = CreateTempDir("mod_zip_slash");
        string zipPath = Path.Combine(tempRoot, "sample-mod.zip");
        string targetModsDir = Path.Combine(tempRoot, "mods") + Path.DirectorySeparatorChar;
        try {
            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create)) {
                ZipArchiveEntry modToml = zip.CreateEntry("demo-mod/mod.toml");
                using (StreamWriter w = new(modToml.Open(), Encoding.UTF8)) {
                    w.WriteLine("[mod]");
                    w.WriteLine("id = \"demo-mod\"");
                    w.WriteLine("name = \"Demo Mod\"");
                    w.WriteLine("version = \"1.0.0\"");
                }

                ZipArchiveEntry evil = zip.CreateEntry("../evil.txt");
                using (StreamWriter w = new(evil.Open(), Encoding.UTF8)) {
                    w.Write("escaped");
                }
            }

            ModRegistryController registry = new(targetModsDir);
            (List<string> installedMods, _) = registry.InstallModZip(zipPath, targetModsDir);

            Assert.Contains("demo-mod", installedMods);
            Assert.True(registry.TryGetMod("demo-mod", out _));
            Assert.False(File.Exists(Path.Combine(tempRoot, "evil.txt")));
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void VD007_ExportWorkspaceZip_InsideWorkspaceRoot_DoesNotCrashOrSelfInclude() {
        string wsDir = CreateTempDir("export_self");
        try {
            ModRegistryController registry = new();
            WorkspaceArchiveController archive = new();
            archive.CreateWorkspace(wsDir, "自导出测试", registry, "blank");

            string selfZip = Path.Combine(wsDir, "backup_inside.zip");
            archive.ExportWorkspaceZip(wsDir, selfZip);

            Assert.True(File.Exists(selfZip));
            using ZipArchive zip = ZipFile.OpenRead(selfZip);
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("backup_inside.zip", StringComparison.OrdinalIgnoreCase));
        }
        finally {
            if (Directory.Exists(wsDir)) Directory.Delete(wsDir, recursive: true);
        }
    }

    [Fact]
    public void VD009_BehaviorTreeRunner_TimeoutAndSubTree_BehaveAccurately() {
        BehaviorTreeRunner runner = new();

        // 1. Missing SubTree returns Failure
        CanvasGraphIR missingSubGraph = new() {
            GraphId = "main",
            Nodes = new List<CanvasNodeIR> {
                new() {
                    NodeId = "st1",
                    Title = "缺失子树",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.SubTree, SubTreeId = "nonexistent_canvas" }
                }
            }
        };
        List<BehaviorTraceStep> missingTrace = runner.RunFromNode(missingSubGraph, "st1", _ => null);
        Assert.Single(missingTrace);
        Assert.Equal(BTExecutionState.Failure, missingTrace[0].ResultState);

        // 2. Existing SubTree executes child action & shares blackboard
        CanvasGraphIR childGraph = new() {
            GraphId = "child_canvas",
            Nodes = new List<CanvasNodeIR> {
                new() {
                    NodeId = "child_act",
                    Title = "子树动作",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR {
                        ControlKind = BTControlKind.Action,
                        WriteBlackboardKey = "from_sub",
                        WriteBlackboardValue = "ok_42"
                    }
                }
            }
        };
        missingSubGraph.Nodes[0].Behavior!.SubTreeId = "child_canvas";
        List<BehaviorTraceStep> okTrace = runner.RunFromNode(missingSubGraph, "st1", id => id == "child_canvas" ? childGraph : null);
        Assert.Equal("ok_42", missingSubGraph.Blackboard["from_sub"]);
        Assert.Equal(BTExecutionState.Success, okTrace[^1].ResultState);

        // 3. Timeout with expired elapsed start timestamp returns Failure
        CanvasGraphIR toGraph = new() {
            GraphId = "to_main",
            Blackboard = new Dictionary<string, string> {
                ["_bt_to_to1"] = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 5000).ToString()
            },
            Nodes = new List<CanvasNodeIR> {
                new() {
                    NodeId = "to1",
                    Title = "超时守卫",
                    PrimitiveKind = NodePrimitiveKind.BehaviorContainer,
                    Behavior = new BehaviorSpecIR { ControlKind = BTControlKind.Timeout, DurationSec = 1.0 }
                }
            }
        };
        List<BehaviorTraceStep> toTrace = runner.RunFromNode(toGraph, "to1");
        Assert.Single(toTrace);
        Assert.Equal(BTExecutionState.Failure, toTrace[0].ResultState);
    }

    [Fact]
    public void VD014_ExplainableContextHelper_And_MountTemplateAsCanvas_Coverage() {
        string wsDir = CreateTempDir("mount_explain");
        try {
            ModRegistryController registry = new();
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(wsDir, "解释器实测", registry, "blank");
            string summary = ExplainableContextHelper.BuildGraphSummary(ws.Manifest, ws.Graph);
            Assert.Contains("解释器实测", summary);
        }
        finally {
            if (Directory.Exists(wsDir)) Directory.Delete(wsDir, recursive: true);
        }
    }

    [Fact]
    public void ISSUE021_ModSearchPathResolver_And_SlotWidgetTags_And_SubCanvases_And_SeedOverrides() {
        string tempRoot = CreateTempDir("issue021_e2e");
        string builtinDir = Path.Combine(tempRoot, "builtin_mods");
        string userDir = Path.Combine(tempRoot, "user_mods");
        string wsDir = Path.Combine(tempRoot, "ws");
        try {
            // 1. Builtin mod with version 1.0.0, overridden by User mod with version 2.0.0 + widget="color" + custom tags
            string bMod = Path.Combine(builtinDir, "custom-kit");
            Directory.CreateDirectory(bMod);
            File.WriteAllText(Path.Combine(bMod, "mod.toml"), """
[mod]
id = "custom-kit"
name = "Custom Kit Builtin"
version = "1.0.0"
""");

            string uMod = Path.Combine(userDir, "custom-kit");
            Directory.CreateDirectory(uMod);
            File.WriteAllText(Path.Combine(uMod, "mod.toml"), """
[mod]
id = "custom-kit"
name = "Custom Kit User Override"
version = "2.0.0"

[[nodes]]
id = "custom-kit.palette"
display_name = "调色板模块"
extends = "ModuleContainer"
flow_mode = "None"

[[nodes.slots]]
id = "accent"
name = "主强调色"
direction = "both"
data_type = "String"
default_value = "#F59E0B"
widget = "color"

[nodes.slots.tags]
"vibe.group" = "theme"
""");

            string tplDir = Path.Combine(userDir, "templates");
            Directory.CreateDirectory(tplDir);
            File.WriteAllText(Path.Combine(tplDir, "sub-ref.template.json"), """
{
  "templateId": "sub-ref",
  "name": "引用子模板",
  "requiredMods": ["core", "custom-kit"],
  "seedNodes": [
    {
      "refKey": "sub_pal",
      "prototypeId": "custom-kit.palette",
      "title": "子画布色板",
      "x": 50,
      "y": 50,
      "slotOverrides": { "accent": "#38BDF8" }
    }
  ],
  "seedEdges": []
}
""");
            File.WriteAllText(Path.Combine(tplDir, "parent-multi.template.json"), """
{
  "templateId": "parent-multi",
  "name": "主画布含子画布模板",
  "requiredMods": ["core", "custom-kit"],
  "seedNodes": [
    {
      "refKey": "pal",
      "prototypeId": "custom-kit.palette",
      "title": "主画布色板",
      "x": 100,
      "y": 100,
      "slotOverrides": { "accent": "#7bc444" }
    },
    {
      "refKey": "gate",
      "prototypeId": "core.bt.condition",
      "title": "视觉门禁",
      "x": 400,
      "y": 100,
      "behaviorOverrides": {
        "blackboardKey": "lookdev_passed",
        "compareOp": "eq",
        "compareValue": "true",
        "intentExpression": "前端视觉通过才进入后端"
      }
    }
  ],
  "seedEdges": [
    { "sourceRefKey": "pal", "targetRefKey": "gate", "label": "色板输入" }
  ],
  "subCanvases": [
    {
      "canvasKey": "inline_sub",
      "title": "内联里程碑子画布",
      "seedNodes": [
        { "refKey": "t1", "prototypeId": "core.text", "title": "阶段一", "x": 40, "y": 40, "textContent": "Loop 0" }
      ],
      "seedEdges": []
    },
    {
      "canvasKey": "mounted_sub",
      "title": "引用模板挂载子画布",
      "mountTemplateId": "sub-ref"
    }
  ]
}
""");

            string[] roots = ModSearchPathResolver.ResolveSearchRoots(builtinDir, userDir, includeUserMods: true);
            ModRegistryController registry = new(roots);

            Assert.True(registry.TryGetMod("custom-kit", out ModManifest? loadedMod));
            Assert.Equal("2.0.0", loadedMod!.Version);
            Assert.Equal("user", loadedMod.SourceScope);

            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(wsDir, "ISSUE021实测", registry, "parent-multi");

            // 主画布应保持激活，且其下自动挂载 2 张子画布（总计 3 张画布）
            Assert.Single(ws.Manifest.Canvases);
            Assert.Equal(2, ws.Manifest.Canvases[0].Children.Count);
            Assert.Equal(ws.Manifest.Canvases[0].CanvasId, ws.ActiveCanvasId);

            // 回归验证：重新从磁盘打开工作区，manifest.json / *.vibedream 中的 activeCanvasId 必须依然为主画布
            WorkspaceOpenResult reopened = archive.OpenWorkspace(wsDir);
            Assert.Equal(ws.Manifest.Canvases[0].CanvasId, reopened.ActiveCanvasId);
            Assert.Equal(ws.Manifest.Canvases[0].CanvasId, reopened.Manifest.ActiveCanvasId);
            Assert.Equal(2, reopened.Graph.Nodes.Count);

            // 验证 SlotOverrides + widget="color" + custom tags 写入 .ir
            CanvasNodeIR palNode = Assert.Single(ws.Graph.Nodes, n => n.PrototypeId == "custom-kit.palette");
            Assert.Contains(palNode.Slots, s => s.Name == "主强调色" && s.ValuePreview == "#7bc444" && s.Widget == "color");
            string irText = File.ReadAllText(Path.Combine(ws.RootDir, palNode.ConfigIrFilePath!));
            Assert.Contains("vibe.widget = \"color\"", irText);
            Assert.Contains("vibe.group = \"theme\"", irText);

            // 验证 BehaviorOverrides
            CanvasNodeIR gateNode = Assert.Single(ws.Graph.Nodes, n => n.PrototypeId == "core.bt.condition");
            Assert.Equal("lookdev_passed", gateNode.Behavior!.BlackboardKey);
            Assert.Equal("前端视觉通过才进入后端", gateNode.Behavior.IntentExpression);

            // 验证通过 mountTemplateId 自动实例化的子画布内容
            CanvasPageEntry mountedSub = ws.Manifest.Canvases[0].Children[1];
            WorkspaceOpenResult switchedSub = archive.SwitchCanvas(ws, mountedSub.CanvasId);
            CanvasNodeIR subPal = Assert.Single(switchedSub.Graph.Nodes, n => n.PrototypeId == "custom-kit.palette");
            Assert.Contains(subPal.Slots, s => s.ValuePreview == "#38BDF8" && s.Widget == "color");
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ISSUE022_FiveCorePrimitives_HumanGate_Folder_GroupExplain_Checklist_Portal() {
        string wsDir = CreateTempDir("issue022_core5");
        string boundDir = CreateTempDir("issue022_projdir");
        try {
            ModRegistryController registry = new();
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(wsDir, "ISSUE022五原语实测", registry, "blank");
            string mainCanvasId = ws.ActiveCanvasId;
            CanvasPageEntry childCanvas = archive.CreateCanvas(ws, "子画布LookDev", mainCanvasId);
            ws = archive.SwitchCanvas(ws, mainCanvasId);

            Assert.True(registry.TryGetPrototype("core.group", ws.Manifest.EnabledMods, out NodePrototypeManifest? grpProto));
            Assert.True(registry.TryGetPrototype("core.human_gate", ws.Manifest.EnabledMods, out NodePrototypeManifest? gateProto));
            Assert.True(registry.TryGetPrototype("core.file.folder", ws.Manifest.EnabledMods, out NodePrototypeManifest? dirProto));
            Assert.True(registry.TryGetPrototype("core.checklist", ws.Manifest.EnabledMods, out NodePrototypeManifest? chkProto));
            Assert.True(registry.TryGetPrototype("core.canvas_portal", ws.Manifest.EnabledMods, out NodePrototypeManifest? portalProto));

            CanvasNodeIR groupNode = PrototypeFactoryHelper.CreateNodeFromPrototype(grpProto!, 0, 0, "Loop 0 审图阶段");
            groupNode.Width = 900;
            groupNode.Height = 500;
            groupNode.Group!.StageTag = "Loop 0";

            CanvasNodeIR gateNode = PrototypeFactoryHelper.CreateNodeFromPrototype(gateProto!, 100, 100, "视觉放行门禁");
            gateNode.HumanGate!.WriteBlackboardKey = "lookdev_ok";

            CanvasNodeIR folderNode = PrototypeFactoryHelper.CreateNodeFromPrototype(dirProto!, 100, 300, "游戏工程目录");
            folderNode.FilePath = boundDir;
            folderNode.FolderFileCount = 3;

            CanvasNodeIR checklistNode = PrototypeFactoryHelper.CreateNodeFromPrototype(chkProto!, 450, 100, "实机验收清单");
            checklistNode.Checklist![0].Status = "verified_live";
            checklistNode.Checklist[0].Note = "60fps实测通过";

            CanvasNodeIR portalNode = PrototypeFactoryHelper.CreateNodeFromPrototype(portalProto!, 450, 340, "钻入LookDev子画布");
            portalNode.TargetCanvasId = childCanvas.CanvasId;

            ws.Graph.Nodes.AddRange(new[] { groupNode, gateNode, folderNode, checklistNode, portalNode });

            // 1. HumanGate: pause_for_human + pending -> Running; auto_pass -> Success + blackboard="true"
            PipelineDagRunner runner = new(new ShellProcessDriver());
            ExecutionRunResult pendingRes = await runner.ExecuteSingleNodeAsync(ws.Graph, gateNode.NodeId, ws.RootDir, null, CancellationToken.None);
            Assert.False(pendingRes.Succeeded);
            Assert.Equal(BTExecutionState.Running, gateNode.ExecutionState);

            gateNode.HumanGate.GateMode = "auto_pass";
            ExecutionRunResult autoRes = await runner.ExecuteSingleNodeAsync(ws.Graph, gateNode.NodeId, ws.RootDir, null, CancellationToken.None);
            Assert.True(autoRes.Succeeded);
            Assert.Equal("true", ws.Graph.Blackboard["lookdev_ok"]);

            // 2. ExplainableContextHelper: Group sectioning + Portal path + Checklist items
            string summary = ExplainableContextHelper.BuildGraphSummary(ws.Manifest, ws.Graph);
            Assert.Contains("### 阶段分组: Loop 0 审图阶段 [Loop 0]", summary);
            Assert.Contains("子画布LookDev", summary);
            Assert.Contains("[verified_live]", summary);
            Assert.Contains(boundDir, summary);

            // 3. Checklist Markdown Export
            string md = ExplainableContextHelper.BuildChecklistMarkdown(checklistNode);
            Assert.Contains("✅ 已实测", md);
            Assert.Contains("60fps实测通过", md);
        }
        finally {
            if (Directory.Exists(wsDir)) Directory.Delete(wsDir, recursive: true);
            if (Directory.Exists(boundDir)) Directory.Delete(boundDir, recursive: true);
        }
    }

    [Fact]
    public void ISSUE023_ReadOnlyRoots_ContentSlice_MermaidDocExport_And_GraphPatchLayout() {
        string wsDir = CreateTempDir("issue023_ws");
        string roDir = CreateTempDir("issue023_ro");
        string unauthDir = CreateTempDir("issue023_unauth");
        try {
            string roFile = Path.Combine(roDir, "spec.md");
            string unauthFile = Path.Combine(unauthDir, "secret.md");
            File.WriteAllText(roFile, "# 总纲\nintro\n## 架构设计\nlayer A\nlayer B\n## 验收\ndone");
            File.WriteAllText(unauthFile, "NO ACCESS");

            // 1. Controlled read-only whitelist
            Assert.True(FileHashWatchHelper.IsPathAllowedForRead(wsDir, new[] { roDir }, roFile));
            Assert.False(FileHashWatchHelper.IsPathAllowedForRead(wsDir, new[] { roDir }, unauthFile));
            Assert.False(FileHashWatchHelper.IsPathInsideRoot(wsDir, roFile));

            // 2. Content slicing (#L2-L4 and #Heading)
            string full = File.ReadAllText(roFile);
            string lineSlice = FileHashWatchHelper.ExtractContentSlice(full, "#L2-L4");
            Assert.Contains("intro", lineSlice);
            Assert.Contains("layer A", lineSlice);
            Assert.DoesNotContain("done", lineSlice);

            string headingSlice = FileHashWatchHelper.ExtractContentSlice(full, "#架构设计");
            Assert.Contains("layer A", headingSlice);
            Assert.Contains("layer B", headingSlice);
            Assert.DoesNotContain("验收", headingSlice);

            // 3. ApplyGraphPatch with allowedReadOnlyRoots + group + ref/bidirectional edges
            ModRegistryController registry = new();
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(wsDir, "ISSUE023文档画布", registry, "blank");

            string patchJson = $$"""
{
  "allowedReadOnlyRoots": [{{System.Text.Json.JsonSerializer.Serialize(roDir)}}],
  "addNodes": [
    { "refKey": "g1", "prototypeId": "core.group", "title": "架构组", "x": 0, "y": 0, "width": 800, "height": 420 },
    { "refKey": "n1", "prototypeId": "core.text", "title": "说明A", "x": 100, "y": 100, "textContent": "# 标题\n> [!NOTE] 提示" },
    { "refKey": "n2", "prototypeId": "core.text", "title": "说明B", "x": 110, "y": 110, "textContent": "引用内容", "sourceRef": "spec.md#L1-L4", "contentSliceAnchor": "#L1-L4" },
    { "refKey": "n3", "prototypeId": "core.text", "title": "独立节点", "x": 950, "y": 120, "textContent": "外部" }
  ],
  "addEdges": [
    { "sourceRefKey": "n1", "targetRefKey": "n2", "semanticKind": "reference", "label": "参考" },
    { "sourceRefKey": "n2", "targetRefKey": "n3", "semanticKind": "bidirectional", "label": "双向" }
  ]
}
""";
            CanvasLayoutAndPatchHelper.PatchApplyResult patchRes =
                CanvasLayoutAndPatchHelper.ApplyGraphPatch(ws, registry, archive, patchJson);
            Assert.Equal(4, patchRes.AddedNodes);
            Assert.Equal(2, patchRes.AddedEdges);
            Assert.Contains(Path.GetFullPath(roDir), ws.Manifest.AllowedReadOnlyRoots);

            // 4. AutoLayoutCanvas (LR, respectGroups=true) should separate n1 and n2 and wrap g1
            CanvasLayoutAndPatchHelper.AutoLayoutCanvas(ws.Graph, "LR", respectGroups: true);
            CanvasNodeIR g1 = Assert.Single(ws.Graph.Nodes, n => n.Title == "架构组");
            CanvasNodeIR n1 = Assert.Single(ws.Graph.Nodes, n => n.Title == "说明A");
            CanvasNodeIR n2 = Assert.Single(ws.Graph.Nodes, n => n.Title == "说明B");
            Assert.True(n2.X > n1.X);
            Assert.True(g1.Width >= (n2.X + n2.Width) - g1.X);

            // 5. BuildMermaidDocumentMarkdown includes mermaid fence, subgraph, -.-> and <-->
            string docMd = ExplainableContextHelper.BuildMermaidDocumentMarkdown(ws.Manifest, ws.Graph);
            Assert.Contains("```mermaid", docMd);
            Assert.Contains("subgraph G1[\"架构组\"]", docMd);
            Assert.Contains("-.->", docMd);
            Assert.Contains("<-->", docMd);
            Assert.Contains("spec.md#L1-L4", docMd);
        }
        finally {
            if (Directory.Exists(wsDir)) Directory.Delete(wsDir, recursive: true);
            if (Directory.Exists(roDir)) Directory.Delete(roDir, recursive: true);
            if (Directory.Exists(unauthDir)) Directory.Delete(unauthDir, recursive: true);
        }
    }

    [Fact]
    public void ConfigStudio_ReverseAndForward_Workflow_And_IdempotentUpsert() {
        string tempRoot = CreateTempDir("cfg_studio_core");
        string srcDir = Path.Combine(tempRoot, "defs");
        string outDir = Path.Combine(tempRoot, "out");
        string wsDir = Path.Combine(tempRoot, "ws");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(outDir);
        try {
            // Two TOML files mimicking [[items]] collection with nested inline table
            File.WriteAllText(Path.Combine(srcDir, "core_units.unit.s.toml"), """
schema_version = 1

[[items]]
id = "unit_a"
hp = 100
cost = { wood = 10, stone = 5 }

[[items]]
id = "unit_b"
hp = 180
tag_color = "#38BDF8"
cost = { wood = 20 }
""");

            // 1. Scan
            ConfigIrWorkflowFacade.ScanResult scan = ConfigIrWorkflowFacade.ScanDirectory(srcDir);
            Assert.Equal(1, scan.ValidFiles);
            Assert.Equal("items", scan.Files[0].ExpandArrayKey);
            Assert.Equal(2, scan.Files[0].ExpandableItemCount);

            // 2. Aggregate with auto_expand_items
            ConfigIrWorkflowFacade.AggregateResult agg = ConfigIrWorkflowFacade.Aggregate(
                srcDir,
                scan.Files.Select(f => f.AbsolutePath).ToList(),
                outDir,
                arrayPolicy: "auto_expand_items",
                scopeMode: "group_by_schema",
                materialize: true,
                expandNestedObjects: true);
            Assert.Single(agg.Groups);
            Assert.Equal(2, agg.Groups[0].ExpandedInstanceCount);
            Assert.False(agg.HasAnyTypeConflict);
            Assert.True(File.Exists(agg.CombinedPatchPath));

            // 3. Apply patch twice -> idempotent upsert must NOT duplicate nodes or edges
            ModRegistryController mods = new();
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(wsDir, "ConfigStudio测试", mods, "blank");
            string patchJson = File.ReadAllText(agg.CombinedPatchPath);
            CanvasLayoutAndPatchHelper.PatchApplyResult p1 = CanvasLayoutAndPatchHelper.ApplyGraphPatch(ws, mods, archive, patchJson);
            int nodeCountAfterFirst = ws.Graph.Nodes.Count;
            int edgeCountAfterFirst = ws.Graph.Edges.Count;
            Assert.True(p1.AddedNodes >= 2); // Unit + Unit.cost
            Assert.True(p1.AddedEdges >= 1); // TypeAssociation

            CanvasLayoutAndPatchHelper.PatchApplyResult p2 = CanvasLayoutAndPatchHelper.ApplyGraphPatch(ws, mods, archive, patchJson);
            Assert.Equal(0, p2.AddedNodes);
            Assert.True(p2.UpdatedNodes >= 2);
            Assert.Equal(nodeCountAfterFirst, ws.Graph.Nodes.Count);
            Assert.Equal(edgeCountAfterFirst, ws.Graph.Edges.Count);

            // 4. Extract template -> leaves cleared (HasValue=false)
            ConfigIrWorkflowFacade.ExtractTemplateResult tpl = ConfigIrWorkflowFacade.ExtractOrRefreshTemplate(
                agg.Groups[0].GiantIrPath,
                outDir,
                className: "Unit");
            Assert.True(File.Exists(tpl.TemplateIrtPath));
            Assert.True(File.Exists(tpl.ExampleIrPath));

            // Set explicit default on id only, refresh template must keep it
            Assert.True(ConfigIRModuleBridge.TryParseFromFile(tpl.TemplateIrtPath, out ConfigIR.IR? tplIr, out _));
            Assert.NotNull(tplIr);
            Assert.True(tplIr!.TrySetValue("Object:\"\" > String:\"id\"".Replace(" ", ""), "default_unit", out string setErr), setErr);
            File.WriteAllText(tpl.TemplateIrtPath, tplIr.ToString());

            ConfigIrWorkflowFacade.ExtractTemplateResult refreshed = ConfigIrWorkflowFacade.ExtractOrRefreshTemplate(
                agg.Groups[0].GiantIrPath,
                outDir,
                existingIrtPath: tpl.TemplateIrtPath,
                className: "Unit");
            Assert.True(refreshed.RefreshedExisting);

            // 5. Instantiate -> keeps explicit default "id" and omits unset fields (hp, tag_color)
            ConfigIrWorkflowFacade.InstantiateResult inst = ConfigIrWorkflowFacade.InstantiateTemplate(
                refreshed.TemplateIrtPath,
                outDir,
                instanceName: "unit_inst");
            Assert.True(inst.OmittedUnsetFields >= 1);

            // 6. Safe write-back to JSON
            string outJson = Path.Combine(outDir, "unit_inst.json");
            ConfigIrWorkflowFacade.WriteBackResult wb = ConfigIrWorkflowFacade.SafeWriteBack(inst.InstanceIrPath, "json", outJson);
            Assert.True(wb.Succeeded, wb.Error);
            Assert.True(File.Exists(outJson));
            Assert.Contains("default_unit", File.ReadAllText(outJson));
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void PathPatternClustering_And_AutoLayoutTailClearance_WorkWithoutOverlap() {
        string[] rels = new[] {
            "cultures/norman/buildings/houses/farm.json",
            "cultures/japanese/buildings/houses/inn.json",
            "cultures/norman/culture.json",
            "cultures/japanese/culture.json",
            "gathering_type/wood.json",
            "gathering_type/stone.json",
            "quests/q1.json",
            "root_meta.json"
        };
        Dictionary<string, string> map = ConfigIrWorkflowFacade.InferPathPatternGroups(rels);
        Assert.Equal("cultures/*/buildings", map["cultures/norman/buildings/houses/farm.json"]);
        Assert.Equal("cultures/*/buildings", map["cultures/japanese/buildings/houses/inn.json"]);
        Assert.Equal("cultures/*/culture.json", map["cultures/norman/culture.json"]);
        Assert.Equal("gathering_type", map["gathering_type/wood.json"]);
        Assert.Equal("quests", map["quests/q1.json"]);

        // Execution node with TailAttachment must leave clearance for its tail so downstream node doesn't overlap
        CanvasGraphIR graph = new() {
            GraphId = "layout_tail",
            Nodes = new List<CanvasNodeIR> {
                new() {
                    NodeId = "exec1",
                    Title = "执行1",
                    PrimitiveKind = NodePrimitiveKind.ExecutionContainer,
                    X = 100,
                    Y = 100,
                    Width = 300,
                    Height = 200,
                    TailAttachment = new TailAttachmentIR { TailId = "t1", Title = "产物" }
                },
                new() {
                    NodeId = "exec2",
                    Title = "执行2",
                    PrimitiveKind = NodePrimitiveKind.ExecutionContainer,
                    X = 120,
                    Y = 110,
                    Width = 300,
                    Height = 200
                }
            },
            Edges = new List<CanvasEdgeIR> {
                new() { EdgeId = "e1", SourceNodeId = "exec1", TargetNodeId = "exec2" }
            }
        };

        CanvasLayoutAndPatchHelper.AutoLayoutCanvas(graph, "LR", respectGroups: true);
        double exec1EffectiveRight = graph.Nodes[0].X + CanvasLayoutAndPatchHelper.GetEffectiveNodeWidth(graph.Nodes[0]);
        Assert.True(graph.Nodes[1].X >= exec1EffectiveRight, $"Expected exec2.X ({graph.Nodes[1].X}) >= exec1 tail right ({exec1EffectiveRight})");
    }

    [Fact]
    public void AutoLayout_Aspect16By9_PreventsTallVerticalStack_And_ZeroOverlap() {
        CanvasGraphIR graph = new() { GraphId = "aspect_16_9" };
        for (int i = 0; i < 12; i++) {
            List<NodeSlotIR> slots = Enumerable.Range(0, 8)
                .Select(j => new NodeSlotIR { SlotId = $"s_{j}", Name = $"field_{j}", DataType = "String" })
                .ToList();
            graph.Nodes.Add(new CanvasNodeIR {
                NodeId = $"m_{i}",
                Title = $"ConfigClass_{i}",
                PrimitiveKind = NodePrimitiveKind.ModuleContainer,
                Width = 280,
                Height = 200,
                Slots = slots
            });
        }

        CanvasLayoutAndPatchHelper.AutoLayoutCanvas(graph, "LR", respectGroups: true);

        double minX = graph.Nodes.Min(n => n.X);
        double minY = graph.Nodes.Min(n => n.Y);
        double maxX = graph.Nodes.Max(n => n.X + CanvasLayoutAndPatchHelper.GetEffectiveNodeWidth(n));
        double maxY = graph.Nodes.Max(n => n.Y + CanvasLayoutAndPatchHelper.GetEffectiveNodeHeight(n));
        double totalW = maxX - minX;
        double totalH = maxY - minY;
        Assert.True(totalW > totalH, $"Expected widescreen layout (W={totalW} > H={totalH}), got ratio {totalW / Math.Max(1, totalH):F2}");
        Assert.True(totalW / Math.Max(1, totalH) >= 1.1);

        // Pairwise zero overlap
        for (int i = 0; i < graph.Nodes.Count; i++) {
            CanvasNodeIR a = graph.Nodes[i];
            double aw = CanvasLayoutAndPatchHelper.GetEffectiveNodeWidth(a);
            double ah = CanvasLayoutAndPatchHelper.GetEffectiveNodeHeight(a);
            for (int j = i + 1; j < graph.Nodes.Count; j++) {
                CanvasNodeIR b = graph.Nodes[j];
                double bw = CanvasLayoutAndPatchHelper.GetEffectiveNodeWidth(b);
                double bh = CanvasLayoutAndPatchHelper.GetEffectiveNodeHeight(b);
                bool overlap = a.X < b.X + bw && a.X + aw > b.X && a.Y < b.Y + bh && a.Y + ah > b.Y;
                Assert.False(overlap, $"Nodes {a.Title} and {b.Title} overlap!");
            }
        }
    }

    [Fact]
    public void ConfigStudio_BetterWorkflow_MapCollapse_NoiseFilter_And_I18nRoundTrip() {
        string tempRoot = CreateTempDir("cfg_better_wf");
        string srcDir = Path.Combine(tempRoot, "src");
        string outDir = Path.Combine(tempRoot, "out");
        string wsDir = Path.Combine(tempRoot, "ws");
        Directory.CreateDirectory(Path.Combine(srcDir, "buildings"));
        Directory.CreateDirectory(Path.Combine(srcDir, "languages", "en"));
        Directory.CreateDirectory(outDir);
        try {
            // 1. Building with _comment, _max_hp_note, and a 30-entry dynamic price map
            StringBuilder mapJson = new();
            for (int i = 0; i < 30; i++) {
                if (i > 0) mapJson.Append(',');
                mapJson.Append($"\"item_{i}\": {i + 1}");
            }
            File.WriteAllText(Path.Combine(srcDir, "buildings", "b1.json"), $$"""
{
  "_comment": "root doc ignored",
  "id": "farm_01",
  "max_hp": 200,
  "_max_hp_note": "最大耐久",
  "cost": { "wood": 15, "stone": 10 },
  "prices": { {{mapJson}} }
}
""");
            // 2. Noise i18n file that should be excluded under i18n_and_meta
            File.WriteAllText(Path.Combine(srcDir, "languages", "en", "quest_lang.json"), """
{ "hello": "world", "bye": "see you" }
""");

            string glossaryFile = Path.Combine(tempRoot, "glossary.json");
            File.WriteAllText(glossaryFile, """
{
  "buildings": { "label": "建筑定义" },
  "max_hp": { "label": "最大生命", "desc": "生命上限" },
  "cost": { "label": "建造成本" },
  "prices": "价格表"
}
""");

            var glossary = ConfigIrWorkflowFacade.LoadGlossary(glossaryFile);
            string[] files = Directory.GetFiles(srcDir, "*.json", SearchOption.AllDirectories);
            ConfigIrWorkflowFacade.AggregateResult agg = ConfigIrWorkflowFacade.Aggregate(
                srcDir, files, outDir,
                arrayPolicy: "auto_expand_items",
                scopeMode: "group_by_path_pattern",
                materialize: true,
                expandNestedObjects: true,
                excludeNoiseMode: "i18n_and_meta",
                ignoreCommentKeys: true,
                mapCollapseThreshold: 24,
                glossary: glossary);

            // languages/* must be excluded
            Assert.Single(agg.Groups);
            Assert.Equal("buildings", agg.Groups[0].GroupName);

            // Apply patch to workspace & verify comment filtered, sibling note merged, map collapsed, class & label translated
            ModRegistryController mods = new();
            WorkspaceArchiveController archive = new();
            WorkspaceOpenResult ws = archive.CreateWorkspace(wsDir, "更优工作流测试", mods, "blank");
            CanvasLayoutAndPatchHelper.ApplyGraphPatch(ws, mods, archive, File.ReadAllText(agg.CombinedPatchPath));

            CanvasNodeIR bMod = Assert.Single(ws.Graph.Nodes, n => n.PrimitiveKind == NodePrimitiveKind.ModuleContainer && n.Title.StartsWith("建筑定义") && !n.Title.Contains('·'));
            Assert.DoesNotContain(bMod.Slots, s => s.Name.StartsWith('_'));
            NodeSlotIR hpSlot = Assert.Single(bMod.Slots, s => s.Name == "max_hp");
            Assert.Equal("最大生命", hpSlot.DisplayLabel);
            Assert.Contains("最大耐久", hpSlot.Description ?? string.Empty);

            NodeSlotIR pricesSlot = Assert.Single(bMod.Slots, s => s.Name == "prices");
            Assert.Equal("价格表", pricesSlot.DisplayLabel);
            Assert.True(pricesSlot.Tags.ContainsKey("vibe.mapSummary"));
            // Dynamic map must NOT spawn a 30-slot child ModuleContainer; only nested 'cost' object should spawn one
            Assert.Equal(2, ws.Graph.Nodes.Count(n => n.PrimitiveKind == NodePrimitiveKind.ModuleContainer));
            CanvasNodeIR costSub = Assert.Single(ws.Graph.Nodes, n => n.PrimitiveKind == NodePrimitiveKind.ModuleContainer && n.Title.Contains("建造成本"));
            CanvasEdgeIR costEdge = Assert.Single(ws.Graph.Edges, e => e.TargetNodeId == costSub.NodeId);
            Assert.False(string.IsNullOrWhiteSpace(costEdge.SourceSlotId));
            Assert.Contains(bMod.Slots, s => s.SlotId == costEdge.SourceSlotId && s.Name == "cost");

            // 3. Export -> edit -> apply i18n catalog round-trip (must preserve SlotId so edge stays anchored on slot!)
            (int total, int translated, _, _) = ConfigIrWorkflowFacade.ExportI18nCatalog(ws.Graph, outDir);
            Assert.True(total >= 6);
            Assert.True(translated >= 4);

            string overridePath = Path.Combine(tempRoot, "i18n_override.json");
            File.WriteAllText(overridePath, """{ "id": { "label": "建筑主键ID", "desc": "自定义译注" } }""");
            int upd = ConfigIrWorkflowFacade.ApplyI18nCatalog(ws.Graph, ws.RootDir, archive, overridePath);
            Assert.True(upd >= 1);
            Assert.Equal("建筑主键ID", bMod.Slots.First(s => s.Name == "id").DisplayLabel);
            // Nested edge MUST still match parent slot after ApplyI18nCatalog
            Assert.Contains(bMod.Slots, s => s.SlotId == costEdge.SourceSlotId && s.Name == "cost");
            string savedIr = File.ReadAllText(Path.Combine(ws.RootDir, bMod.ConfigIrFilePath!));
            Assert.Contains("vibe.label", savedIr);
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }
}
