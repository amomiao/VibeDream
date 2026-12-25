using System.Diagnostics;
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
}
