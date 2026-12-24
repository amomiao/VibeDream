using VibeDream.Core.Execution;
using VibeDream.Core.Helpers;
using VibeDream.Core.IR;
using VibeDream.Core.Mods;
using VibeDream.Core.Workspace;

namespace VibeDream.Cli.Controllers;

/// <summary>
/// 面向 AI Agent 与自动化流水线的 VibeDream CLI 路由控制器（对标 MDSet.Cli）：
/// 支持 ws / canvas / node / edge / module-ir / mod / template / run / explain / help --for-agent
/// </summary>
public static class CliCommandRouterController {
    public static int Execute(string[] args) {
        if (args.Length == 0 || HasFlag(args, "--help") || HasFlag(args, "-h")
            || string.Equals(args[0], "help", StringComparison.OrdinalIgnoreCase)) {
            PrintHelp(HasFlag(args, "--for-agent"));
            return 0;
        }

        try {
            string modsDir = GetOption(args, "--mods-dir") ?? ResolveDefaultModsDir();
            ModRegistryController modRegistry = new(modsDir);
            WorkspaceArchiveController archive = new();

            string group = args[0].ToLowerInvariant();
            string action = args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty;

            switch (group) {
                case "ws":
                    return HandleWorkspace(action, args, modRegistry, archive);
                case "canvas":
                    return HandleCanvas(action, args, archive);
                case "mod":
                    return HandleMod(action, args, modRegistry, archive);
                case "template":
                    return HandleTemplate(action, modRegistry);
                case "node":
                    return HandleNode(action, args, modRegistry, archive);
                case "edge":
                    return HandleEdge(action, args, archive);
                case "module-ir":
                    return HandleModuleIr(action, args, archive);
                case "run":
                    return HandleRun(action, args, modRegistry, archive);
                case "explain":
                    return HandleExplain(args, archive);
                default:
                    return WriteError($"未知命令组: {group}。运行 'vibedream help --for-agent' 查看用法。");
            }
        }
        catch (Exception ex) {
            return WriteError(ex.Message);
        }
    }

    private static WorkspaceOpenResult OpenTargetWorkspace(string[] args, WorkspaceArchiveController archive) {
        string targetPath = RequireWorkspacePath(args);
        string? canvasSelector = GetOption(args, "--canvas");
        return archive.OpenWorkspace(targetPath, canvasSelector);
    }

    private static int HandleWorkspace(
        string action,
        string[] args,
        ModRegistryController mods,
        WorkspaceArchiveController archive) {
        switch (action) {
            case "create": {
                string dir = RequireWorkspacePath(args);
                string title = GetOption(args, "--title") ?? Path.GetFileName(Path.GetFullPath(dir));
                string? templateId = GetOption(args, "--template");
                WorkspaceOpenResult ws = archive.CreateWorkspace(dir, title, mods, templateId);
                return WriteJson(new {
                    ok = true,
                    rootDir = ws.RootDir,
                    projectFilePath = ws.ProjectFilePath,
                    activeCanvasId = ws.ActiveCanvasId,
                    activeCanvasPath = ws.GraphPath,
                    manifest = ws.Manifest,
                    nodeCount = ws.Graph.Nodes.Count
                });
            }
            case "info": {
                WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
                List<CanvasPageEntry> canvases = WorkspaceArchiveController.FlattenCanvases(ws.Manifest.Canvases);
                return WriteJson(new {
                    ok = true,
                    rootDir = ws.RootDir,
                    projectFilePath = ws.ProjectFilePath,
                    activeCanvasId = ws.ActiveCanvasId,
                    activeCanvasPath = ws.GraphPath,
                    resolvedModsDir = mods.ModsRootDir,
                    manifest = ws.Manifest,
                    canvasCount = canvases.Count,
                    nodeCount = ws.Graph.Nodes.Count,
                    edgeCount = ws.Graph.Edges.Count
                });
            }
            case "export": {
                WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
                string outZip = RequireOption(args, "--out");
                archive.ExportWorkspaceZip(ws.RootDir, outZip);
                return WriteJson(new { ok = true, zipPath = Path.GetFullPath(outZip) });
            }
            case "import": {
                string zip = RequireOption(args, "--zip");
                string dir = RequireWorkspacePath(args);
                WorkspaceOpenResult ws = archive.ImportWorkspaceZip(zip, dir);
                return WriteJson(new {
                    ok = true,
                    rootDir = ws.RootDir,
                    title = ws.Manifest.Title,
                    activeCanvasId = ws.ActiveCanvasId,
                    nodeCount = ws.Graph.Nodes.Count
                });
            }
            default:
                return WriteError("ws 子命令支持: create | info | export | import");
        }
    }

    private static int HandleCanvas(string action, string[] args, WorkspaceArchiveController archive) {
        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
        switch (action) {
            case "list": {
                List<CanvasPageEntry> flat = WorkspaceArchiveController.FlattenCanvases(ws.Manifest.Canvases);
                var items = flat.Select(entry => {
                    string absPath = WorkspaceArchiveController.ResolveCanvasFilePath(ws.RootDir, entry);
                    int nodeCount = 0;
                    int edgeCount = 0;
                    if (File.Exists(absPath)) {
                        try {
                            CanvasGraphIR? g = VibeJsonDefaults.Deserialize<CanvasGraphIR>(VibeJsonDefaults.ReadTextUtf8(absPath));
                            nodeCount = g?.Nodes.Count ?? 0;
                            edgeCount = g?.Edges.Count ?? 0;
                        }
                        catch {
                            // ignore malformed canvas file during listing
                        }
                    }

                    return new {
                        canvasId = entry.CanvasId,
                        title = entry.Title,
                        relativePath = entry.RelativePath.Replace('\\', '/'),
                        absolutePath = absPath,
                        isActive = string.Equals(entry.CanvasId, ws.ActiveCanvasId, StringComparison.Ordinal),
                        nodeCount,
                        edgeCount
                    };
                }).ToList();

                return WriteJson(new { ok = true, rootDir = ws.RootDir, activeCanvasId = ws.ActiveCanvasId, canvases = items });
            }
            case "create": {
                string title = RequireOption(args, "--title");
                string? parentSelector = GetOption(args, "--parent");
                string? parentId = !string.IsNullOrWhiteSpace(parentSelector)
                    ? WorkspaceArchiveController.FindCanvasBySelector(ws.Manifest.Canvases, parentSelector)?.CanvasId
                    : null;
                CanvasPageEntry created = archive.CreateCanvas(ws, title, parentId);
                string absPath = WorkspaceArchiveController.ResolveCanvasFilePath(ws.RootDir, created);
                return WriteJson(new {
                    ok = true,
                    rootDir = ws.RootDir,
                    canvasId = created.CanvasId,
                    title = created.Title,
                    relativePath = created.RelativePath.Replace('\\', '/'),
                    absolutePath = absPath
                });
            }
            case "rename": {
                string newTitle = RequireOption(args, "--title");
                archive.RenameCanvas(ws, ws.ActiveCanvasId, newTitle);
                return WriteJson(new { ok = true, canvasId = ws.ActiveCanvasId, title = newTitle });
            }
            case "delete": {
                string targetId = ws.ActiveCanvasId;
                if (!archive.DeleteCanvas(ws, targetId)) {
                    return WriteError("工作区至少需要保留一张画布。");
                }

                return WriteJson(new { ok = true, deletedCanvasId = targetId, activeCanvasId = ws.ActiveCanvasId });
            }
            default:
                return WriteError("canvas 子命令支持: list | create | rename | delete");
        }
    }

    private static int HandleMod(
        string action,
        string[] args,
        ModRegistryController mods,
        WorkspaceArchiveController archive) {
        switch (action) {
            case "list":
                return WriteJson(new { ok = true, resolvedModsDir = mods.ModsRootDir, mods = mods.AllMods, issues = mods.LoadIssues });
            case "enable":
            case "disable": {
                WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
                string modId = RequireOption(args, "--id");
                if (action == "enable") {
                    if (!mods.TryGetMod(modId, out _)) {
                        return WriteError($"未找到模组 '{modId}'。");
                    }

                    if (!ws.Manifest.EnabledMods.Contains(modId, StringComparer.OrdinalIgnoreCase)) {
                        ws.Manifest.EnabledMods.Add(modId);
                    }
                }
                else {
                    if (string.Equals(modId, "core", StringComparison.OrdinalIgnoreCase)) {
                        return WriteError("核心包 core 不可禁用。");
                    }

                    ws.Manifest.EnabledMods.RemoveAll(m => string.Equals(m, modId, StringComparison.OrdinalIgnoreCase));
                }

                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, enabledMods = ws.Manifest.EnabledMods });
            }
            default:
                return WriteError("mod 子命令支持: list | enable | disable");
        }
    }

    private static int HandleTemplate(string action, ModRegistryController mods) {
        if (action == "list") {
            return WriteJson(new { ok = true, templates = mods.AllTemplates });
        }

        return WriteError("template 子命令支持: list");
    }

    private static int HandleNode(
        string action,
        string[] args,
        ModRegistryController mods,
        WorkspaceArchiveController archive) {
        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);

        switch (action) {
            case "list":
                return WriteJson(new {
                    ok = true,
                    rootDir = ws.RootDir,
                    canvasId = ws.ActiveCanvasId,
                    canvasPath = ws.GraphPath,
                    nodes = ws.Graph.Nodes
                });

            case "get": {
                string selector = RequireOption(args, "--node");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                var incoming = ws.Graph.Edges.Where(e => e.TargetNodeId == node.NodeId).ToList();
                var outgoing = ws.Graph.Edges.Where(e => e.SourceNodeId == node.NodeId).ToList();
                return WriteJson(new {
                    ok = true,
                    rootDir = ws.RootDir,
                    canvasId = ws.ActiveCanvasId,
                    canvasPath = ws.GraphPath,
                    node,
                    incomingEdges = incoming,
                    outgoingEdges = outgoing
                });
            }

            case "add": {
                string protoId = RequireOption(args, "--proto");
                string? title = GetOption(args, "--title");
                double x = double.TryParse(GetOption(args, "--x"), out double px) ? px : 120;
                double y = double.TryParse(GetOption(args, "--y"), out double py) ? py : 120;
                if (!mods.TryGetPrototype(protoId, ws.Manifest.EnabledMods, out NodePrototypeManifest? proto) || proto == null) {
                    return WriteError($"原型 '{protoId}' 不可用（未启用对应模组或不存在）。");
                }

                CanvasNodeIR node = PrototypeFactoryHelper.CreateNodeFromPrototype(proto, x, y, title);
                ApplyNodeMutations(node, args, mods);
                if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                    archive.SaveModuleNodeIrFile(ws.RootDir, node, ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title));
                }

                ws.Graph.Nodes.Add(node);
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, resolvedModsDir = mods.ModsRootDir, canvasId = ws.ActiveCanvasId, canvasPath = ws.GraphPath, node });
            }

            case "update": {
                string selector = RequireOption(args, "--node");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                ApplyNodeMutations(node, args, mods);
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, resolvedModsDir = mods.ModsRootDir, canvasId = ws.ActiveCanvasId, canvasPath = ws.GraphPath, node });
            }

            case "sync-prototype": {
                bool syncAll = HasFlag(args, "--all");
                List<CanvasNodeIR> targets;
                if (syncAll) {
                    targets = ws.Graph.Nodes.Where(n => n.PrimitiveKind == NodePrimitiveKind.ExecutionContainer).ToList();
                }
                else {
                    string selector = RequireOption(args, "--node");
                    targets = new List<CanvasNodeIR> { FindNodeBySelector(ws.Graph, selector) };
                }

                List<object> synced = new();
                foreach (CanvasNodeIR target in targets) {
                    if (!mods.TryGetPrototype(target.PrototypeId, ws.Manifest.EnabledMods, out NodePrototypeManifest? proto) || proto == null) {
                        continue;
                    }

                    target.Execution ??= new ExecutionSpecIR();
                    target.Execution.ScriptKind = proto.ScriptKind;
                    target.Execution.ScriptFilePath = proto.ScriptRelativePath;
                    if (!string.IsNullOrWhiteSpace(proto.InlineScript)) {
                        target.Execution.ScriptContent = proto.InlineScript;
                    }
                    if (target.Execution.TimeoutMs <= 30000 && proto.TimeoutMs > 30000) {
                        target.Execution.TimeoutMs = proto.TimeoutMs;
                    }

                    if (mods.TryGetMod(target.ModId, out ModManifest? mod) && mod != null) {
                        string pid = string.IsNullOrWhiteSpace(target.Execution.ModelPresetId) || target.Execution.ModelPresetId == "default"
                            ? (proto.DefaultProfileId ?? mod.DefaultProfileId ?? "default")
                            : target.Execution.ModelPresetId;
                        ModExecutionProfile? prof = mod.Profiles.FirstOrDefault(p => string.Equals(p.Id, pid, StringComparison.OrdinalIgnoreCase));
                        if (prof != null) {
                            target.Execution.ModelPresetId = prof.Id;
                            target.Execution.ConfigProfileName = prof.Name;
                        }
                    }

                    target.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    synced.Add(new {
                        nodeId = target.NodeId,
                        title = target.Title,
                        prototypeId = target.PrototypeId,
                        scriptFilePath = target.Execution.ScriptFilePath,
                        configProfileName = target.Execution.ConfigProfileName
                    });
                }

                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, resolvedModsDir = mods.ModsRootDir, canvasId = ws.ActiveCanvasId, synced });
            }

            case "delete": {
                string selector = RequireOption(args, "--node");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                ws.Graph.Nodes.Remove(node);
                int removedEdges = ws.Graph.Edges.RemoveAll(e => e.SourceNodeId == node.NodeId || e.TargetNodeId == node.NodeId);
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, canvasId = ws.ActiveCanvasId, deletedNodeId = node.NodeId, removedEdges });
            }

            default:
                return WriteError("node 子命令支持: list | get | add | update | sync-prototype | delete");
        }
    }

    private static void ApplyNodeMutations(CanvasNodeIR node, string[] args, ModRegistryController mods) {
        string? title = GetOption(args, "--title");
        if (!string.IsNullOrWhiteSpace(title)) node.Title = title;

        string? text = GetOption(args, "--text");
        if (text != null) node.TextContent = text;

        string? file = GetOption(args, "--file");
        if (file != null) node.FilePath = file;

        if (double.TryParse(GetOption(args, "--x"), out double x)) node.X = x;
        if (double.TryParse(GetOption(args, "--y"), out double y)) node.Y = y;

        string? prompt = GetOption(args, "--prompt");
        string? profileId = GetOption(args, "--profile");
        string? timeoutRaw = GetOption(args, "--timeout-ms");
        List<string> paramPairs = GetMultiOptions(args, "--param");

        if (prompt != null || profileId != null || timeoutRaw != null || paramPairs.Count > 0) {
            node.Execution ??= new ExecutionSpecIR();
            if (prompt != null) node.Execution.PromptText = prompt;
            if (!string.IsNullOrWhiteSpace(profileId)) {
                ModExecutionProfile? found = null;
                if (mods.TryGetMod(node.ModId, out ModManifest? mod) && mod != null) {
                    found = mod.Profiles.FirstOrDefault(
                        p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
                }

                if (found != null) {
                    node.Execution.ModelPresetId = found.Id;
                    node.Execution.ConfigProfileName = found.Name;
                    foreach (KeyValuePair<string, string> kv in found.Parameters) {
                        node.Execution.Parameters[kv.Key] = kv.Value;
                    }
                    if (found.TimeoutMs.HasValue) node.Execution.TimeoutMs = found.TimeoutMs.Value;
                }
                else if (string.Equals(profileId, "default", StringComparison.OrdinalIgnoreCase)) {
                    node.Execution.ModelPresetId = "default";
                    node.Execution.ConfigProfileName = "默认脚本配置";
                }
                else {
                    throw new InvalidOperationException(
                        $"未在模组 '{node.ModId}' (modsDir={mods.ModsRootDir}) 中找到执行配置文件 '{profileId}'。请检查 --mods-dir 或运行 'vibedream mod list'。");
                }
            }

            if (int.TryParse(timeoutRaw, out int toMs) && toMs >= 0) {
                node.Execution.TimeoutMs = toMs;
            }

            foreach (string pair in paramPairs) {
                int eq = pair.IndexOf('=');
                if (eq > 0) {
                    string k = pair[..eq].Trim();
                    string v = pair[(eq + 1)..];
                    if (!string.IsNullOrEmpty(k)) node.Execution.Parameters[k] = v;
                }
            }
        }
    }

    private static int HandleEdge(string action, string[] args, WorkspaceArchiveController archive) {
        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
        switch (action) {
            case "list":
                return WriteJson(new {
                    ok = true,
                    canvasId = ws.ActiveCanvasId,
                    canvasPath = ws.GraphPath,
                    edges = ws.Graph.Edges
                });
            case "add": {
                string srcSel = RequireOption(args, "--from");
                string tgtSel = RequireOption(args, "--to");
                string srcId = TryFindNodeId(ws.Graph, srcSel) ?? srcSel;
                string tgtId = TryFindNodeId(ws.Graph, tgtSel) ?? tgtSel;
                string semRaw = GetOption(args, "--semantic") ?? "Normal";
                string branchRaw = GetOption(args, "--branch") ?? "Default";
                Enum.TryParse(semRaw, true, out EdgeSemanticKind sem);
                Enum.TryParse(branchRaw, true, out EdgeBranchKind branch);

                CanvasEdgeIR edge = new() {
                    EdgeId = "edge_" + Guid.NewGuid().ToString("N")[..8],
                    SourceNodeId = srcId,
                    TargetNodeId = tgtId,
                    SemanticKind = sem,
                    BranchKind = branch,
                    Label = GetOption(args, "--label") ?? string.Empty
                };
                ws.Graph.Edges.Add(edge);
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, canvasId = ws.ActiveCanvasId, edge });
            }
            case "delete": {
                string edgeId = RequireOption(args, "--edge");
                int removed = ws.Graph.Edges.RemoveAll(e => string.Equals(e.EdgeId, edgeId, StringComparison.OrdinalIgnoreCase));
                if (removed == 0) return WriteError($"未找到连线: {edgeId}");
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, canvasId = ws.ActiveCanvasId, deletedEdgeId = edgeId });
            }
            default:
                return WriteError("edge 子命令支持: list | add | delete");
        }
    }

    private static int HandleModuleIr(string action, string[] args, WorkspaceArchiveController archive) {
        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);

        switch (action) {
            case "create": {
                string title = GetOption(args, "--title") ?? "CustomModule";
                CanvasNodeIR node = new() {
                    NodeId = "node_" + Guid.NewGuid().ToString("N")[..10],
                    ModId = "core",
                    PrototypeId = "core.module",
                    PrimitiveKind = NodePrimitiveKind.ModuleContainer,
                    FlowMode = FlowParadigmKind.None,
                    PortDirection = PortDirection.InputOutput,
                    Title = title,
                    X = 180,
                    Y = 140,
                    Width = 310,
                    Height = 260,
                    AccentColor = "#06B6D4",
                    CreatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                };
                string absIrPath = archive.SaveModuleNodeIrFile(ws.RootDir, node, ConfigIRModuleBridge.CreateStarterClassModuleIR(title));
                ws.Graph.Nodes.Add(node);
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, canvasId = ws.ActiveCanvasId, nodeId = node.NodeId, relativePath = node.ConfigIrFilePath, absolutePath = absIrPath });
            }
            case "set": {
                string selector = RequireOption(args, "--node");
                string irPath = RequireOption(args, "--path");
                string val = RequireOption(args, "--value");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                string absIr = Path.GetFullPath(Path.Combine(ws.RootDir, node.ConfigIrFilePath ?? string.Empty));
                if (!ConfigIRModuleBridge.TryParseFromFile(absIr, out ConfigIR.IR? ir, out string err) || ir == null) {
                    return WriteError(err);
                }

                if (!ConfigIRModuleBridge.TryUpdateScalarValue(ir, irPath, val, out string setErr)) {
                    return WriteError(setErr);
                }

                archive.SaveModuleNodeIrFile(ws.RootDir, node, ir);
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, canvasId = ws.ActiveCanvasId, nodeId = node.NodeId, path = irPath, value = val, slots = node.Slots });
            }
            default:
                return WriteError("module-ir 子命令支持: create | set");
        }
    }

    private static int HandleRun(string action, string[] args, ModRegistryController mods, WorkspaceArchiveController archive) {
        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
        string? dataRootDir = GetOption(args, "--data-root") ?? ResolveDefaultDataRootDir();

        if (action == "node") {
            string selector = RequireOption(args, "--node");
            CanvasNodeIR target = FindNodeBySelector(ws.Graph, selector);
            PipelineDagRunner runner = new(
                new ShellProcessDriver(),
                modId => mods.ResolveModRootDirectory(modId),
                modId => ResolveCliModRuntimeContext(mods, dataRootDir, modId));
            string cliProgPath = Path.Combine(ws.RootDir, ".runtime", "cli_progress.json");
            ExecutionRunResult res = runner.ExecuteSingleNodeAsync(
                ws.Graph,
                target.NodeId,
                ws.RootDir,
                null,
                CancellationToken.None,
                ev => WriteCliProgressSnapshot(cliProgPath, ws.ActiveCanvasId, ev)).GetAwaiter().GetResult();
            archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);

            int code = res.Succeeded ? 0 : (res.ExitCode != 0 ? res.ExitCode : 1);
            WriteJson(new {
                ok = res.Succeeded,
                resolvedModsDir = mods.ModsRootDir,
                canvasId = ws.ActiveCanvasId,
                nodeId = target.NodeId,
                exitCode = res.ExitCode,
                stdout = res.Stdout,
                stderr = res.Stderr,
                tail = res.Tail
            });
            if (!res.Succeeded) {
                Console.Error.WriteLine(VibeJsonDefaults.Serialize(new {
                    ok = false,
                    nodeId = target.NodeId,
                    exitCode = res.ExitCode,
                    error = string.IsNullOrWhiteSpace(res.Stderr) ? $"节点 '{target.Title}' 执行失败 (exitCode={res.ExitCode})" : res.Stderr
                }));
            }
            return code;
        }

        if (action == "dag") {
            PipelineDagRunner runner = new(
                new ShellProcessDriver(),
                modId => mods.ResolveModRootDirectory(modId),
                modId => ResolveCliModRuntimeContext(mods, dataRootDir, modId));
            string cliProgPath = Path.Combine(ws.RootDir, ".runtime", "cli_progress.json");
            var results = runner.ExecuteDagAsync(
                ws.Graph,
                ws.RootDir,
                null,
                CancellationToken.None,
                ev => WriteCliProgressSnapshot(cliProgPath, ws.ActiveCanvasId, ev)).GetAwaiter().GetResult();
            archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
            bool allOk = results.All(r => r.Result.Succeeded);
            WriteJson(new {
                ok = allOk,
                resolvedModsDir = mods.ModsRootDir,
                canvasId = ws.ActiveCanvasId,
                executed = results.Select(r => new {
                    nodeId = r.NodeId,
                    succeeded = r.Result.Succeeded,
                    exitCode = r.Result.ExitCode,
                    stdout = r.Result.Stdout,
                    stderr = r.Result.Stderr,
                    tail = r.Result.Tail
                })
            });
            if (!allOk) {
                var failed = results.Where(r => !r.Result.Succeeded).Select(r => $"{r.NodeId}(exit={r.Result.ExitCode})");
                Console.Error.WriteLine(VibeJsonDefaults.Serialize(new {
                    ok = false,
                    error = $"DAG 执行存在失败节点: {string.Join(", ", failed)}"
                }));
                return 1;
            }
            return 0;
        }

        if (action == "bt") {
            string startSel = RequireOption(args, "--start");
            CanvasNodeIR startNode = FindNodeBySelector(ws.Graph, startSel);
            BehaviorTreeRunner bt = new();
            List<BehaviorTraceStep> trace = bt.RunFromNode(ws.Graph, startNode.NodeId);
            archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
            return WriteJson(new { ok = true, canvasId = ws.ActiveCanvasId, trace, blackboard = ws.Graph.Blackboard });
        }

        return WriteError("run 子命令支持: node --node <nodeId|title> | dag | bt --start <nodeId|title>");
    }

    private static int HandleExplain(string[] args, WorkspaceArchiveController archive) {
        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
        Console.WriteLine(ExplainableContextHelper.BuildGraphSummary(ws.Manifest, ws.Graph));
        return 0;
    }

    private static ModRuntimeContext? ResolveCliModRuntimeContext(
        ModRegistryController mods,
        string? dataRootDir,
        string modId) {
        string? modDir = mods.ResolveModRootDirectory(modId);
        if (string.IsNullOrWhiteSpace(modDir)) return null;

        Dictionary<string, string> values = new(StringComparer.Ordinal);
        if (mods.TryGetMod(modId, out ModManifest? mod) && mod != null) {
            foreach (ModSettingField field in mod.SettingsSchema) {
                values[field.Key] = field.DefaultValue ?? string.Empty;
            }
        }

        string? cfgPath = null;
        if (!string.IsNullOrWhiteSpace(dataRootDir)) {
            string safe = FileHashWatchHelper.SanitizeFileName(modId, "mod");
            string candidate = Path.Combine(dataRootDir, "mod-configs", $"{safe}.json");
            if (File.Exists(candidate)) {
                cfgPath = candidate;
                try {
                    Dictionary<string, string>? saved = VibeJsonDefaults.Deserialize<Dictionary<string, string>>(
                        VibeJsonDefaults.ReadTextUtf8(candidate));
                    if (saved != null) {
                        foreach (KeyValuePair<string, string> kv in saved) values[kv.Key] = kv.Value;
                    }
                }
                catch {
                    // ignore malformed user config
                }
            }
        }

        Dictionary<string, string> envOverrides = new(StringComparer.Ordinal);
        if (mod != null) {
            foreach (ModSettingField field in mod.SettingsSchema) {
                if (!string.IsNullOrWhiteSpace(field.EnvVar)
                    && values.TryGetValue(field.Key, out string? v)
                    && !string.IsNullOrWhiteSpace(v)) {
                    envOverrides[field.EnvVar] = v;
                }
            }
        }

        return new ModRuntimeContext {
            ModDirectory = modDir,
            ModConfigPath = cfgPath,
            ModConfig = values,
            ModEnvOverrides = envOverrides
        };
    }

    private static CanvasNodeIR FindNodeBySelector(CanvasGraphIR graph, string selector) {
        string trimmed = selector.Trim();
        return graph.Nodes.FirstOrDefault(n => string.Equals(n.NodeId, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? graph.Nodes.FirstOrDefault(n => string.Equals(n.Title, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"未找到节点: {selector}");
    }

    private static string? TryFindNodeId(CanvasGraphIR graph, string selector) {
        string trimmed = selector.Trim();
        CanvasNodeIR? found = graph.Nodes.FirstOrDefault(n => string.Equals(n.NodeId, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? graph.Nodes.FirstOrDefault(n => string.Equals(n.Title, trimmed, StringComparison.OrdinalIgnoreCase));
        return found?.NodeId;
    }

    private static void PrintHelp(bool forAgent) {
        if (forAgent) {
            Console.WriteLine("""
VibeDream Agent CLI Quick Reference (UTF-8 JSON output):
  Note: --dir / --ws accepts a workspace directory, a *.vibedream file, OR a specific canvases/<id>.json file!
        Passing a canvases/<id>.json path directly auto-resolves both workspace root AND that target canvas.
        You can also pass --canvas <canvasId|title|relativePath> on any canvas-scoped command.

  vibedream ws create --dir <path> --title <name> [--template <id>] [--mods-dir <path>]
  vibedream ws info|export|import --dir <path> [--out <zip>|--zip <zip>]
  vibedream canvas list|create|rename|delete --dir <path> [--canvas <id|title>] [--title <name>] [--parent <id|title>]
  vibedream mod list|enable|disable [--dir <path> --id <modId>] [--mods-dir <path>]
  vibedream template list [--mods-dir <path>]
  vibedream node list --dir <path|canvas.json> [--canvas <id|title>]
  vibedream node get --dir <path|canvas.json> --node <nodeId|title> [--canvas <id|title>]
  vibedream node add --dir <path|canvas.json> --proto <id> [--title <name>] [--text <txt>] [--prompt <txt>] [--file <path>] [--x <n> --y <n>]
  vibedream node update --dir <path|canvas.json> --node <nodeId|title> [--title <name>] [--text <txt>] [--prompt <txt>] [--profile <id>] [--param k=v ...] [--timeout-ms <ms>] [--file <path>]
  vibedream node delete --dir <path|canvas.json> --node <nodeId|title>
  vibedream edge list|add|delete --dir <path|canvas.json> [--from <id|title> --to <id|title>] [--edge <edgeId>] [--semantic Normal|TypeAssociation|StateTransition] [--branch Default|TrueBranch|FalseBranch]
  vibedream module-ir create --dir <path|canvas.json> --title <ClassName>
  vibedream module-ir set --dir <path|canvas.json> --node <nodeId|title> --path <IRPath> --value <val>
  vibedream run node --dir <path|canvas.json> --node <nodeId|title> [--mods-dir <path>]
  vibedream run dag --dir <path|canvas.json> [--mods-dir <path>]
  vibedream run bt --dir <path|canvas.json> --start <nodeId|title>
  vibedream explain --dir <path|canvas.json> [--canvas <id|title>]
""");
            return;
        }

        Console.WriteLine("VibeDream CLI — 通用 VIBE 节点工作台命令行桥。运行 'vibedream help --for-agent' 查看 AI 速查手册。");
    }

    private static void WriteCliProgressSnapshot(string progressPath, string canvasId, ExecutionProgressEvent ev) {
        try {
            string? dir = Path.GetDirectoryName(progressPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            VibeJsonDefaults.WriteTextAtomic(progressPath, VibeJsonDefaults.Serialize(new {
                canvasId,
                progress = ev
            }));
        }
        catch {
            // best-effort progress bridge to Desktop
        }
    }

    private static string ResolveDefaultModsDir() {
        string? envMods = Environment.GetEnvironmentVariable("VIBEDREAM_MODS_DIR");
        if (!string.IsNullOrWhiteSpace(envMods) && Directory.Exists(envMods)) {
            return Path.GetFullPath(envMods);
        }

        string baseDir = AppContext.BaseDirectory;
        string[] candidates = {
            Path.GetFullPath(Path.Combine(baseDir, "..", "VibeDreamDesktop", "mods")),
            Path.Combine(Environment.CurrentDirectory, "dist", "VibeDreamDesktop", "mods"),
            Path.Combine(baseDir, "mods"),
            Path.Combine(Environment.CurrentDirectory, "mods"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "mods"))
        };
        for (int i = 0; i < candidates.Length; i++) {
            if (Directory.Exists(candidates[i])) return candidates[i];
        }

        return Path.Combine(Environment.CurrentDirectory, "mods");
    }

    private static string? ResolveDefaultDataRootDir() {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(docs)) {
            string candidate = Path.Combine(docs, "VibeDream");
            if (Directory.Exists(candidate)) return candidate;
        }

        return null;
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static string? GetOption(string[] args, string key) {
        for (int i = 0; i < args.Length - 1; i++) {
            if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase)) {
                return args[i + 1];
            }
        }

        return null;
    }

    private static List<string> GetMultiOptions(string[] args, string key) {
        List<string> list = new();
        for (int i = 0; i < args.Length - 1; i++) {
            if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase)) {
                list.Add(args[i + 1]);
            }
        }

        return list;
    }

    private static string RequireWorkspacePath(string[] args) =>
        GetOption(args, "--dir")
        ?? GetOption(args, "--ws")
        ?? throw new ArgumentException("缺少必需参数 --dir（或 --ws），支持传入工作区目录、*.vibedream 或具体画布 canvases/*.json 文件路径");

    private static string RequireOption(string[] args, string key) =>
        GetOption(args, key) ?? throw new ArgumentException($"缺少必需参数 {key}");

    private static int WriteJson(object payload) {
        Console.WriteLine(VibeJsonDefaults.Serialize(payload));
        return 0;
    }

    private static int WriteError(string message) {
        Console.Error.WriteLine(VibeJsonDefaults.Serialize(new { ok = false, error = message }));
        return 1;
    }
}
