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
            string[] modRoots = ModSearchPathResolver.ResolveSearchRoots(
                GetOption(args, "--mods-dir"),
                GetOption(args, "--user-mods-dir"),
                includeUserMods: !HasFlag(args, "--no-user-mods"));
            ModRegistryController modRegistry = new(modRoots);
            WorkspaceArchiveController archive = new();

            string group = args[0].ToLowerInvariant();
            string action = args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty;

            switch (group) {
                case "ws":
                    return HandleWorkspace(action, args, modRegistry, archive);
                case "canvas":
                    return HandleCanvas(action, args, modRegistry, archive);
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
                case "graph":
                    return HandleGraph(action, args, modRegistry, archive);
                case "layout":
                    return HandleLayout(action, args, archive);
                case "export":
                    return HandleExport(action, args, archive);
                case "configir":
                    return HandleConfigIr(action, args, archive);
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
            case "add-readonly-root": {
                WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
                string rootDir = Path.GetFullPath(RequireOption(args, "--root"));
                if (!Directory.Exists(rootDir)) {
                    return WriteError($"目录不存在: {rootDir}");
                }

                if (!ws.Manifest.AllowedReadOnlyRoots.Contains(rootDir, StringComparer.OrdinalIgnoreCase)) {
                    ws.Manifest.AllowedReadOnlyRoots.Add(rootDir);
                }

                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, rootDir = ws.RootDir, allowedReadOnlyRoots = ws.Manifest.AllowedReadOnlyRoots });
            }
            default:
                return WriteError("ws 子命令支持: create | info | export | import | add-readonly-root");
        }
    }

    private static int HandleCanvas(
        string action,
        string[] args,
        ModRegistryController mods,
        WorkspaceArchiveController archive) {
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
            case "mount-template": {
                string templateId = RequireOption(args, "--template");
                string? title = GetOption(args, "--title");
                string? parentSelector = GetOption(args, "--parent");
                string? parentId = null;
                if (!string.IsNullOrWhiteSpace(parentSelector)) {
                    parentId = WorkspaceArchiveController.FindCanvasBySelector(ws.Manifest.Canvases, parentSelector)?.CanvasId;
                }
                else if (HasFlag(args, "--as-child")) {
                    parentId = ws.ActiveCanvasId;
                }

                CanvasPageEntry mounted = archive.MountTemplateAsCanvas(ws, mods, templateId, title, parentId);
                string absPath = WorkspaceArchiveController.ResolveCanvasFilePath(ws.RootDir, mounted);
                return WriteJson(new {
                    ok = true,
                    rootDir = ws.RootDir,
                    templateId,
                    canvasId = mounted.CanvasId,
                    title = mounted.Title,
                    relativePath = mounted.RelativePath.Replace('\\', '/'),
                    absolutePath = absPath,
                    subCanvasCount = mounted.Children.Count,
                    totalCanvases = WorkspaceArchiveController.FlattenCanvases(ws.Manifest.Canvases).Count,
                    enabledMods = ws.Manifest.EnabledMods,
                    nodeCount = ws.Graph.Nodes.Count,
                    edgeCount = ws.Graph.Edges.Count
                });
            }
            case "delete": {
                string targetId = ws.ActiveCanvasId;
                if (!archive.DeleteCanvas(ws, targetId)) {
                    return WriteError("工作区至少需要保留一张画布。");
                }

                return WriteJson(new { ok = true, deletedCanvasId = targetId, activeCanvasId = ws.ActiveCanvasId });
            }
            default:
                return WriteError("canvas 子命令支持: list | create | rename | mount-template | delete");
        }
    }

    private static int HandleMod(
        string action,
        string[] args,
        ModRegistryController mods,
        WorkspaceArchiveController archive) {
        switch (action) {
            case "list":
                return WriteJson(new {
                    ok = true,
                    resolvedModsDir = mods.ModsRootDir,
                    searchRoots = mods.SearchRoots,
                    mods = mods.AllMods,
                    issues = mods.LoadIssues
                });
            case "install-zip": {
                string? zipPath = GetOption(args, "--zip");
                if (string.IsNullOrWhiteSpace(zipPath) && args.Length > 2 && !args[2].StartsWith("--", StringComparison.Ordinal)) {
                    zipPath = args[2];
                }
                if (string.IsNullOrWhiteSpace(zipPath)) {
                    return WriteError("缺少模组包路径，用法: vibedream mod install-zip <zipPath> [--target-dir <dir>]");
                }

                string targetModsDir = GetOption(args, "--target-dir")
                    ?? GetOption(args, "--user-mods-dir")
                    ?? ModSearchPathResolver.ResolveDefaultUserModsDir();
                (List<string> installedMods, List<string> installedTemplates) = mods.InstallModZip(zipPath, targetModsDir);
                return WriteJson(new {
                    ok = true,
                    zipPath = Path.GetFullPath(zipPath),
                    targetModsDir = Path.GetFullPath(targetModsDir),
                    installedMods,
                    installedTemplates,
                    totalMods = mods.AllMods.Count,
                    totalTemplates = mods.AllTemplates.Count
                });
            }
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
                return WriteError("mod 子命令支持: list | install-zip | enable | disable");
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
                ApplyNodeMutations(node, args, mods, ws);
                if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                    ConfigIR.IR moduleIr = node.Slots.Count > 0
                        ? ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots)
                        : ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title);
                    archive.SaveModuleNodeIrFile(ws.RootDir, node, moduleIr);
                }

                ws.Graph.Nodes.Add(node);
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, resolvedModsDir = mods.ModsRootDir, canvasId = ws.ActiveCanvasId, canvasPath = ws.GraphPath, node });
            }

            case "update": {
                string selector = RequireOption(args, "--node");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                ApplyNodeMutations(node, args, mods, ws);
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, resolvedModsDir = mods.ModsRootDir, canvasId = ws.ActiveCanvasId, canvasPath = ws.GraphPath, node });
            }

            case "gate-resolve": {
                string selector = RequireOption(args, "--node");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                if (node.PrimitiveKind != NodePrimitiveKind.HumanGateContainer) {
                    return WriteError($"节点 '{node.Title}' 不是人机审批门禁节点 (core.human_gate)。");
                }

                node.HumanGate ??= new HumanGateSpecIR();
                string? status = GetOption(args, "--status");
                if (!string.IsNullOrWhiteSpace(status)) {
                    node.HumanGate.ApprovalStatus = status.Trim().ToLowerInvariant();
                }

                string? mode = GetOption(args, "--mode");
                if (!string.IsNullOrWhiteSpace(mode)) {
                    node.HumanGate.GateMode = mode.Trim().ToLowerInvariant();
                }

                string? feedback = GetOption(args, "--feedback");
                if (feedback != null) {
                    node.HumanGate.HumanFeedback = feedback;
                }

                string? bbKey = GetOption(args, "--bb-key");
                if (!string.IsNullOrWhiteSpace(bbKey)) {
                    node.HumanGate.WriteBlackboardKey = bbKey.Trim();
                }

                node.ExecutionState = PipelineDagRunner.EvaluateHumanGate(ws.Graph, node);
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new {
                    ok = true,
                    canvasId = ws.ActiveCanvasId,
                    nodeId = node.NodeId,
                    executionState = node.ExecutionState,
                    humanGate = node.HumanGate,
                    blackboard = ws.Graph.Blackboard
                });
            }

            case "checklist-set": {
                string selector = RequireOption(args, "--node");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                if (node.PrimitiveKind != NodePrimitiveKind.ChecklistContainer) {
                    return WriteError($"节点 '{node.Title}' 不是核查清单节点 (core.checklist)。");
                }

                node.Checklist ??= new List<ChecklistItemIR>();
                string? addText = GetOption(args, "--add");
                string? status = GetOption(args, "--status");
                string? note = GetOption(args, "--note");
                ChecklistItemIR targetItem;

                if (!string.IsNullOrWhiteSpace(addText)) {
                    targetItem = new ChecklistItemIR {
                        Id = $"chk_{node.Checklist.Count + 1}",
                        Text = addText.Trim(),
                        Status = string.IsNullOrWhiteSpace(status) ? "todo" : status.Trim().ToLowerInvariant(),
                        Note = note ?? string.Empty
                    };
                    node.Checklist.Add(targetItem);
                }
                else {
                    string itemSel = RequireOption(args, "--item");
                    ChecklistItemIR? found = node.Checklist.FirstOrDefault(i =>
                        string.Equals(i.Id, itemSel, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(i.Text, itemSel, StringComparison.OrdinalIgnoreCase));
                    if (found == null && int.TryParse(itemSel, out int idx1) && idx1 >= 1 && idx1 <= node.Checklist.Count) {
                        found = node.Checklist[idx1 - 1];
                    }
                    if (found == null) {
                        return WriteError($"清单中未找到条目 '{itemSel}'。");
                    }

                    targetItem = found;
                    if (!string.IsNullOrWhiteSpace(status)) {
                        targetItem.Status = status.Trim().ToLowerInvariant();
                    }
                    if (note != null) {
                        targetItem.Note = note;
                    }
                    string? newText = GetOption(args, "--text");
                    if (!string.IsNullOrWhiteSpace(newText)) {
                        targetItem.Text = newText.Trim();
                    }
                }

                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new {
                    ok = true,
                    canvasId = ws.ActiveCanvasId,
                    nodeId = node.NodeId,
                    updatedItem = targetItem,
                    checklist = node.Checklist
                });
            }

            case "checklist-export": {
                string selector = RequireOption(args, "--node");
                CanvasNodeIR node = FindNodeBySelector(ws.Graph, selector);
                string md = ExplainableContextHelper.BuildChecklistMarkdown(node);
                return WriteJson(new {
                    ok = true,
                    canvasId = ws.ActiveCanvasId,
                    nodeId = node.NodeId,
                    markdown = md
                });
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
                return WriteError("node 子命令支持: list | get | add | update | gate-resolve | checklist-set | checklist-export | sync-prototype | delete");
        }
    }

    private static void ApplyNodeMutations(CanvasNodeIR node, string[] args, ModRegistryController mods, WorkspaceOpenResult ws) {
        string? title = GetOption(args, "--title");
        if (!string.IsNullOrWhiteSpace(title)) node.Title = title;

        string? text = GetOption(args, "--text");
        if (text != null) node.TextContent = text;

        string? file = GetOption(args, "--file");
        if (file != null) node.FilePath = file;

        string? slice = GetOption(args, "--slice");
        if (slice != null) node.ContentSliceAnchor = slice;

        string? sourceRef = GetOption(args, "--source-ref");
        if (sourceRef != null) node.SourceRef = sourceRef;

        string? folder = GetOption(args, "--folder");
        if (!string.IsNullOrWhiteSpace(folder)) {
            string fullDir = Path.GetFullPath(folder);
            node.FilePath = fullDir;
            node.FileSubKind = FileMediaSubKind.Folder;
            if (Directory.Exists(fullDir)) {
                string[] dirs = Directory.GetDirectories(fullDir);
                string[] files = Directory.GetFiles(fullDir);
                node.FolderFileCount = dirs.Length + files.Length;
                node.FolderEntriesPreview = dirs.Select(d => Path.GetFileName(d) + "/")
                    .Concat(files.Select(Path.GetFileName))
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Take(8)
                    .Select(x => x!)
                    .ToList();
            }
        }

        string? targetCanvas = GetOption(args, "--target-canvas");
        if (!string.IsNullOrWhiteSpace(targetCanvas)) {
            CanvasPageEntry? foundCanvas = WorkspaceArchiveController.FindCanvasBySelector(ws.Manifest.Canvases, targetCanvas);
            node.TargetCanvasId = foundCanvas?.CanvasId ?? targetCanvas.Trim();
        }

        string? gateMode = GetOption(args, "--gate-mode");
        if (!string.IsNullOrWhiteSpace(gateMode) && node.PrimitiveKind == NodePrimitiveKind.HumanGateContainer) {
            node.HumanGate ??= new HumanGateSpecIR();
            node.HumanGate.GateMode = gateMode.Trim().ToLowerInvariant();
        }

        string? stageTag = GetOption(args, "--stage-tag");
        if (!string.IsNullOrWhiteSpace(stageTag) && node.PrimitiveKind == NodePrimitiveKind.GroupContainer) {
            node.Group ??= new GroupSpecIR();
            node.Group.StageTag = stageTag.Trim();
        }

        if (double.TryParse(GetOption(args, "--x"), out double x)) node.X = x;
        if (double.TryParse(GetOption(args, "--y"), out double y)) node.Y = y;
        if (double.TryParse(GetOption(args, "--width"), out double w) && w >= 120) node.Width = w;
        if (double.TryParse(GetOption(args, "--height"), out double h) && h >= 110) node.Height = h;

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
                modId => ResolveCliModRuntimeContext(mods, dataRootDir, modId),
                mods,
                archive);
            string cliProgPath = Path.Combine(ws.RootDir, ".runtime", "cli_progress.json");
            ExecutionRunResult res = runner.ExecuteSingleNodeAsync(
                ws.Graph,
                target.NodeId,
                ws.RootDir,
                null,
                CancellationToken.None,
                ev => WriteCliProgressSnapshot(cliProgPath, ws.ActiveCanvasId, ev),
                ws.Manifest.AllowedReadOnlyRoots,
                ws.Manifest).GetAwaiter().GetResult();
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
                tail = res.Tail,
                graphPatchApplied = res.Succeeded && !string.IsNullOrWhiteSpace(res.GraphPatchPath)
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
                modId => ResolveCliModRuntimeContext(mods, dataRootDir, modId),
                mods,
                archive);
            string cliProgPath = Path.Combine(ws.RootDir, ".runtime", "cli_progress.json");
            var results = runner.ExecuteDagAsync(
                ws.Graph,
                ws.RootDir,
                null,
                CancellationToken.None,
                ev => WriteCliProgressSnapshot(cliProgPath, ws.ActiveCanvasId, ev),
                ws.Manifest.AllowedReadOnlyRoots,
                ws.Manifest).GetAwaiter().GetResult();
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

    private static int HandleGraph(
        string action,
        string[] args,
        ModRegistryController mods,
        WorkspaceArchiveController archive) {
        if (action != "apply") {
            return WriteError("graph 子命令支持: apply --ws <path|canvas.json> --patch <file.json>");
        }

        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
        string patchPath = RequireOption(args, "--patch");
        if (!File.Exists(patchPath)) {
            return WriteError($"未找到补丁文件: {patchPath}");
        }

        string patchJson = VibeJsonDefaults.ReadTextUtf8(patchPath);
        CanvasLayoutAndPatchHelper.PatchApplyResult applied =
            CanvasLayoutAndPatchHelper.ApplyGraphPatch(ws, mods, archive, patchJson);
        return WriteJson(new {
            ok = true,
            rootDir = ws.RootDir,
            canvasId = ws.ActiveCanvasId,
            addedNodes = applied.AddedNodes,
            updatedNodes = applied.UpdatedNodes,
            deletedNodes = applied.DeletedNodes,
            addedEdges = applied.AddedEdges,
            deletedEdges = applied.DeletedEdges,
            refToNodeId = applied.RefToNodeId,
            nodeCount = ws.Graph.Nodes.Count,
            edgeCount = ws.Graph.Edges.Count
        });
    }

    private static int HandleLayout(string action, string[] args, WorkspaceArchiveController archive) {
        if (action != "auto") {
            return WriteError("layout 子命令支持: auto --ws <path|canvas.json> [--direction LR|TB] [--respect-groups]");
        }

        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
        string direction = GetOption(args, "--direction") ?? "LR";
        bool respectGroups = !HasFlag(args, "--no-groups");
        CanvasLayoutAndPatchHelper.AutoLayoutCanvas(ws.Graph, direction, respectGroups);
        archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
        return WriteJson(new {
            ok = true,
            canvasId = ws.ActiveCanvasId,
            direction,
            respectGroups,
            nodeCount = ws.Graph.Nodes.Count
        });
    }

    private static int HandleExport(string action, string[] args, WorkspaceArchiveController archive) {
        if (action != "doc-md") {
            return WriteError("export 子命令支持: doc-md --ws <path|canvas.json> [--out <file.md>]");
        }

        WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
        string markdown = ExplainableContextHelper.BuildMermaidDocumentMarkdown(ws.Manifest, ws.Graph);
        string? outPath = GetOption(args, "--out");
        if (!string.IsNullOrWhiteSpace(outPath)) {
            string full = Path.GetFullPath(outPath);
            VibeJsonDefaults.WriteTextAtomic(full, markdown);
            return WriteJson(new { ok = true, outPath = full, bytes = System.Text.Encoding.UTF8.GetByteCount(markdown) });
        }

        Console.WriteLine(markdown);
        return 0;
    }

    private static int HandleConfigIr(string action, string[] args, WorkspaceArchiveController archive) {
        switch (action) {
            case "scan": {
                string dir = RequireOption(args, "--dir");
                string filter = GetOption(args, "--filter") ?? "all";
                bool recursive = !HasFlag(args, "--no-recursive");
                ConfigIrWorkflowFacade.ScanResult scan = ConfigIrWorkflowFacade.ScanDirectory(dir, filter, recursive);
                string? outDir = GetOption(args, "--out-dir");
                if (!string.IsNullOrWhiteSpace(outDir)) {
                    Directory.CreateDirectory(outDir);
                    VibeJsonDefaults.WriteTextAtomic(Path.Combine(outDir, "scan_index.json"), VibeJsonDefaults.Serialize(scan));
                    VibeJsonDefaults.WriteTextAtomic(Path.Combine(outDir, "scan_report.md"), scan.MarkdownReport);
                }
                return WriteJson(new { ok = true, result = scan });
            }
            case "aggregate": {
                string outDir = RequireOption(args, "--out-dir");
                string? dir = GetOption(args, "--dir");
                List<string> explicitFiles = GetMultiOptions(args, "--file");
                string baseDir;
                List<string> files;
                if (!string.IsNullOrWhiteSpace(dir)) {
                    baseDir = Path.GetFullPath(dir);
                    ConfigIrWorkflowFacade.ScanResult scan = ConfigIrWorkflowFacade.ScanDirectory(baseDir, "all", recursive: true);
                    files = scan.Files.Where(f => f.ParseOk).Select(f => f.AbsolutePath).ToList();
                    files.AddRange(explicitFiles);
                }
                else if (explicitFiles.Count > 0) {
                    baseDir = Path.GetDirectoryName(Path.GetFullPath(explicitFiles[0])) ?? Environment.CurrentDirectory;
                    files = explicitFiles;
                }
                else {
                    return WriteError("configir aggregate 需要指定 --dir <path> 或至少一个 --file <path>");
                }

                string arrayPolicy = GetOption(args, "--array-policy") ?? "auto_expand_items";
                string scopeMode = GetOption(args, "--scope-mode") ?? "group_by_schema";
                string? groupFilter = GetOption(args, "--group");
                bool materialize = HasFlag(args, "--materialize");
                bool expandNested = !HasFlag(args, "--no-expand-nested");
                int maxInstances = int.TryParse(GetOption(args, "--max-instances"), out int mi) ? mi : 0;
                int maxMaterialize = int.TryParse(GetOption(args, "--max-materialize"), out int mm) ? mm : 12;
                string excludeNoise = GetOption(args, "--exclude-noise") ?? "i18n_and_meta";
                bool ignoreComments = !HasFlag(args, "--keep-comment-keys");
                int mapThreshold = int.TryParse(GetOption(args, "--map-threshold"), out int mt) ? mt : 24;
                string? glossaryPath = GetOption(args, "--glossary");
                var glossary = ConfigIrWorkflowFacade.LoadGlossary(glossaryPath);

                ConfigIrWorkflowFacade.AggregateResult agg = ConfigIrWorkflowFacade.Aggregate(
                    baseDir, files, outDir, arrayPolicy, scopeMode, groupFilter, materialize, expandNested,
                    maxInstances, maxMaterialize, excludeNoise, ignoreComments, mapThreshold, glossary);
                VibeJsonDefaults.WriteTextAtomic(Path.Combine(outDir, "aggregate_report.json"), VibeJsonDefaults.Serialize(agg));
                VibeJsonDefaults.WriteTextAtomic(Path.Combine(outDir, "aggregate_report.md"), agg.MarkdownReport);
                return WriteJson(new { ok = true, result = agg });
            }
            case "extract-template": {
                string giant = RequireOption(args, "--giant");
                string outDir = RequireOption(args, "--out-dir");
                string? existing = GetOption(args, "--existing");
                string? className = GetOption(args, "--class-name");
                bool materialize = HasFlag(args, "--materialize");
                bool expandNested = !HasFlag(args, "--no-expand-nested");

                ConfigIrWorkflowFacade.ExtractTemplateResult tpl = ConfigIrWorkflowFacade.ExtractOrRefreshTemplate(
                    giant, outDir, existing, className, materialize, expandNested);
                return WriteJson(new { ok = true, result = tpl });
            }
            case "validate": {
                string irPath = RequireOption(args, "--ir");
                string? outDir = GetOption(args, "--out-dir");
                string? rulesJson = GetOption(args, "--rules");
                string? atomicDir = GetOption(args, "--atomic-dir");
                ConfigIrWorkflowFacade.ValidateResult val = ConfigIrWorkflowFacade.ValidateWithRules(
                    irPath, outDir, rulesJson, atomicDir);
                return WriteJson(new { ok = val.IsValid, result = val });
            }
            case "instantiate": {
                string tplPath = RequireOption(args, "--template");
                string outDir = RequireOption(args, "--out-dir");
                string? name = GetOption(args, "--name");
                bool materialize = HasFlag(args, "--materialize");
                bool expandNested = HasFlag(args, "--expand-nested");
                ConfigIrWorkflowFacade.InstantiateResult inst = ConfigIrWorkflowFacade.InstantiateTemplate(
                    tplPath, outDir, name, materialize, expandNested);
                return WriteJson(new { ok = true, result = inst });
            }
            case "write-back": {
                string irPath = RequireOption(args, "--ir");
                string format = GetOption(args, "--format") ?? "toml";
                string outFile = RequireOption(args, "--out");
                bool previewOnly = HasFlag(args, "--preview-only");
                ConfigIrWorkflowFacade.WriteBackResult wb = ConfigIrWorkflowFacade.SafeWriteBack(
                    irPath, format, outFile, previewOnly);
                return wb.Succeeded ? WriteJson(new { ok = true, result = wb }) : WriteError(wb.Error);
            }
            case "anchor-diff": {
                string tplPath = RequireOption(args, "--template");
                string giantPath = RequireOption(args, "--giant");
                ConfigIrWorkflowFacade.AnchorDiffResult diff = ConfigIrWorkflowFacade.CompareTemplateWithGiant(tplPath, giantPath);
                string? outDir = GetOption(args, "--out-dir");
                if (!string.IsNullOrWhiteSpace(outDir)) {
                    Directory.CreateDirectory(outDir);
                    VibeJsonDefaults.WriteTextAtomic(Path.Combine(outDir, "anchor_diff.md"), diff.MarkdownReport);
                }
                return WriteJson(new { ok = true, result = diff });
            }
            case "export-i18n": {
                WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
                string outDir = RequireOption(args, "--out-dir");
                var (total, translated, jsonPath, mdPath) = ConfigIrWorkflowFacade.ExportI18nCatalog(ws.Graph, outDir);
                return WriteJson(new { ok = true, total, translated, untranslated = total - translated, jsonPath, mdPath });
            }
            case "apply-i18n": {
                WorkspaceOpenResult ws = OpenTargetWorkspace(args, archive);
                string i18nPath = RequireOption(args, "--i18n");
                int updated = ConfigIrWorkflowFacade.ApplyI18nCatalog(ws.Graph, ws.RootDir, archive, i18nPath, useStemFallback: !HasFlag(args, "--no-stem-fallback"));
                archive.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                return WriteJson(new { ok = true, updatedSlots = updated });
            }
            default:
                return WriteError("configir 子命令支持: scan | aggregate | extract-template | validate | instantiate | write-back | anchor-diff | export-i18n | apply-i18n");
        }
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
  vibedream ws add-readonly-root --ws <path> --root <dir>
  vibedream graph apply --ws <path|canvas.json> --patch <file.json>
  vibedream layout auto --ws <path|canvas.json> [--direction LR|TB] [--respect-groups]
  vibedream export doc-md --ws <path|canvas.json> [--out <file.md>]
  vibedream canvas list|create|rename|delete --dir <path> [--canvas <id|title>] [--title <name>] [--parent <id|title>]
  vibedream canvas mount-template --ws <path|canvas.json> --template <templateId> [--title <name>] [--parent <id|title>] [--as-child]
  vibedream mod list|enable|disable [--dir <path> --id <modId>] [--mods-dir <path>] [--no-user-mods]
  vibedream mod install-zip <zipPath> [--target-dir <dir>]
  vibedream template list [--mods-dir <path>]
  vibedream node list --dir <path|canvas.json> [--canvas <id|title>]
  vibedream node get --dir <path|canvas.json> --node <nodeId|title> [--canvas <id|title>]
  vibedream node add --dir <path|canvas.json> --proto <id> [--title <name>] [--text <txt>] [--prompt <txt>] [--file <path>] [--folder <dir>] [--target-canvas <id|title>] [--gate-mode <mode>] [--x <n> --y <n>]
  vibedream node update --dir <path|canvas.json> --node <nodeId|title> [--title <name>] [--text <txt>] [--prompt <txt>] [--profile <id>] [--param k=v ...] [--timeout-ms <ms>] [--file <path>] [--folder <dir>] [--target-canvas <id|title>]
  vibedream node gate-resolve --dir <path|canvas.json> --node <nodeId|title> --status approved|rejected|pending [--mode pause_for_human|auto_pass|checklist_only] [--feedback <txt>] [--bb-key <key>]
  vibedream node checklist-set --dir <path|canvas.json> --node <nodeId|title> [--item <id|idx|text> | --add <txt>] --status todo|verified_live|simulated_only|unverified|failed [--note <txt>]
  vibedream node checklist-export --dir <path|canvas.json> --node <nodeId|title>
  vibedream node delete --dir <path|canvas.json> --node <nodeId|title>
  vibedream edge list|add|delete --dir <path|canvas.json> [--from <id|title> --to <id|title>] [--edge <edgeId>] [--semantic Normal|TypeAssociation|StateTransition] [--branch Default|TrueBranch|FalseBranch]
  vibedream module-ir create --dir <path|canvas.json> --title <ClassName>
  vibedream module-ir set --dir <path|canvas.json> --node <nodeId|title> --path <IRPath> --value <val>
  vibedream configir scan --dir <path> [--filter all|toml|json|ini] [--out-dir <dir>]
  vibedream configir aggregate --dir <path> --out-dir <dir> [--array-policy auto_expand_items|positional] [--scope-mode group_by_path_pattern|group_by_schema|merge_all] [--exclude-noise i18n_and_meta|none] [--map-threshold <n>] [--glossary <file.json>] [--max-instances <n>] [--max-materialize <n>] [--group <name>] [--materialize]
  vibedream configir anchor-diff --template <tpl.json> --giant <giant.ir> [--out-dir <dir>]
  vibedream configir export-i18n --ws <path|canvas.json> --out-dir <dir>
  vibedream configir apply-i18n --ws <path|canvas.json> --i18n <file.json> [--no-stem-fallback]
  vibedream configir extract-template --giant <giant.ir> --out-dir <dir> [--existing <old.irt>] [--class-name <Name>] [--materialize]
  vibedream configir validate --ir <file.ir> [--rules <rules.json>] [--atomic-dir <dir>] [--out-dir <dir>]
  vibedream configir instantiate --template <file.irt|file.ir> --out-dir <dir> [--name <name>] [--materialize]
  vibedream configir write-back --ir <file.ir> --format toml|json|ini|ir|irt --out <file> [--preview-only]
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
