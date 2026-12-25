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

        // 依据模板种子节点与连线初始化主画布
        if (template != null && template.SeedNodes.Count > 0) {
            Dictionary<string, CanvasNodeIR> refMap = new(StringComparer.Ordinal);
            foreach (TemplateSeedNode seed in template.SeedNodes) {
                if (!modRegistry.TryGetPrototype(seed.PrototypeId, enabledMods, out NodePrototypeManifest? proto) || proto == null) {
                    continue;
                }

                CanvasNodeIR node = PrototypeFactoryHelper.CreateNodeFromPrototype(proto, seed.X, seed.Y, seed.Title);
                if (!string.IsNullOrWhiteSpace(seed.TextContent)) {
                    node.TextContent = seed.TextContent;
                }

                if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                    ConfigIR.IR moduleIr = node.Slots.Count > 0
                        ? ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots)
                        : ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title);
                    SaveModuleNodeIrFile(root, node, moduleIr);
                }

                graph.Nodes.Add(node);
                if (!string.IsNullOrWhiteSpace(seed.RefKey)) {
                    refMap[seed.RefKey] = node;
                }
            }

            foreach (TemplateSeedEdge seedEdge in template.SeedEdges) {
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

        string projectFile = ResolveOrCreateProjectFilePath(root, safeTitle);
        SaveWorkspace(root, manifest, graph, mainCanvasId, projectFile);
        return OpenWorkspace(projectFile);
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
            Dictionary<string, CanvasNodeIR> refMap = new(StringComparer.Ordinal);
            foreach (TemplateSeedNode seed in template.SeedNodes) {
                if (!modRegistry.TryGetPrototype(seed.PrototypeId, ws.Manifest.EnabledMods, out NodePrototypeManifest? proto) || proto == null) {
                    continue;
                }

                CanvasNodeIR node = PrototypeFactoryHelper.CreateNodeFromPrototype(proto, seed.X, seed.Y, seed.Title);
                if (!string.IsNullOrWhiteSpace(seed.TextContent)) {
                    node.TextContent = seed.TextContent;
                }

                if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                    ConfigIR.IR moduleIr = node.Slots.Count > 0
                        ? ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots)
                        : ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title);
                    SaveModuleNodeIrFile(ws.RootDir, node, moduleIr);
                }

                ws.Graph.Nodes.Add(node);
                if (!string.IsNullOrWhiteSpace(seed.RefKey)) {
                    refMap[seed.RefKey] = node;
                }
            }

            foreach (TemplateSeedEdge seedEdge in template.SeedEdges) {
                if (refMap.TryGetValue(seedEdge.SourceRefKey, out CanvasNodeIR? src)
                    && refMap.TryGetValue(seedEdge.TargetRefKey, out CanvasNodeIR? tgt)) {
                    ws.Graph.Edges.Add(new CanvasEdgeIR {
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

        SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, entry.CanvasId, ws.ProjectFilePath);
        return entry;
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
        return OpenWorkspace(ws.ProjectFilePath, targetCanvasId);
    }

    /// <summary> 将模块节点关联的 ConfigIR 保存为存档内特殊文件 modules/<nodeId>.ir </summary>
    public string SaveModuleNodeIrFile(string workspaceRoot, CanvasNodeIR moduleNode, ConfigIR.IR ir) {
        string relPath = $"{ModulesDirName}/{FileHashWatchHelper.SanitizeFileName(moduleNode.NodeId)}.ir";
        string absPath = Path.Combine(workspaceRoot, relPath);
        VibeJsonDefaults.WriteTextAtomic(absPath, ir.ToString());
        moduleNode.ConfigIrFilePath = relPath;
        moduleNode.Slots = ConfigIRModuleBridge.ExtractModuleSlots(ir);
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

    /// <summary> 将工作目录打包导出为单文件 .vibedream.zip（自动剔除 .runtime 临时缓存） </summary>
    public void ExportWorkspaceZip(string workspaceRoot, string destinationZipPath) {
        string root = Path.GetFullPath(workspaceRoot);
        string dest = Path.GetFullPath(destinationZipPath);
        string? destDir = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(destDir)) {
            Directory.CreateDirectory(destDir);
        }

        if (File.Exists(dest)) {
            File.Delete(dest);
        }

        using ZipArchive archive = ZipFile.Open(dest, ZipArchiveMode.Create);
        foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith(".runtime/", StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            archive.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
        }
    }

    /// <summary> 解压单文件 .vibedream.zip 到目标工作目录并打开（含防 ZipSlip 路径守卫） </summary>
    public WorkspaceOpenResult ImportWorkspaceZip(string zipPath, string targetExtractDir) {
        string targetRoot = Path.GetFullPath(targetExtractDir);
        Directory.CreateDirectory(targetRoot);

        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries) {
            if (string.IsNullOrEmpty(entry.Name)) {
                continue;
            }

            string outPath = Path.GetFullPath(Path.Combine(targetRoot, entry.FullName));
            if (!FileHashWatchHelper.IsPathInsideRoot(targetRoot, outPath)) {
                throw new InvalidOperationException($"检测到非法 ZipSlip 路径: {entry.FullName}");
            }

            string? dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) {
                Directory.CreateDirectory(dir);
            }

            entry.ExtractToFile(outPath, overwrite: true);
        }

        return OpenWorkspace(targetRoot);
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
                if (File.Exists(abs) && ConfigIRModuleBridge.TryParseFromFile(abs, out ConfigIR.IR? ir, out _) && ir != null) {
                    node.Slots = ConfigIRModuleBridge.ExtractModuleSlots(ir);
                    node.SourceFileHash = FileHashWatchHelper.ComputeFileSha256(abs);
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
