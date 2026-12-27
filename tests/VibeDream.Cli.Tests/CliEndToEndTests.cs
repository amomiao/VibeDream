using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Xunit;

namespace VibeDream.Cli.Tests;

public sealed class CliEndToEndTests {
    private static string ResolveRepoRoot() {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++) {
            if (File.Exists(Path.Combine(dir, "VibeDream.sln"))) {
                return dir;
            }

            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent == null) break;
            dir = parent.FullName;
        }

        throw new DirectoryNotFoundException("未能定位 VibeDream.sln 仓库根目录。");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunCli(params string[] args) {
        string cliExe = Path.Combine(AppContext.BaseDirectory, "vibedream.exe");
        string cliDll = Path.Combine(AppContext.BaseDirectory, "vibedream.dll");

        ProcessStartInfo psi = new() {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        if (File.Exists(cliExe)) {
            psi.FileName = cliExe;
            foreach (string a in args) psi.ArgumentList.Add(a);
        }
        else {
            psi.FileName = "dotnet";
            psi.ArgumentList.Add(cliDll);
            foreach (string a in args) psi.ArgumentList.Add(a);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 VibeDream CLI 进程");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(30000);
        return (proc.ExitCode, stdout, stderr);
    }

    [Fact]
    public void Cli_HelpForAgent_And_ModAndTemplateDiscovery() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");

        (int codeHelp, string outHelp, _) = RunCli("help", "--for-agent");
        Assert.Equal(0, codeHelp);
        Assert.Contains("VibeDream Agent CLI Quick Reference", outHelp);

        (int codeMods, string outMods, string errMods) = RunCli("mod", "list", "--mods-dir", modsDir);
        Assert.Equal(0, codeMods);
        Assert.True(string.IsNullOrEmpty(errMods));
        using JsonDocument modDoc = JsonDocument.Parse(outMods);
        Assert.True(modDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(modDoc.RootElement.GetProperty("mods").GetArrayLength() >= 2);

        (int codeTpl, string outTpl, _) = RunCli("template", "list", "--mods-dir", modsDir);
        Assert.Equal(0, codeTpl);
        using JsonDocument tplDoc = JsonDocument.Parse(outTpl);
        Assert.True(tplDoc.RootElement.GetProperty("templates").GetArrayLength() >= 2);
    }

    [Fact]
    public void Cli_FullWorkflow_CreateModRunDag_ModuleIr_Explain_ExportImport() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");
        string workDir = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"ws_{Guid.NewGuid():N}");
        string importDir = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"imp_{Guid.NewGuid():N}");
        string zipPath = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"pkg_{Guid.NewGuid():N}.vibedream.zip");

        try {
            // 1. Create workspace from blank template & add an execution node
            (int c1, string o1, string e1) = RunCli("ws", "create", "--dir", workDir, "--title", "CLI实测工作台", "--template", "blank", "--mods-dir", modsDir);
            Assert.True(c1 == 0, e1);
            using (JsonDocument doc1 = JsonDocument.Parse(o1)) {
                Assert.True(doc1.RootElement.GetProperty("ok").GetBoolean());
            }

            (int cAdd, _, string eAdd) = RunCli("node", "add", "--ws", workDir, "--proto", "core.execution", "--title", "CLI脚本节点", "--mods-dir", modsDir);
            Assert.True(cAdd == 0, eAdd);

            // 2. Run real PowerShell DAG pipeline via CLI
            (int c2, string o2, string e2) = RunCli("run", "dag", "--dir", workDir, "--mods-dir", modsDir);
            Assert.True(c2 == 0, e2);
            using (JsonDocument doc2 = JsonDocument.Parse(o2)) {
                Assert.True(doc2.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(1, doc2.RootElement.GetProperty("executed").GetArrayLength());
            }

            // 3. Create & mutate ConfigIR module node via CLI
            (int c3, string o3, string e3) = RunCli("module-ir", "create", "--dir", workDir, "--title", "AgentService", "--mods-dir", modsDir);
            Assert.True(c3 == 0, e3);
            string modNodeId;
            using (JsonDocument doc3 = JsonDocument.Parse(o3)) {
                modNodeId = doc3.RootElement.GetProperty("nodeId").GetString()!;
                string absIr = doc3.RootElement.GetProperty("absolutePath").GetString()!;
                Assert.True(File.Exists(absIr));
            }

            (int c4, string o4, string e4) = RunCli("module-ir", "set", "--dir", workDir, "--node", modNodeId, "--path", "Object:\"\" > String:\"ID\"".Replace(" ", ""), "--value", "svc_999", "--mods-dir", modsDir);
            Assert.True(c4 == 0, e4);
            Assert.Contains("svc_999", o4);

            // 4. Explain graph for Agent
            (int c5, string o5, _) = RunCli("explain", "--dir", workDir, "--mods-dir", modsDir);
            Assert.Equal(0, c5);
            Assert.Contains("CLI实测工作台", o5);
            Assert.Contains("AgentService", o5);

            // 5. Export & Import zip
            (int c6, _, string e6) = RunCli("ws", "export", "--dir", workDir, "--out", zipPath, "--mods-dir", modsDir);
            Assert.True(c6 == 0, e6);
            Assert.True(File.Exists(zipPath));

            (int c7, string o7, string e7) = RunCli("ws", "import", "--zip", zipPath, "--dir", importDir, "--mods-dir", modsDir);
            Assert.True(c7 == 0, e7);
            Assert.Contains("CLI实测工作台", o7);
        }
        finally {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true);
            if (Directory.Exists(importDir)) Directory.Delete(importDir, recursive: true);
            if (File.Exists(zipPath)) File.Delete(zipPath);
        }
    }

    [Fact]
    public void Cli_MultiCanvas_DirectCanvasJsonPath_NodeAndEdgeCrud_AndRunNode() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");
        string workDir = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"mc_{Guid.NewGuid():N}");

        try {
            (int c0, _, string e0) = RunCli("ws", "create", "--dir", workDir, "--title", "多画布协作", "--template", "blank", "--mods-dir", modsDir);
            Assert.True(c0 == 0, e0);

            // 1. Create a second canvas and get its absolute path (same as ExplorerSidebar "复制绝对路径")
            (int c1, string o1, string e1) = RunCli("canvas", "create", "--ws", workDir, "--title", "镜头脚本画布", "--mods-dir", modsDir);
            Assert.True(c1 == 0, e1);
            string secondCanvasAbsPath;
            string secondCanvasId;
            using (JsonDocument d1 = JsonDocument.Parse(o1)) {
                secondCanvasAbsPath = d1.RootElement.GetProperty("absolutePath").GetString()!;
                secondCanvasId = d1.RootElement.GetProperty("canvasId").GetString()!;
                Assert.True(File.Exists(secondCanvasAbsPath));
            }

            // 2. List canvases
            (int c2, string o2, string e2) = RunCli("canvas", "list", "--ws", workDir);
            Assert.True(c2 == 0, e2);
            using (JsonDocument d2 = JsonDocument.Parse(o2)) {
                Assert.Equal(2, d2.RootElement.GetProperty("canvases").GetArrayLength());
            }

            // 3. Operate directly using the copied canvases/<id>.json path!
            (int c3, string o3, string e3) = RunCli("node", "add", "--ws", secondCanvasAbsPath, "--proto", "core.text", "--title", "分镜台词", "--text", "黄昏微风", "--mods-dir", modsDir);
            Assert.True(c3 == 0, e3);
            string textNodeId;
            using (JsonDocument d3 = JsonDocument.Parse(o3)) {
                Assert.Equal(secondCanvasId, d3.RootElement.GetProperty("canvasId").GetString());
                textNodeId = d3.RootElement.GetProperty("node").GetProperty("nodeId").GetString()!;
            }

            (int c4, string o4, string e4) = RunCli("node", "add", "--ws", secondCanvasAbsPath, "--proto", "core.execution", "--title", "脚本节点", "--prompt", "初始提示", "--mods-dir", modsDir);
            Assert.True(c4 == 0, e4);
            string execNodeId;
            using (JsonDocument d4 = JsonDocument.Parse(o4)) {
                execNodeId = d4.RootElement.GetProperty("node").GetProperty("nodeId").GetString()!;
            }

            // 4. Connect edge by title/id & verify edge list
            (int c5, string o5, string e5) = RunCli("edge", "add", "--ws", secondCanvasAbsPath, "--from", "分镜台词", "--to", execNodeId, "--label", "台词输入");
            Assert.True(c5 == 0, e5);
            string edgeId;
            using (JsonDocument d5 = JsonDocument.Parse(o5)) {
                edgeId = d5.RootElement.GetProperty("edge").GetProperty("edgeId").GetString()!;
            }

            // 5. Update node prompt & params & verify via node get
            (int c6, string o6, string e6) = RunCli("node", "update", "--ws", secondCanvasAbsPath, "--node", execNodeId, "--prompt", "更新后提示 @分镜台词", "--param", "duration=5s", "--param", "fps=24", "--mods-dir", modsDir);
            Assert.True(c6 == 0, e6);

            (int c7, string o7, string e7) = RunCli("node", "get", "--ws", secondCanvasAbsPath, "--node", "脚本节点");
            Assert.True(c7 == 0, e7);
            using (JsonDocument d7 = JsonDocument.Parse(o7)) {
                JsonElement execEl = d7.RootElement.GetProperty("node").GetProperty("execution");
                Assert.Equal("更新后提示 @分镜台词", execEl.GetProperty("promptText").GetString());
                Assert.Equal("5s", execEl.GetProperty("parameters").GetProperty("duration").GetString());
                Assert.Equal("24", execEl.GetProperty("parameters").GetProperty("fps").GetString());
                Assert.Single(d7.RootElement.GetProperty("incomingEdges").EnumerateArray());
            }

            // 6. Execute single node via CLI
            (int c8, string o8, string e8) = RunCli("run", "node", "--ws", secondCanvasAbsPath, "--node", execNodeId, "--mods-dir", modsDir);
            Assert.True(c8 == 0, e8);
            using (JsonDocument d8 = JsonDocument.Parse(o8)) {
                Assert.True(d8.RootElement.GetProperty("ok").GetBoolean());
            }

            // 7. Delete edge & node cleanly
            (int c9, _, string e9) = RunCli("edge", "delete", "--ws", secondCanvasAbsPath, "--edge", edgeId);
            Assert.True(c9 == 0, e9);
            (int c10, _, string e10) = RunCli("node", "delete", "--ws", secondCanvasAbsPath, "--node", textNodeId);
            Assert.True(c10 == 0, e10);
        }
        finally {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true);
        }
    }

    [Fact]
    public void Cli_Issue021_InstallZip_And_MountTemplateAsChild() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");
        string tempRoot = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"issue021_{Guid.NewGuid():N}");
        string userModsDir = Path.Combine(tempRoot, "user_mods");
        string workDir = Path.Combine(tempRoot, "ws");
        string zipPath = Path.Combine(tempRoot, "cli-test-mod.zip");
        Directory.CreateDirectory(tempRoot);

        try {
            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create)) {
                ZipArchiveEntry modEntry = zip.CreateEntry("cli-pack/mod.toml");
                using (StreamWriter w = new(modEntry.Open(), Encoding.UTF8)) {
                    w.WriteLine("[mod]");
                    w.WriteLine("id = \"cli-pack\"");
                    w.WriteLine("name = \"CLI Test Pack\"");
                    w.WriteLine("version = \"1.0.0\"");
                }

                ZipArchiveEntry tplEntry = zip.CreateEntry("templates/cli-sub-demo.template.json");
                using (StreamWriter w = new(tplEntry.Open(), Encoding.UTF8)) {
                    w.Write("""
{
  "templateId": "cli-sub-demo",
  "name": "CLI挂载子画布测试",
  "requiredMods": ["core", "cli-pack"],
  "seedNodes": [
    { "refKey": "n1", "prototypeId": "core.text", "title": "挂载节点", "x": 80, "y": 80, "textContent": "hello" }
  ],
  "seedEdges": [],
  "subCanvases": [
    {
      "canvasKey": "nested_qa",
      "title": "嵌套QA子画布",
      "seedNodes": [
        { "refKey": "q1", "prototypeId": "core.text", "title": "QA条目", "x": 40, "y": 40 }
      ],
      "seedEdges": []
    }
  ]
}
""");
                }
            }

            // 1. Install .zip mod via CLI into custom user mods dir
            (int c1, string o1, string e1) = RunCli("mod", "install-zip", zipPath, "--target-dir", userModsDir, "--mods-dir", modsDir);
            Assert.True(c1 == 0, e1);
            using (JsonDocument d1 = JsonDocument.Parse(o1)) {
                Assert.True(d1.RootElement.GetProperty("ok").GetBoolean());
                Assert.Contains("cli-pack", d1.RootElement.GetProperty("installedMods").EnumerateArray().Select(x => x.GetString()));
            }

            // 2. Create blank workspace & mount installed template as child canvas
            (int c2, _, string e2) = RunCli("ws", "create", "--dir", workDir, "--title", "挂载实测", "--template", "blank", "--mods-dir", modsDir);
            Assert.True(c2 == 0, e2);

            (int c3, string o3, string e3) = RunCli(
                "canvas", "mount-template",
                "--ws", workDir,
                "--template", "cli-sub-demo",
                "--as-child",
                "--mods-dir", modsDir,
                "--user-mods-dir", userModsDir);
            Assert.True(c3 == 0, e3);
            string mountedCanvasId;
            using (JsonDocument d3 = JsonDocument.Parse(o3)) {
                Assert.True(d3.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(1, d3.RootElement.GetProperty("subCanvasCount").GetInt32());
                Assert.Equal(3, d3.RootElement.GetProperty("totalCanvases").GetInt32());
                Assert.Equal(1, d3.RootElement.GetProperty("nodeCount").GetInt32());
                mountedCanvasId = d3.RootElement.GetProperty("canvasId").GetString()!;
            }

            // 3. 回归验证：紧接着执行 ws info，磁盘 activeCanvasId 必须停留在挂载后的父画布而非嵌套子画布
            (int c4, string o4, string e4) = RunCli("ws", "info", "--ws", workDir, "--mods-dir", modsDir, "--user-mods-dir", userModsDir);
            Assert.True(c4 == 0, e4);
            using (JsonDocument d4 = JsonDocument.Parse(o4)) {
                Assert.Equal(mountedCanvasId, d4.RootElement.GetProperty("activeCanvasId").GetString());
                Assert.Equal(mountedCanvasId, d4.RootElement.GetProperty("manifest").GetProperty("activeCanvasId").GetString());
            }
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Cli_Issue022_GateResolve_ChecklistSet_ChecklistExport_And_GroupExplain() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");
        string workDir = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"issue022_{Guid.NewGuid():N}");
        try {
            (int c0, _, string e0) = RunCli("ws", "create", "--dir", workDir, "--title", "五原语CLI测试", "--template", "blank", "--mods-dir", modsDir);
            Assert.True(c0 == 0, e0);

            // Add group, human_gate, and checklist inside group bounds
            (int cg, _, string eg) = RunCli("node", "add", "--ws", workDir, "--proto", "core.group", "--title", "Stage1阶段", "--stage-tag", "Stage 1", "--x", "0", "--y", "0", "--width", "900", "--height", "500", "--mods-dir", modsDir);
            Assert.True(cg == 0, eg);

            (int cGateAdd, _, string eGateAdd) = RunCli("node", "add", "--ws", workDir, "--proto", "core.human_gate", "--title", "里程碑门禁", "--x", "100", "--y", "100", "--mods-dir", modsDir);
            Assert.True(cGateAdd == 0, eGateAdd);

            (int cGateRes, string oGateRes, string eGateRes) = RunCli("node", "gate-resolve", "--ws", workDir, "--node", "里程碑门禁", "--status", "approved", "--feedback", "审图通过", "--bb-key", "m1_passed", "--mods-dir", modsDir);
            Assert.True(cGateRes == 0, eGateRes);
            using (JsonDocument dg = JsonDocument.Parse(oGateRes)) {
                Assert.Equal("true", dg.RootElement.GetProperty("blackboard").GetProperty("m1_passed").GetString());
            }

            (int cChkAdd, _, string eChkAdd) = RunCli("node", "add", "--ws", workDir, "--proto", "core.checklist", "--title", "交付验收单", "--x", "450", "--y", "100", "--mods-dir", modsDir);
            Assert.True(cChkAdd == 0, eChkAdd);

            (int cChkSet, _, string eChkSet) = RunCli("node", "checklist-set", "--ws", workDir, "--node", "交付验收单", "--item", "chk_1", "--status", "verified_live", "--note", "已亲验", "--mods-dir", modsDir);
            Assert.True(cChkSet == 0, eChkSet);

            (int cChkExp, string oChkExp, string eChkExp) = RunCli("node", "checklist-export", "--ws", workDir, "--node", "交付验收单", "--mods-dir", modsDir);
            Assert.True(cChkExp == 0, eChkExp);
            Assert.Contains("已亲验", oChkExp);

            (int cExplain, string oExplain, string eExplain) = RunCli("explain", "--ws", workDir, "--mods-dir", modsDir);
            Assert.True(cExplain == 0, eExplain);
            Assert.Contains("阶段分组: Stage1阶段 [Stage 1]", oExplain);
            Assert.Contains("里程碑门禁", oExplain);
        }
        finally {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true);
        }
    }

    [Fact]
    public void Cli_Issue023_GraphApply_LayoutAuto_And_ExportDocMd() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");
        string tempRoot = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"issue023_{Guid.NewGuid():N}");
        string workDir = Path.Combine(tempRoot, "ws");
        string roDir = Path.Combine(tempRoot, "docs_ro");
        string patchFile = Path.Combine(tempRoot, "patch.json");
        string exportMd = Path.Combine(tempRoot, "exported_doc.md");
        Directory.CreateDirectory(roDir);

        try {
            (int c0, _, string e0) = RunCli("ws", "create", "--dir", workDir, "--title", "ISSUE023_CLI画布", "--template", "blank", "--mods-dir", modsDir);
            Assert.True(c0 == 0, e0);

            // 1. ws add-readonly-root
            (int cRo, string oRo, string eRo) = RunCli("ws", "add-readonly-root", "--ws", workDir, "--root", roDir, "--mods-dir", modsDir);
            Assert.True(cRo == 0, eRo);
            using (JsonDocument dRo = JsonDocument.Parse(oRo)) {
                Assert.True(dRo.RootElement.GetProperty("ok").GetBoolean());
            }

            // 2. graph apply
            File.WriteAllText(patchFile, """
{
  "addNodes": [
    { "refKey": "g", "prototypeId": "core.group", "title": "总览分组", "x": 0, "y": 0, "width": 700, "height": 400 },
    { "refKey": "a", "prototypeId": "core.text", "title": "需求文档", "x": 60, "y": 60, "textContent": "# 需求\n要点A", "slice": "#L1-L2", "sourceRef": "req.md#L1-L2" },
    { "refKey": "b", "prototypeId": "core.text", "title": "设计文档", "x": 80, "y": 80, "textContent": "# 设计\n模块B" }
  ],
  "addEdges": [
    { "sourceRefKey": "a", "targetRefKey": "b", "semanticKind": "reference", "label": "引用" }
  ]
}
""");
            (int cPatch, string oPatch, string ePatch) = RunCli("graph", "apply", "--ws", workDir, "--patch", patchFile, "--mods-dir", modsDir);
            Assert.True(cPatch == 0, ePatch);
            using (JsonDocument dPatch = JsonDocument.Parse(oPatch)) {
                Assert.Equal(3, dPatch.RootElement.GetProperty("addedNodes").GetInt32());
                Assert.Equal(1, dPatch.RootElement.GetProperty("addedEdges").GetInt32());
            }

            // 3. layout auto
            (int cLay, string oLay, string eLay) = RunCli("layout", "auto", "--ws", workDir, "--direction", "LR", "--respect-groups", "--mods-dir", modsDir);
            Assert.True(cLay == 0, eLay);
            using (JsonDocument dLay = JsonDocument.Parse(oLay)) {
                Assert.True(dLay.RootElement.GetProperty("ok").GetBoolean());
            }

            // 4. export doc-md
            (int cExp, string oExp, string eExp) = RunCli("export", "doc-md", "--ws", workDir, "--out", exportMd, "--mods-dir", modsDir);
            Assert.True(cExp == 0, eExp);
            Assert.True(File.Exists(exportMd));
            string mdText = File.ReadAllText(exportMd);
            Assert.Contains("```mermaid", mdText);
            Assert.Contains("subgraph G1[\"总览分组\"]", mdText);
            Assert.Contains("-.->", mdText);
            Assert.Contains("req.md#L1-L2", mdText);
            using (JsonDocument dExp = JsonDocument.Parse(oExp)) {
                Assert.True(dExp.RootElement.GetProperty("ok").GetBoolean());
            }
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Cli_ConfigStudio_ReverseForward_EndToEnd() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");
        string tempRoot = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"cfgstudio_{Guid.NewGuid():N}");
        string defsDir = Path.Combine(tempRoot, "defs");
        string outDir = Path.Combine(tempRoot, "out");
        Directory.CreateDirectory(defsDir);
        Directory.CreateDirectory(outDir);

        try {
            File.WriteAllText(Path.Combine(defsDir, "demo.item.s.toml"), """
schema_version = 1

[[items]]
id = "sword_01"
atk = 25
""");

            // 1. scan
            (int cs, string os, string es) = RunCli("configir", "scan", "--dir", defsDir, "--out-dir", outDir, "--mods-dir", modsDir);
            Assert.True(cs == 0, es);
            using (JsonDocument ds = JsonDocument.Parse(os)) {
                Assert.Equal(1, ds.RootElement.GetProperty("result").GetProperty("validFiles").GetInt32());
            }

            // 2. aggregate
            (int ca, string oa, string ea) = RunCli("configir", "aggregate", "--dir", defsDir, "--out-dir", outDir, "--materialize", "--mods-dir", modsDir);
            Assert.True(ca == 0, ea);
            string giantPath;
            using (JsonDocument da = JsonDocument.Parse(oa)) {
                giantPath = da.RootElement.GetProperty("result").GetProperty("groups")[0].GetProperty("giantIrPath").GetString()!;
                Assert.True(File.Exists(giantPath));
            }

            // 3. extract-template
            (int ct, string ot, string et) = RunCli("configir", "extract-template", "--giant", giantPath, "--out-dir", outDir, "--class-name", "Item", "--materialize", "--mods-dir", modsDir);
            Assert.True(ct == 0, et);
            string irtPath;
            using (JsonDocument dt = JsonDocument.Parse(ot)) {
                irtPath = dt.RootElement.GetProperty("result").GetProperty("templateIrtPath").GetString()!;
                Assert.True(File.Exists(irtPath));
            }

            // 4. validate (no rules -> valid)
            (int cv, string ov, string ev) = RunCli("configir", "validate", "--ir", giantPath, "--mods-dir", modsDir);
            Assert.True(cv == 0, ev);
            using (JsonDocument dv = JsonDocument.Parse(ov)) {
                Assert.True(dv.RootElement.GetProperty("ok").GetBoolean());
            }

            // 5. write-back giant IR -> json
            string jsonOut = Path.Combine(outDir, "item.json");
            (int cw, string ow, string ew) = RunCli("configir", "write-back", "--ir", giantPath, "--format", "json", "--out", jsonOut, "--mods-dir", modsDir);
            Assert.True(cw == 0, ew);
            Assert.True(File.Exists(jsonOut));
            using (JsonDocument dw = JsonDocument.Parse(ow)) {
                Assert.True(dw.RootElement.GetProperty("ok").GetBoolean());
            }
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Cli_ModAuthoringTemplate_LintAndPackage_ConfigStudio() {
        string modsDir = Path.Combine(ResolveRepoRoot(), "mods");
        string configStudioDir = Path.Combine(modsDir, "config-studio");
        string tempRoot = Path.Combine(Path.GetTempPath(), "VibeDreamCliTests", $"modauth_{Guid.NewGuid():N}");
        string workDir = Path.Combine(tempRoot, "ws");

        try {
            // 1. template list must expose mod-authoring-workbench
            (int cl, string ol, string el) = RunCli("template", "list", "--mods-dir", modsDir);
            Assert.True(cl == 0, el);
            Assert.Contains("mod-authoring-workbench", ol);

            // 2. Create workspace from template (1 main + 1 sub-canvas)
            (int c0, _, string e0) = RunCli("ws", "create", "--dir", workDir, "--title", "模组开发工坊测试", "--template", "mod-authoring-workbench", "--mods-dir", modsDir);
            Assert.True(c0 == 0, e0);

            (int cc, string oc, string ec) = RunCli("canvas", "list", "--ws", workDir, "--mods-dir", modsDir);
            Assert.True(cc == 0, ec);
            using (JsonDocument dc = JsonDocument.Parse(oc)) {
                Assert.Equal(2, dc.RootElement.GetProperty("canvases").GetArrayLength());
            }

            // 3. Bind mods/config-studio & run lint + BT gate + zip pack
            (int cu, _, string eu) = RunCli("node", "update", "--ws", workDir, "--node", "目标模组源码目录 (mods/<modId>)", "--folder", configStudioDir, "--mods-dir", modsDir);
            Assert.True(cu == 0, eu);

            (int cLint, string oLint, string eLint) = RunCli("run", "node", "--ws", workDir, "--node", "一键模组规范静态检查", "--mods-dir", modsDir);
            Assert.True(cLint == 0, eLint);
            using (JsonDocument dLint = JsonDocument.Parse(oLint)) {
                Assert.True(dLint.RootElement.GetProperty("ok").GetBoolean());
            }

            (int cBt, string oBt, string eBt) = RunCli("run", "bt", "--ws", workDir, "--start", "规范检查门禁", "--mods-dir", modsDir);
            Assert.True(cBt == 0, eBt);
            using (JsonDocument dBt = JsonDocument.Parse(oBt)) {
                Assert.Equal("true", dBt.RootElement.GetProperty("blackboard").GetProperty("modLintPassed").GetString());
                Assert.Equal("trueBranch", dBt.RootElement.GetProperty("trace")[0].GetProperty("takenBranch").GetString());
            }

            (int cPack, string oPack, string ePack) = RunCli("run", "node", "--ws", workDir, "--node", "一键打包模组 .zip", "--mods-dir", modsDir);
            Assert.True(cPack == 0, ePack);
            using (JsonDocument dPack = JsonDocument.Parse(oPack)) {
                Assert.True(dPack.RootElement.GetProperty("ok").GetBoolean());
                string relZip = dPack.RootElement.GetProperty("tail").GetProperty("fileRelativePath").GetString()!;
                string absZip = Path.Combine(workDir, relZip.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(absZip));
                using ZipArchive zip = ZipFile.OpenRead(absZip);
                Assert.Contains(zip.Entries, e => e.FullName == "config-studio/mod.toml");
                Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("__pycache__"));
            }
        }
        finally {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }
}
