using System.IO.Compression;
using VibeDream.Core.Helpers;
using VibeDream.Core.IR;
using VibeDream.Core.Mods;

namespace VibeDream.Core.Workspace;

/// <summary>
/// 存档与多画布工作目录控制器（对齐 MDSet Studio）：
/// - 每个工作区目录下生成 *.vibedream 总关联文件（同时兼容 manifest.json）
/// - 一个工作区目录支持多张画布（canvases/*.json），向下兼容旧版单画布 graph.json
/// - 定制化“模块节点”直接以 .ir 特殊文件保存在项目存档 modules/ 中
/// - 支持导出/导入单文件 .vibedream.zip
/// </summary>
public sealed class WorkspaceArchiveController {
    public const string ProjectFileExtension = ".vibedream";
    public const string ManifestFileName = "manifest.json";
    public const string LegacyGraphFileName = "graph.json";
    public const string CanvasesDirName = "canvases";
    public const string ModulesDirName = "modules";
    public const string AssetsDirName = "assets";
    public const string ScriptsDirName = "scripts";

    public WorkspaceOpenResult CreateWorkspace(
        string targetDir,
        string title,
        ModRegistryController modRegistry,
        string? templateId = null) {
        string root = Path.GetFullPath(targetDir);
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, CanvasesDirName));
        Directory.CreateDirectory(Path.Combine(root, AssetsDirName));
        Directory.CreateDirectory(Path.Combine(root, ModulesDirName));
        Directory.CreateDirectory(Path.Combine(root, ScriptsDirName));

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string projectId = "proj_" + Guid.NewGuid().ToString("N")[..10];
        string safeTitle = string.IsNullOrWhiteSpace(title) ? "未命名工作台" : title.Trim();
        List<string> enabledMods = new() { "core" };

        TemplatePackManifest? template = null;
        if (!string.IsNullOrWhiteSpace(templateId) && modRegistry.TryGetTemplate(templateId, out TemplatePackManifest? found)) {
            template = found;
            foreach (string modId in found!.RequiredMods) {
                if (!enabledMods.Contains(modId, StringComparer.OrdinalIgnoreCase)) {
                    enabledMods.Add(modId);
                }
            }
        }

        string mainCanvasId = "canvas_" + Guid.NewGuid().ToString("N")[..8];
        CanvasPageEntry mainCanvas = new() {
            CanvasId = mainCanvasId,
            Title = "主画布",
            RelativePath = $"{CanvasesDirName}/{mainCanvasId}.json",
            CreatedAtMs = now,
            UpdatedAtMs = now
        };

        VibeProjectManifest manifest = new() {
            SchemaVersion = 3,
            ProjectId = projectId,
            Title = safeTitle,
            Description = template?.Description ?? "VibeDream 节点工作台",
            TemplateId = template?.TemplateId ?? "blank",
            EnabledMods = enabledMods,
            ActiveCanvasId = mainCanvasId,
            Canvases = new List<CanvasPageEntry> { mainCanvas },
            CreatedAtMs = now,
            UpdatedAtMs = now
        };

        CanvasGraphIR graph = new() {
            GraphId = mainCanvasId,
            Viewport = new GraphViewportIR { X = 110, Y = 80, Zoom = 0.92 },
            Blackboard = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ready"] = "true",
                ["hp"] = "85"
            }
        };

        // 依据模板种子节点、覆写参数与连线初始化主画布
        if (template != null && template.SeedNodes.Count > 0) {
            InstantiateSeedGraph(root, graph, template.SeedNodes, template.SeedEdges, enabledMods, modRegistry);
        }

        string projectFile = ResolveOrCreateProjectFilePath(root, safeTitle);
        SaveWorkspace(root, manifest, graph, mainCanvasId, projectFile);
        WorkspaceOpenResult opened = OpenWorkspace(projectFile);

        // 若模板声明了 subCanvases[]，自动在主画布下递归挂载全部子画布并保持主画布为当前激活画布
        if (template is { SubCanvases.Count: > 0 }) {
            HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(template.TemplateId)) visited.Add(template.TemplateId);
            InstantiateSubCanvasesRecursive(opened, modRegistry, mainCanvasId, template.SubCanvases, visited);
            opened = SwitchCanvas(opened, mainCanvasId);
        }

        return opened;
    }

    /// <summary> 支持传入工作区目录、*.vibedream 总关联文件、或直接传入 canvases/*.json 画布文件路径打开 </summary>
    public WorkspaceOpenResult OpenWorkspace(string pathOrDir, string? canvasId = null) {
        string full = Path.GetFullPath(pathOrDir);
        string root;
        string? explicitProjectFile = null;
        string? inferredCanvasSelector = null;

        if (File.Exists(full)) {
            string parentDir = Path.GetDirectoryName(full) ?? full;
            if (full.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase)) {
                root = parentDir;
                explicitProjectFile = full;
            }
            else if (full.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(parentDir), CanvasesDirName, StringComparison.OrdinalIgnoreCase)) {
                string? grandParent = Path.GetDirectoryName(parentDir);
                if (!string.IsNullOrWhiteSpace(grandParent)
                    && (FindProjectFileInDirectory(grandParent) != null || File.Exists(Path.Combine(grandParent, ManifestFileName)))) {
                    root = grandParent;
                    inferredCanvasSelector = $"{CanvasesDirName}/{Path.GetFileName(full)}";
                }
                else {
                    root = parentDir;
                }
            }
            else {
                root = parentDir;
            }
        }
        else {
            root = full;
        }

        string? projectFile = explicitProjectFile ?? FindProjectFileInDirectory(root);
        string manifestPath = Path.Combine(root, ManifestFileName);

        string? primaryMetaFile = projectFile ?? (File.Exists(manifestPath) ? manifestPath : null);
        if (string.IsNullOrEmpty(primaryMetaFile)) {
            throw new FileNotFoundException($"目录不是有效的 VibeDream 工作区（缺少 *{ProjectFileExtension} 或 {ManifestFileName}）", root);
        }

        VibeProjectManifest manifest = VibeJsonDefaults.Deserialize<VibeProjectManifest>(VibeJsonDefaults.ReadTextUtf8(primaryMetaFile))
            ?? new VibeProjectManifest { Title = Path.GetFileName(root) };

        if (string.IsNullOrEmpty(projectFile)) {
            projectFile = ResolveOrCreateProjectFilePath(root, manifest.Title);
        }

        // 确保多画布清单就绪（向下兼容旧版单文件 graph.json）
        bool migrated = EnsureCanvasesInitialized(root, manifest);

        string? targetSelector = !string.IsNullOrWhiteSpace(canvasId)
            ? canvasId
            : (inferredCanvasSelector ?? manifest.ActiveCanvasId);
        CanvasPageEntry? activeEntry = FindCanvasBySelector(manifest.Canvases, targetSelector)
            ?? FlattenCanvases(manifest.Canvases).FirstOrDefault();

        if (activeEntry == null) {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            activeEntry = new CanvasPageEntry {
                CanvasId = "canvas_" + Guid.NewGuid().ToString("N")[..8],
                Title = "主画布",
                RelativePath = $"{CanvasesDirName}/main.json",
                CreatedAtMs = now,
                UpdatedAtMs = now
            };
            manifest.Canvases.Add(activeEntry);
            migrated = true;
        }

        manifest.ActiveCanvasId = activeEntry.CanvasId;
        string graphPath = ResolveCanvasFilePath(root, activeEntry);

        CanvasGraphIR graph = File.Exists(graphPath)
            ? (VibeJsonDefaults.Deserialize<CanvasGraphIR>(VibeJsonDefaults.ReadTextUtf8(graphPath)) ?? new CanvasGraphIR { GraphId = activeEntry.CanvasId })
            : new CanvasGraphIR { GraphId = activeEntry.CanvasId };

        if (migrated || !File.Exists(projectFile)) {
            SaveWorkspace(root, manifest, graph, activeEntry.CanvasId, projectFile);
        }

        RefreshFileDirtyFlagsAndModuleIRs(root, graph);

        return new WorkspaceOpenResult {
            RootDir = root,
            ProjectFilePath = projectFile,
            ManifestPath = manifestPath,
            GraphPath = graphPath,
            ActiveCanvasId = activeEntry.CanvasId,
            Manifest = manifest,
            Graph = graph
        };
    }

    public void SaveWorkspace(
        string rootDir,
        VibeProjectManifest manifest,
        CanvasGraphIR graph,
        string? canvasId = null,
        string? projectFilePath = null) {
        string root = Path.GetFullPath(rootDir);
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, CanvasesDirName));

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        manifest.UpdatedAtMs = now;
        EnsureCanvasesInitialized(root, manifest);

        string targetId = !string.IsNullOrWhiteSpace(canvasId) ? canvasId : manifest.ActiveCanvasId;
        CanvasPageEntry? activeEntry = FindCanvasById(manifest.Canvases, targetId)
            ?? FlattenCanvases(manifest.Canvases).FirstOrDefault();

        if (activeEntry != null) {
            manifest.ActiveCanvasId = activeEntry.CanvasId;
            activeEntry.UpdatedAtMs = now;
            string canvasAbs = ResolveCanvasFilePath(root, activeEntry);
            VibeJsonDefaults.WriteTextAtomic(canvasAbs, VibeJsonDefaults.Serialize(graph));
        }

        // 同时保留根目录 graph.json 镜像以兼容旧 CLI/工具
        VibeJsonDefaults.WriteTextAtomic(Path.Combine(root, LegacyGraphFileName), VibeJsonDefaults.Serialize(graph));

        string projFile = !string.IsNullOrWhiteSpace(projectFilePath)
            ? projectFilePath
            : (FindProjectFileInDirectory(root) ?? ResolveOrCreateProjectFilePath(root, manifest.Title));

        string manifestJson = VibeJsonDefaults.Serialize(manifest);
        VibeJsonDefaults.WriteTextAtomic(projFile, manifestJson);
        VibeJsonDefaults.WriteTextAtomic(Path.Combine(root, ManifestFileName), manifestJson);
    }

    public CanvasPageEntry CreateCanvas(WorkspaceOpenResult ws, string title, string? parentCanvasId = null) {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string cid = "canvas_" + Guid.NewGuid().ToString("N")[..8];
        string safeTitle = string.IsNullOrWhiteSpace(title) ? $"新画布 {FlattenCanvases(ws.Manifest.Canvases).Count + 1}" : title.Trim();
        CanvasPageEntry entry = new() {
            CanvasId = cid,
            Title = safeTitle,
            RelativePath = $"{CanvasesDirName}/{cid}.json",
            CreatedAtMs = now,
            UpdatedAtMs = now
        };

        if (!string.IsNullOrWhiteSpace(parentCanvasId)) {
            CanvasPageEntry? parent = FindCanvasById(ws.Manifest.Canvases, parentCanvasId);
            if (parent != null) {
                parent.Children.Add(entry);
            }
            else {
                ws.Manifest.Canvases.Add(entry);
            }
        }
        else {
            ws.Manifest.Canvases.Add(entry);
        }

        CanvasGraphIR freshGraph = new() {
            GraphId = cid,
            Viewport = new GraphViewportIR { X = 110, Y = 80, Zoom = 0.92 },
            Blackboard = new Dictionary<string, string>(ws.Graph.Blackboard, StringComparer.Ordinal)
        };

        // 先保存当前画布再写入新画布并切换
        SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
        ws.ActiveCanvasId = cid;
        ws.Manifest.ActiveCanvasId = cid;
        ws.Graph = freshGraph;
        ws.GraphPath = ResolveCanvasFilePath(ws.RootDir, entry);
        SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, cid, ws.ProjectFilePath);
        return entry;
    }

    /// <summary> 在已有工作区的顶级画布下挂载一个模板整合包为新画布（并自动启用其所需模组） </summary>
    public CanvasPageEntry MountTemplateAsCanvas(
        WorkspaceOpenResult ws,
        ModRegistryController modRegistry,
        string templateId,
        string? customTitle = null,
        string? parentCanvasId = null) {
        if (!modRegistry.TryGetTemplate(templateId, out TemplatePackManifest? template) || template == null) {
            throw new InvalidOperationException($"未找到模板整合包: {templateId}");
        }

        // 自动启用该整合包所需的所有模组
        foreach (string modId in template.RequiredMods) {
            if (!ws.Manifest.EnabledMods.Contains(modId, StringComparer.OrdinalIgnoreCase)) {
                ws.Manifest.EnabledMods.Add(modId);
            }
        }

        // 若未指定父画布，默认挂载到第一个顶级画布下（或作为顶级画布）
        string? resolvedParentId = parentCanvasId;
        if (string.IsNullOrWhiteSpace(resolvedParentId) && ws.Manifest.Canvases.Count > 0) {
            resolvedParentId = ws.Manifest.Canvases[0].CanvasId;
        }

        string title = !string.IsNullOrWhiteSpace(customTitle) ? customTitle.Trim() : template.Name;
        CanvasPageEntry entry = CreateCanvas(ws, title, resolvedParentId);

        if (template.SeedNodes.Count > 0) {
            InstantiateSeedGraph(ws.RootDir, ws.Graph, template.SeedNodes, template.SeedEdges, ws.Manifest.EnabledMods, modRegistry);
        }

        SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, entry.CanvasId, ws.ProjectFilePath);

        if (template.SubCanvases is { Count: > 0 }) {
            HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase) { template.TemplateId };
            InstantiateSubCanvasesRecursive(ws, modRegistry, entry.CanvasId, template.SubCanvases, visited);
            WorkspaceOpenResult restored = SwitchCanvas(ws, entry.CanvasId);
            ws.ActiveCanvasId = restored.ActiveCanvasId;
            ws.Graph = restored.Graph;
            ws.GraphPath = restored.GraphPath;
            ws.Manifest = restored.Manifest;
        }

        return entry;
    }

    private void InstantiateSubCanvasesRecursive(
        WorkspaceOpenResult ws,
        ModRegistryController modRegistry,
        string parentCanvasId,
        IReadOnlyList<TemplateSubCanvasManifest> subCanvases,
        HashSet<string> visitedTemplateIds) {
        for (int i = 0; i < subCanvases.Count; i++) {
            TemplateSubCanvasManifest sub = subCanvases[i];
            List<TemplateSeedNode> seedNodes = sub.SeedNodes;
            List<TemplateSeedEdge> seedEdges = sub.SeedEdges;
            List<TemplateSubCanvasManifest> nestedSubs = sub.SubCanvases;
            string subTitle = !string.IsNullOrWhiteSpace(sub.Title)
                ? sub.Title.Trim()
                : (!string.IsNullOrWhiteSpace(sub.CanvasKey) ? sub.CanvasKey.Trim() : $"子画布 {i + 1}");

            TemplatePackManifest? refTpl = null;
            if (!string.IsNullOrWhiteSpace(sub.MountTemplateId)
                && modRegistry.TryGetTemplate(sub.MountTemplateId, out TemplatePackManifest? found)
                && found != null) {
                refTpl = found;
                foreach (string reqMod in refTpl.RequiredMods) {
                    if (!ws.Manifest.EnabledMods.Contains(reqMod, StringComparer.OrdinalIgnoreCase)) {
                        ws.Manifest.EnabledMods.Add(reqMod);
                    }
                }

                if (seedNodes.Count == 0 && visitedTemplateIds.Add(refTpl.TemplateId)) {
                    seedNodes = refTpl.SeedNodes;
                    seedEdges = refTpl.SeedEdges;
                    if (nestedSubs.Count == 0 && refTpl.SubCanvases.Count > 0) {
                        nestedSubs = refTpl.SubCanvases;
                    }
                }
            }

            CanvasPageEntry childEntry = CreateCanvas(ws, subTitle, parentCanvasId);
            if (seedNodes.Count > 0) {
                InstantiateSeedGraph(ws.RootDir, ws.Graph, seedNodes, seedEdges, ws.Manifest.EnabledMods, modRegistry);
            }

            SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, childEntry.CanvasId, ws.ProjectFilePath);

            if (nestedSubs is { Count: > 0 }) {
                InstantiateSubCanvasesRecursive(ws, modRegistry, childEntry.CanvasId, nestedSubs, visitedTemplateIds);
            }
        }
    }

    private void InstantiateSeedGraph(
        string workspaceRoot,
        CanvasGraphIR graph,
        IReadOnlyList<TemplateSeedNode> seedNodes,
        IReadOnlyList<TemplateSeedEdge> seedEdges,
        IReadOnlyList<string> enabledMods,
        ModRegistryController modRegistry) {
        Dictionary<string, CanvasNodeIR> refMap = new(StringComparer.Ordinal);
        foreach (TemplateSeedNode seed in seedNodes) {
            if (!modRegistry.TryGetPrototype(seed.PrototypeId, enabledMods, out NodePrototypeManifest? proto) || proto == null) {
                continue;
            }

            CanvasNodeIR node = PrototypeFactoryHelper.CreateNodeFromPrototype(proto, seed.X, seed.Y, seed.Title);
            if (seed.Width.HasValue && seed.Width.Value >= 120) node.Width = seed.Width.Value;
            if (seed.Height.HasValue && seed.Height.Value >= 110) node.Height = seed.Height.Value;
            if (!string.IsNullOrWhiteSpace(seed.TextContent)) {
                node.TextContent = seed.TextContent;
            }
            if (!string.IsNullOrWhiteSpace(seed.FilePath)) node.FilePath = seed.FilePath;
            if (!string.IsNullOrWhiteSpace(seed.TargetCanvasId)) node.TargetCanvasId = seed.TargetCanvasId;
            if (seed.HumanGate != null) node.HumanGate = seed.HumanGate;
            if (seed.Group != null) node.Group = seed.Group;
            if (seed.Checklist is { Count: > 0 }) node.Checklist = seed.Checklist;

            // 1. 槽位默认值覆写（按 SlotId 或 Name 匹配）
            if (seed.SlotOverrides is { Count: > 0 }) {
                foreach (KeyValuePair<string, string> ov in seed.SlotOverrides) {
                    NodeSlotIR? targetSlot = node.Slots.FirstOrDefault(s =>
                        string.Equals(s.SlotId, ov.Key, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(s.Name, ov.Key, StringComparison.OrdinalIgnoreCase));
                    if (targetSlot != null) {
                        targetSlot.ValuePreview = ov.Value;
                    }
                }
            }

            // 2. 执行节点配置文件与参数覆写
            if (node.PrimitiveKind == NodePrimitiveKind.ExecutionContainer) {
                node.Execution ??= new ExecutionSpecIR();
                string? desiredProfileId = !string.IsNullOrWhiteSpace(seed.ExecutionProfileId)
                    ? seed.ExecutionProfileId
                    : (!string.Equals(node.Execution.ModelPresetId, "default", StringComparison.OrdinalIgnoreCase)
                        ? node.Execution.ModelPresetId
                        : null);
                if (!string.IsNullOrWhiteSpace(desiredProfileId)
                    && modRegistry.TryGetMod(node.ModId, out ModManifest? ownerMod)
                    && ownerMod != null) {
                    ModExecutionProfile? profile = ownerMod.Profiles.FirstOrDefault(p =>
                        string.Equals(p.Id, desiredProfileId, StringComparison.OrdinalIgnoreCase));
                    if (profile != null) {
                        node.Execution.ModelPresetId = profile.Id;
                        node.Execution.ConfigProfileName = profile.Name;
                        node.Execution.Parameters = new Dictionary<string, string>(profile.Parameters, StringComparer.Ordinal);
                        if (profile.TimeoutMs.HasValue) {
                            node.Execution.TimeoutMs = profile.TimeoutMs.Value;
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(seed.ExecutionProfileId)) {
                        node.Execution.ModelPresetId = seed.ExecutionProfileId;
                    }
                }

                if (seed.ExecutionParams is { Count: > 0 }) {
                    node.Execution.Parameters ??= new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (KeyValuePair<string, string> kv in seed.ExecutionParams) {
                        node.Execution.Parameters[kv.Key] = kv.Value;
                    }
                }

                if (seed.ExecutionScriptKind.HasValue) {
                    node.Execution.ScriptKind = seed.ExecutionScriptKind.Value;
                }
                if (seed.ExecutionScriptContent != null) {
                    node.Execution.ScriptContent = seed.ExecutionScriptContent;
                    node.Execution.ScriptFilePath = null;
                }
                if (seed.ExecutionTimeoutMs.HasValue && seed.ExecutionTimeoutMs.Value >= 0) {
                    node.Execution.TimeoutMs = seed.ExecutionTimeoutMs.Value;
                }
            }

            // 3. 行为节点条件/黑板/意图覆写
            if (node.PrimitiveKind == NodePrimitiveKind.BehaviorContainer && seed.BehaviorOverrides != null) {
                node.Behavior ??= new BehaviorSpecIR();
                TemplateBehaviorOverride bo = seed.BehaviorOverrides;
                if (bo.ControlKind.HasValue) node.Behavior.ControlKind = bo.ControlKind.Value;
                if (!string.IsNullOrWhiteSpace(bo.IntentExpression)) node.Behavior.IntentExpression = bo.IntentExpression;
                if (!string.IsNullOrWhiteSpace(bo.BlackboardKey)) node.Behavior.BlackboardKey = bo.BlackboardKey;
                if (!string.IsNullOrWhiteSpace(bo.CompareOp)) node.Behavior.CompareOp = bo.CompareOp;
                if (bo.CompareValue != null) node.Behavior.CompareValue = bo.CompareValue;
                if (!string.IsNullOrWhiteSpace(bo.WriteBlackboardKey)) node.Behavior.WriteBlackboardKey = bo.WriteBlackboardKey;
                if (bo.WriteBlackboardValue != null) node.Behavior.WriteBlackboardValue = bo.WriteBlackboardValue;
                if (!string.IsNullOrWhiteSpace(bo.OpName)) node.Behavior.OpName = bo.OpName;
                if (!string.IsNullOrWhiteSpace(bo.SubTreeId)) node.Behavior.SubTreeId = bo.SubTreeId;
                if (bo.DurationSec.HasValue) node.Behavior.DurationSec = bo.DurationSec.Value;
                if (bo.RepeatCount.HasValue) node.Behavior.RepeatCount = bo.RepeatCount.Value;
            }

            if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                ConfigIR.IR moduleIr = node.Slots.Count > 0
                    ? ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots)
                    : ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title);
                SaveModuleNodeIrFile(workspaceRoot, node, moduleIr);
            }

            graph.Nodes.Add(node);
            if (!string.IsNullOrWhiteSpace(seed.RefKey)) {
                refMap[seed.RefKey] = node;
            }
        }

        foreach (TemplateSeedEdge seedEdge in seedEdges) {
            if (refMap.TryGetValue(seedEdge.SourceRefKey, out CanvasNodeIR? src)
                && refMap.TryGetValue(seedEdge.TargetRefKey, out CanvasNodeIR? tgt)) {
                graph.Edges.Add(new CanvasEdgeIR {
                    EdgeId = "edge_" + Guid.NewGuid().ToString("N")[..8],
                    SourceNodeId = src.NodeId,
                    TargetNodeId = tgt.NodeId,
                    SemanticKind = seedEdge.SemanticKind,
                    BranchKind = seedEdge.BranchKind,
                    Label = seedEdge.Label ?? string.Empty
                });
            }
        }
    }

    public bool RenameCanvas(WorkspaceOpenResult ws, string canvasId, string newTitle) {
        CanvasPageEntry? target = FindCanvasById(ws.Manifest.Canvases, canvasId);
        if (target == null || string.IsNullOrWhiteSpace(newTitle)) return false;
        target.Title = newTitle.Trim();
        target.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
        return true;
    }

    public bool DeleteCanvas(WorkspaceOpenResult ws, string canvasId) {
        List<CanvasPageEntry> flat = FlattenCanvases(ws.Manifest.Canvases);
        if (flat.Count <= 1) {
            return false; // 至少保留一张画布
        }

        CanvasPageEntry? removed = RemoveCanvasById(ws.Manifest.Canvases, canvasId);
        if (removed == null) return false;

        foreach (CanvasPageEntry c in FlattenCanvases(new List<CanvasPageEntry> { removed })) {
            string path = ResolveCanvasFilePath(ws.RootDir, c);
            if (File.Exists(path)) {
                try { File.Delete(path); } catch { }
            }
        }

        if (FindCanvasById(ws.Manifest.Canvases, ws.ActiveCanvasId) == null) {
            CanvasPageEntry fallback = FlattenCanvases(ws.Manifest.Canvases).First();
            ws.ActiveCanvasId = fallback.CanvasId;
            ws.Manifest.ActiveCanvasId = fallback.CanvasId;
            ws.GraphPath = ResolveCanvasFilePath(ws.RootDir, fallback);
            ws.Graph = File.Exists(ws.GraphPath)
                ? (VibeJsonDefaults.Deserialize<CanvasGraphIR>(VibeJsonDefaults.ReadTextUtf8(ws.GraphPath)) ?? new CanvasGraphIR { GraphId = fallback.CanvasId })
                : new CanvasGraphIR { GraphId = fallback.CanvasId };
        }

        SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
        return true;
    }

    public WorkspaceOpenResult SwitchCanvas(WorkspaceOpenResult ws, string targetCanvasId) {
        SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
        WorkspaceOpenResult switched = OpenWorkspace(ws.ProjectFilePath, targetCanvasId);
        // 将切换后的目标 activeCanvasId 与根 graph.json 同步落盘，避免重开或 CLI ws info 停留在旧画布
        SaveWorkspace(switched.RootDir, switched.Manifest, switched.Graph, switched.ActiveCanvasId, switched.ProjectFilePath);
        return switched;
    }

    /// <summary> 将模块节点关联的 ConfigIR 保存为存档内特殊文件 modules/<nodeId>.ir </summary>
    public string SaveModuleNodeIrFile(string workspaceRoot, CanvasNodeIR moduleNode, ConfigIR.IR ir, bool refreshSlots = true) {
        string relPath = $"{ModulesDirName}/{FileHashWatchHelper.SanitizeFileName(moduleNode.NodeId)}.ir";
        string absPath = Path.Combine(workspaceRoot, relPath);
        VibeJsonDefaults.WriteTextAtomic(absPath, ir.ToString());
        moduleNode.ConfigIrFilePath = relPath;
        if (refreshSlots) {
            moduleNode.Slots = ConfigIRModuleBridge.ExtractModuleSlots(ir);
        }
        moduleNode.SourceFileHash = FileHashWatchHelper.ComputeFileSha256(absPath);
        moduleNode.IsFileDirty = false;
        return absPath;
    }

    /// <summary> 将外部文件导入到工作区 assets/ 目录并返回相对路径与 SHA-256 </summary>
    public (string RelativePath, string Sha256) ImportAssetFile(string workspaceRoot, string sourceFilePath) {
        if (!File.Exists(sourceFilePath)) {
            throw new FileNotFoundException("待导入的本地文件不存在", sourceFilePath);
        }

        string sha = FileHashWatchHelper.ComputeFileSha256(sourceFilePath);
        string safeName = FileHashWatchHelper.SanitizeFileName(Path.GetFileName(sourceFilePath));
        string assetsDir = Path.Combine(workspaceRoot, AssetsDirName);
        Directory.CreateDirectory(assetsDir);

        string targetName = $"{sha[..8]}_{safeName}";
        string targetAbs = Path.Combine(assetsDir, targetName);
        if (!File.Exists(targetAbs)) {
            File.Copy(sourceFilePath, targetAbs, overwrite: false);
        }

        return ($"{AssetsDirName}/{targetName}", sha);
    }

    /// <summary> 将工作目录打包导出为单文件 .vibedream.zip（自动剔除 .runtime 临时缓存，目标位于工作区内时防自包含与占用冲突） </summary>
    public void ExportWorkspaceZip(string workspaceRoot, string destinationZipPath) {
        string root = Path.GetFullPath(workspaceRoot);
        string dest = Path.GetFullPath(destinationZipPath);
        string? destDir = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(destDir)) {
            Directory.CreateDirectory(destDir);
        }

        string tempZip = Path.Combine(Path.GetTempPath(), $"vibedream_export_{Guid.NewGuid():N}.zip");
        try {
            using (ZipArchive archive = ZipFile.Open(tempZip, ZipArchiveMode.Create)) {
                foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) {
                    string fullFile = Path.GetFullPath(file);
                    if (string.Equals(fullFile, dest, StringComparison.OrdinalIgnoreCase)) {
                        continue;
                    }

                    string rel = Path.GetRelativePath(root, fullFile).Replace('\\', '/');
                    if (rel.StartsWith(".runtime/", StringComparison.OrdinalIgnoreCase)) {
                        continue;
                    }

                    archive.CreateEntryFromFile(fullFile, rel, CompressionLevel.Optimal);
                }
            }

            File.Move(tempZip, dest, overwrite: true);
        }
        finally {
            if (File.Exists(tempZip)) {
                try { File.Delete(tempZip); } catch { }
            }
        }
    }

    /// <summary> 解压单文件 .vibedream.zip 到目标工作目录并打开（含 ZipSlip 防护与条目/体积上限防 Zip Bomb） </summary>
    public WorkspaceOpenResult ImportWorkspaceZip(
        string zipPath,
        string targetExtractDir,
        int maxEntries = FileHashWatchHelper.MaxZipEntryCount,
        long maxSingleFileBytes = FileHashWatchHelper.MaxZipSingleFileBytes,
        long maxTotalBytes = FileHashWatchHelper.MaxZipTotalBytes) {
        string targetRoot = Path.GetFullPath(targetExtractDir);
        bool createdDir = !Directory.Exists(targetRoot);
        Directory.CreateDirectory(targetRoot);

        try {
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            int entryCount = 0;
            long cumulativeBytes = 0;
            foreach (ZipArchiveEntry entry in archive.Entries) {
                if (string.IsNullOrEmpty(entry.Name)) {
                    continue;
                }

                entryCount++;
                if (entryCount > maxEntries) {
                    throw new InvalidOperationException($"ZIP 条目数超过安全上限 ({maxEntries})，已中止导入。");
                }

                string outPath = Path.GetFullPath(Path.Combine(targetRoot, entry.FullName));
                if (!FileHashWatchHelper.IsPathInsideRoot(targetRoot, outPath)) {
                    throw new InvalidOperationException($"检测到非法 ZipSlip 路径: {entry.FullName}");
                }

                FileHashWatchHelper.ExtractZipEntryBounded(
                    entry,
                    outPath,
                    ref cumulativeBytes,
                    maxSingleFileBytes,
                    maxTotalBytes);
            }

            return OpenWorkspace(targetRoot);
        }
        catch {
            if (createdDir && Directory.Exists(targetRoot)) {
                try { Directory.Delete(targetRoot, recursive: true); } catch { }
            }
            throw;
        }
    }

    public void RefreshFileDirtyFlagsAndModuleIRs(string workspaceRoot, CanvasGraphIR graph) {
        for (int i = 0; i < graph.Nodes.Count; i++) {
            CanvasNodeIR node = graph.Nodes[i];
            if (node.PrimitiveKind == NodePrimitiveKind.FileContainer && !string.IsNullOrWhiteSpace(node.FilePath)) {
                string abs = Path.IsPathRooted(node.FilePath)
                    ? node.FilePath
                    : Path.GetFullPath(Path.Combine(workspaceRoot, node.FilePath));
                if (File.Exists(abs)) {
                    string currentHash = FileHashWatchHelper.ComputeFileSha256(abs);
                    if (!string.IsNullOrEmpty(node.SourceFileHash) && node.SourceFileHash != currentHash) {
                        node.IsFileDirty = true;
                    }
                    else if (string.IsNullOrEmpty(node.SourceFileHash)) {
                        node.SourceFileHash = currentHash;
                    }
                }
            }
            else if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer && !string.IsNullOrWhiteSpace(node.ConfigIrFilePath)) {
                string abs = Path.GetFullPath(Path.Combine(workspaceRoot, node.ConfigIrFilePath));
                if (File.Exists(abs)) {
                    string currentHash = FileHashWatchHelper.ComputeFileSha256(abs);
                    bool diskChanged = !string.IsNullOrEmpty(node.SourceFileHash) && node.SourceFileHash != currentHash;
                    if ((node.Slots.Count == 0 || diskChanged)
                        && ConfigIRModuleBridge.TryParseFromFile(abs, out ConfigIR.IR? ir, out _)
                        && ir != null) {
                        node.Slots = ConfigIRModuleBridge.ExtractModuleSlots(ir);
                    }
                    node.SourceFileHash = currentHash;
                    node.IsFileDirty = false;
                }
            }
        }
    }

    public static string? FindProjectFileInDirectory(string rootDir) {
        if (!Directory.Exists(rootDir)) return null;
        string[] matches = Directory.GetFiles(rootDir, $"*{ProjectFileExtension}", SearchOption.TopDirectoryOnly);
        return matches.Length > 0 ? matches[0] : null;
    }

    public static string ResolveOrCreateProjectFilePath(string rootDir, string title) {
        string? existing = FindProjectFileInDirectory(rootDir);
        if (!string.IsNullOrEmpty(existing)) return existing;
        string safe = FileHashWatchHelper.SanitizeFileName(title, "workspace");
        return Path.Combine(rootDir, safe + ProjectFileExtension);
    }

    public static List<CanvasPageEntry> FlattenCanvases(List<CanvasPageEntry> nodes) {
        List<CanvasPageEntry> list = new();
        void Walk(List<CanvasPageEntry> items) {
            for (int i = 0; i < items.Count; i++) {
                list.Add(items[i]);
                if (items[i].Children.Count > 0) Walk(items[i].Children);
            }
        }

        Walk(nodes);
        return list;
    }

    public static CanvasPageEntry? FindCanvasById(List<CanvasPageEntry> nodes, string? id) {
        if (string.IsNullOrWhiteSpace(id)) return null;
        for (int i = 0; i < nodes.Count; i++) {
            if (string.Equals(nodes[i].CanvasId, id, StringComparison.Ordinal)) return nodes[i];
            CanvasPageEntry? sub = FindCanvasById(nodes[i].Children, id);
            if (sub != null) return sub;
        }

        return null;
    }

    private static CanvasPageEntry? RemoveCanvasById(List<CanvasPageEntry> nodes, string id) {
        for (int i = 0; i < nodes.Count; i++) {
            if (string.Equals(nodes[i].CanvasId, id, StringComparison.Ordinal)) {
                CanvasPageEntry target = nodes[i];
                nodes.RemoveAt(i);
                return target;
            }

            CanvasPageEntry? sub = RemoveCanvasById(nodes[i].Children, id);
            if (sub != null) return sub;
        }

        return null;
    }

    private static bool EnsureCanvasesInitialized(string root, VibeProjectManifest manifest) {
        if (manifest.Canvases.Count > 0) {
            return false;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string mainId = "canvas_main";
        string relPath = $"{CanvasesDirName}/{mainId}.json";
        string absPath = Path.Combine(root, relPath);
        string legacyGraph = Path.Combine(root, LegacyGraphFileName);

        Directory.CreateDirectory(Path.Combine(root, CanvasesDirName));
        if (File.Exists(legacyGraph) && !File.Exists(absPath)) {
            File.Copy(legacyGraph, absPath, overwrite: false);
        }

        manifest.Canvases.Add(new CanvasPageEntry {
            CanvasId = mainId,
            Title = "主画布",
            RelativePath = relPath,
            CreatedAtMs = now,
            UpdatedAtMs = now
        });
        manifest.ActiveCanvasId = mainId;
        manifest.SchemaVersion = 3;
        return true;
    }

    public static CanvasPageEntry? FindCanvasBySelector(List<CanvasPageEntry> nodes, string? selector) {
        if (string.IsNullOrWhiteSpace(selector)) return null;
        string trimmed = selector.Trim();
        string norm = trimmed.Replace('\\', '/');
        List<CanvasPageEntry> flat = FlattenCanvases(nodes);
        return flat.FirstOrDefault(c => string.Equals(c.CanvasId, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? flat.FirstOrDefault(c => string.Equals(c.RelativePath.Replace('\\', '/'), norm, StringComparison.OrdinalIgnoreCase))
            ?? flat.FirstOrDefault(c => string.Equals(Path.GetFileName(c.RelativePath), Path.GetFileName(norm), StringComparison.OrdinalIgnoreCase))
            ?? flat.FirstOrDefault(c => string.Equals(c.Title, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static string ResolveCanvasFilePath(string root, CanvasPageEntry entry) {
        string candidate = Path.GetFullPath(Path.Combine(root, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
        return FileHashWatchHelper.IsPathInsideRoot(root, candidate)
            ? candidate
            : Path.Combine(root, CanvasesDirName, $"{FileHashWatchHelper.SanitizeFileName(entry.CanvasId, "main")}.json");
    }
}
