using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using VibeDream.Core.Execution;
using VibeDream.Core.Helpers;
using VibeDream.Core.IR;
using VibeDream.Core.Mods;
using VibeDream.Core.Workspace;
using VibeDream.Desktop.Agents;
using VibeDream.Desktop.Helpers;
using WinForms = System.Windows.Forms;

namespace VibeDream.Desktop.Controllers;

public sealed class RpcRequestEnvelope {
    public string Id { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public JsonElement Params { get; set; }
}

public sealed class RpcResponseEnvelope {
    public string Id { get; set; } = string.Empty;
    public bool Ok { get; set; }
    public object? Result { get; set; }
    public string? Error { get; set; }
}

public sealed class RpcPushEventEnvelope {
    public string Event { get; set; } = string.Empty;
    public object? Payload { get; set; }
}

/// <summary>
/// 前后端 JSON-RPC IPC 桥控制器：衔接前端无语义画布壳与 C# Core 内核/ConfigIR/双执行器/模组注册表
/// </summary>
public sealed class CanvasBridgeController : IDisposable {
    private readonly DesktopSettingsAgent _settingsAgent;
    private readonly WorkspaceArchiveController _archiveController;
    private readonly ModRegistryController _modRegistry;
    private readonly PipelineDagRunner _dagRunner;
    private readonly BehaviorTreeRunner _btRunner;
    private readonly WorkspaceWatcherAgent _watcherAgent;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _runningNodeCts = new(StringComparer.Ordinal);
    private CancellationTokenSource? _runningDagCts;

    private CoreWebView2? _webView;
    private WorkspaceOpenResult? _activeWorkspace;
    private bool _disposed;

    public Action<string>? UpdateMainWindowTitleHandler { get; set; }
    public Action<string>? UpdateThemeChromeHandler { get; set; }
    public Action? ShowMainWindowHandler { get; set; }

    public string? ActiveWorkspaceRoot => _activeWorkspace?.RootDir;

    public CanvasBridgeController(DesktopSettingsAgent settingsAgent) {
        _settingsAgent = settingsAgent;
        _archiveController = new WorkspaceArchiveController();
        _modRegistry = new ModRegistryController(
            ModSearchPathResolver.ResolveSearchRoots(
                WebViewEnvironmentHelper.ResolveModsRootDir(),
                settingsAgent.UserModsDir));
        _dagRunner = new PipelineDagRunner(
            new ShellProcessDriver(),
            modId => _modRegistry.ResolveModRootDirectory(modId),
            ResolveModRuntimeContext,
            _modRegistry,
            _archiveController);
        _btRunner = new BehaviorTreeRunner();
        _watcherAgent = new WorkspaceWatcherAgent();
        _watcherAgent.ExternalFileChangedEvt += OnExternalFileChanged;
    }

    public void AttachWebView(CoreWebView2 coreWebView) {
        _webView = coreWebView;
        coreWebView.WebMessageReceived += async (_, args) => {
            await HandleWebMessageAsync(coreWebView, args.WebMessageAsJson);
        };
    }

    public void BroadcastEvent(string eventName, object? payload) {
        CoreWebView2? view = _webView;
        if (view == null) return;
        string json = VibeJsonDefaults.Serialize(new RpcPushEventEnvelope {
            Event = eventName,
            Payload = payload
        });
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => {
            try { view.PostWebMessageAsJson(json); } catch { }
        });
    }

    public void HandleShellOpenPath(string filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        ShowMainWindowHandler?.Invoke();
        if ((File.Exists(filePath) && filePath.EndsWith(WorkspaceArchiveController.ProjectFileExtension, StringComparison.OrdinalIgnoreCase))
            || (Directory.Exists(filePath) && (WorkspaceArchiveController.FindProjectFileInDirectory(filePath) != null || File.Exists(Path.Combine(filePath, WorkspaceArchiveController.ManifestFileName))))) {
            WorkspaceOpenResult ws = OpenAndActivateWorkspace(filePath);
            BroadcastEvent("workspaceOpened", BuildWorkspacePayload(ws));
        }
        else if (File.Exists(filePath) && filePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) {
            string extractDir = Path.Combine(
                _settingsAgent.DefaultWorkspacesDir,
                FileHashWatchHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(filePath)) + "_" + Guid.NewGuid().ToString("N")[..6]);
            WorkspaceOpenResult ws = _archiveController.ImportWorkspaceZip(filePath, extractDir);
            ActivateWorkspace(ws);
            BroadcastEvent("workspaceOpened", BuildWorkspacePayload(ws));
        }
    }

    private async Task HandleWebMessageAsync(CoreWebView2 view, string rawJson) {
        RpcRequestEnvelope? req = null;
        try {
            req = VibeJsonDefaults.Deserialize<RpcRequestEnvelope>(rawJson);
            if (req == null || string.IsNullOrWhiteSpace(req.Method)) {
                return;
            }

            object? result = await DispatchMethodAsync(req.Method, req.Params);
            PostResponse(view, new RpcResponseEnvelope { Id = req.Id, Ok = true, Result = result });
        }
        catch (Exception ex) {
            PostResponse(view, new RpcResponseEnvelope {
                Id = req?.Id ?? string.Empty,
                Ok = false,
                Error = ex.Message
            });
        }
    }

    private static void PostResponse(CoreWebView2 view, RpcResponseEnvelope resp) {
        string json = VibeJsonDefaults.Serialize(resp);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => {
            try { view.PostWebMessageAsJson(json); } catch { }
        });
    }

    private async Task<object?> DispatchMethodAsync(string method, JsonElement p) {
        switch (method) {
            case "app.init": {
                EnsureInitialWorkspaceLoaded();
                UpdateThemeChromeHandler?.Invoke(_settingsAgent.Current.Theme);
                return new {
                    dataRootDir = _settingsAgent.DataRootDir,
                    defaultDataRootDir = _settingsAgent.DefaultDataRootDir,
                    defaultWorkspacesDir = _settingsAgent.DefaultWorkspacesDir,
                    settings = _settingsAgent.Current,
                    mods = _modRegistry.AllMods,
                    templates = _modRegistry.AllTemplates,
                    modLoadIssues = _modRegistry.LoadIssues,
                    workspace = _activeWorkspace != null ? BuildWorkspacePayload(_activeWorkspace) : null
                };
            }

            case "ws.pickFolder": {
                string desc = GetString(p, "title") ?? "选择目录";
                string? initialPath = GetString(p, "initialPath");
                string? picked = PickFolderDialog(desc, initialPath);
                return new { path = picked };
            }

            case "ws.pickFile": {
                string title = GetString(p, "title") ?? "选择文件";
                string filter = GetString(p, "filter") ?? "所有文件 (*.*)|*.*";
                string? initialPath = GetString(p, "initialPath");
                string? picked = OpenFileDialog(title, filter, initialPath);
                return new { path = picked };
            }

            case "ws.create": {
                string title = GetString(p, "title") ?? "未命名工作台";
                string templateId = GetString(p, "templateId") ?? "blank";
                string? parentDir = GetString(p, "parentDir");
                string? customDir = GetString(p, "dir");
                string safeFolder = FileHashWatchHelper.SanitizeFileName(title, "project");
                string targetDir;
                if (!string.IsNullOrWhiteSpace(customDir)) {
                    targetDir = Path.GetFullPath(customDir);
                }
                else {
                    string baseParent = !string.IsNullOrWhiteSpace(parentDir)
                        ? Path.GetFullPath(parentDir)
                        : _settingsAgent.DefaultWorkspacesDir;
                    string candidate = Path.Combine(baseParent, safeFolder);
                    targetDir = Directory.Exists(candidate)
                        ? Path.Combine(baseParent, $"{safeFolder}_{Guid.NewGuid().ToString("N")[..5]}")
                        : candidate;
                }

                WorkspaceOpenResult ws = _archiveController.CreateWorkspace(targetDir, title, _modRegistry, templateId);
                ActivateWorkspace(ws);
                return BuildWorkspacePayload(ws);
            }

            case "ws.open": {
                string? dir = GetString(p, "dir");
                if (string.IsNullOrWhiteSpace(dir)) {
                    dir = OpenFileDialog("打开 VibeDream 工作区", "VibeDream 项目 (*.vibedream)|*.vibedream|工作区清单 (manifest.json)|manifest.json");
                    if (string.IsNullOrWhiteSpace(dir)) return null;
                }

                WorkspaceOpenResult ws = OpenAndActivateWorkspace(dir);
                return BuildWorkspacePayload(ws);
            }

            case "canvas.select": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string canvasId = GetString(p, "canvasId") ?? string.Empty;
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                WorkspaceOpenResult switched = _archiveController.SwitchCanvas(ws, canvasId);
                ActivateWorkspace(switched);
                return BuildWorkspacePayload(switched);
            }

            case "canvas.create": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string title = GetString(p, "title") ?? "新画布";
                string? parentCanvasId = GetString(p, "parentCanvasId");
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                _archiveController.CreateCanvas(ws, title, parentCanvasId);
                ActivateWorkspace(ws);
                return BuildWorkspacePayload(ws);
            }

            case "canvas.mountTemplate": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string templateId = GetString(p, "templateId") ?? string.Empty;
                string? title = GetString(p, "title");
                string? parentCanvasId = GetString(p, "parentCanvasId");
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                _archiveController.MountTemplateAsCanvas(ws, _modRegistry, templateId, title, parentCanvasId);
                ActivateWorkspace(ws);
                return BuildWorkspacePayload(ws);
            }

            case "canvas.rename": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string canvasId = GetString(p, "canvasId") ?? string.Empty;
                string title = GetString(p, "title") ?? string.Empty;
                _archiveController.RenameCanvas(ws, canvasId, title);
                _settingsAgent.RecordRecentProject(ws);
                return BuildWorkspacePayload(ws);
            }

            case "canvas.delete": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string canvasId = GetString(p, "canvasId") ?? string.Empty;
                if (!_archiveController.DeleteCanvas(ws, canvasId)) {
                    throw new InvalidOperationException("工作区至少需要保留一张画布。");
                }

                ActivateWorkspace(ws);
                return BuildWorkspacePayload(ws);
            }

            case "ws.save": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                if (p.TryGetProperty("title", out JsonElement titleEl) && !string.IsNullOrWhiteSpace(titleEl.GetString())) {
                    ws.Manifest.Title = titleEl.GetString()!.Trim();
                    UpdateMainWindowTitleHandler?.Invoke(ws.Manifest.Title);
                }

                _watcherAgent.MarkSelfWrite(ws.ProjectFilePath);
                _watcherAgent.MarkSelfWrite(ws.ManifestPath);
                _watcherAgent.MarkSelfWrite(ws.GraphPath);
                _watcherAgent.MarkSelfWrite(Path.Combine(ws.RootDir, WorkspaceArchiveController.LegacyGraphFileName));
                _archiveController.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
                _settingsAgent.RecordRecentProject(ws);
                return new { saved = true, updatedAtMs = ws.Manifest.UpdatedAtMs };
            }

            case "ws.exportZip": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string? targetZip = SaveFileDialog("导出单文件工作区归档 (.vibedream.zip)", $"{ws.Manifest.Title}.vibedream.zip", "VibeDream 归档包 (*.vibedream.zip)|*.vibedream.zip");
                if (string.IsNullOrWhiteSpace(targetZip)) return new { cancelled = true };
                _archiveController.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph);
                _archiveController.ExportWorkspaceZip(ws.RootDir, targetZip);
                return new { cancelled = false, zipPath = targetZip };
            }

            case "ws.importZip": {
                string? zipFile = OpenFileDialog("导入单文件工作区 (.vibedream.zip)", "VibeDream 归档包 (*.zip)|*.zip");
                if (string.IsNullOrWhiteSpace(zipFile)) return null;
                string extractDir = Path.Combine(
                    _settingsAgent.DefaultWorkspacesDir,
                    FileHashWatchHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(zipFile)) + "_" + Guid.NewGuid().ToString("N")[..6]);
                WorkspaceOpenResult ws = _archiveController.ImportWorkspaceZip(zipFile, extractDir);
                ActivateWorkspace(ws);
                return BuildWorkspacePayload(ws);
            }

            case "ws.togglePinRecent": {
                string rootDir = GetString(p, "rootDir") ?? string.Empty;
                _settingsAgent.TogglePinRecent(rootDir);
                return _settingsAgent.Current.RecentProjects;
            }

            case "ws.removeRecent": {
                string rootDir = GetString(p, "rootDir") ?? string.Empty;
                _settingsAgent.RemoveRecentShallow(rootDir);
                return _settingsAgent.Current.RecentProjects;
            }

            case "node.createFromPrototype": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string protoId = GetString(p, "prototypeId") ?? "core.text";
                double x = GetDouble(p, "x", 160);
                double y = GetDouble(p, "y", 140);
                string? title = GetString(p, "title");

                if (!_modRegistry.TryGetPrototype(protoId, ws.Manifest.EnabledMods, out NodePrototypeManifest? proto) || proto == null) {
                    throw new InvalidOperationException($"原型 '{protoId}' 不存在或所属模组未在当前项目中启用。");
                }

                CanvasNodeIR node = PrototypeFactoryHelper.CreateNodeFromPrototype(proto, x, y, title);
                // 若所属模组声明了真实执行配置文件且节点尚未绑定，默认绑定模组的 default_profile_id
                if (node.PrimitiveKind == NodePrimitiveKind.ExecutionContainer
                    && node.Execution != null
                    && string.Equals(node.Execution.ModelPresetId, "default", StringComparison.OrdinalIgnoreCase)
                    && _modRegistry.TryGetMod(node.ModId, out ModManifest? ownerMod)
                    && ownerMod != null
                    && ownerMod.Profiles.Count > 0) {
                    ModExecutionProfile? defProfile = ownerMod.Profiles.FirstOrDefault(p =>
                        string.Equals(p.Id, ownerMod.DefaultProfileId, StringComparison.OrdinalIgnoreCase))
                        ?? ownerMod.Profiles[0];
                    node.Execution.ModelPresetId = defProfile.Id;
                    node.Execution.ConfigProfileName = defProfile.Name;
                    node.Execution.Parameters = new Dictionary<string, string>(defProfile.Parameters, StringComparer.Ordinal);
                    if (defProfile.TimeoutMs.HasValue) {
                        node.Execution.TimeoutMs = defProfile.TimeoutMs.Value;
                    }
                    else if (defProfile.EstimatedRuntimeSec.HasValue && defProfile.EstimatedRuntimeSec.Value > 0) {
                        node.Execution.TimeoutMs = Math.Clamp(defProfile.EstimatedRuntimeSec.Value * 2000, 60_000, ShellProcessDriver.MaxTimeoutMs);
                    }
                }
                if (node.PrimitiveKind == NodePrimitiveKind.ModuleContainer) {
                    ConfigIR.IR ir = node.Slots.Count > 0
                        ? ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots)
                        : ConfigIRModuleBridge.CreateStarterClassModuleIR(node.Title);
                    string irAbs = _archiveController.SaveModuleNodeIrFile(ws.RootDir, node, ir);
                    _watcherAgent.MarkSelfWrite(irAbs);
                }

                ws.Graph.Nodes.Add(node);
                PersistActiveWorkspace(ws);
                return node;
            }

            case "file.importDropped": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string fileName = GetString(p, "fileName") ?? "dropped_file.bin";
                string base64Data = GetString(p, "base64Data") ?? string.Empty;
                byte[] bytes = Convert.FromBase64String(base64Data);
                string safeName = FileHashWatchHelper.SanitizeFileName(Path.GetFileName(fileName), "dropped");
                string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
                string relPath = $"assets/{sha[..8]}_{safeName}";
                string absPath = Path.Combine(ws.RootDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(absPath)!);
                _watcherAgent.MarkSelfWrite(absPath);
                File.WriteAllBytes(absPath, bytes);

                FileMediaSubKind subKind = PrototypeFactoryHelper.InferFileSubKind(safeName);
                string textPreview = subKind is FileMediaSubKind.Text or FileMediaSubKind.Code
                    ? VibeJsonDefaults.ReadTextUtf8(absPath)
                    : string.Empty;
                string protoId = PrototypeFactoryHelper.InferCorePrototypeByExtension(safeName);
                _modRegistry.TryGetPrototype(protoId, ws.Manifest.EnabledMods, out NodePrototypeManifest? proto);
                CanvasNodeIR created = PrototypeFactoryHelper.CreateNodeFromPrototype(
                    proto!,
                    GetDouble(p, "x", 160),
                    GetDouble(p, "y", 160),
                    Path.GetFileName(fileName));
                created.FilePath = relPath;
                created.FileSubKind = subKind;
                created.SourceFileHash = sha;
                created.IsFileDirty = false;
                if (!string.IsNullOrEmpty(textPreview)) created.TextContent = textPreview;
                ws.Graph.Nodes.Add(created);
                PersistActiveWorkspace(ws);
                return created;
            }

            case "file.pickAndBindFolder": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string? nodeId = GetString(p, "nodeId");
                string? initialPath = GetString(p, "initialPath");
                string? picked = PickFolderDialog("选择本地目录 / 工程根目录绑定到节点", initialPath);
                if (string.IsNullOrWhiteSpace(picked)) return null;

                string fullDir = Path.GetFullPath(picked);
                if (!Directory.Exists(fullDir)) {
                    throw new DirectoryNotFoundException($"目录不存在: {fullDir}");
                }

                string[] topDirs = Directory.GetDirectories(fullDir);
                string[] topFiles = Directory.GetFiles(fullDir);
                int totalCount = topDirs.Length + topFiles.Length;
                List<string> preview = topDirs.Select(d => Path.GetFileName(d) + "/")
                    .Concat(topFiles.Select(Path.GetFileName))
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Take(8)
                    .Select(x => x!)
                    .ToList();

                CanvasNodeIR? target = !string.IsNullOrWhiteSpace(nodeId)
                    ? ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    : null;

                if (target != null) {
                    target.FilePath = fullDir;
                    target.FileSubKind = FileMediaSubKind.Folder;
                    target.FolderFileCount = totalCount;
                    target.FolderEntriesPreview = preview;
                    if (string.Equals(target.Title, "目录 / 工程根", StringComparison.Ordinal)) {
                        target.Title = Path.GetFileName(fullDir);
                    }
                    target.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    PersistActiveWorkspace(ws);
                    return target;
                }

                _modRegistry.TryGetPrototype("core.file.folder", ws.Manifest.EnabledMods, out NodePrototypeManifest? proto);
                CanvasNodeIR created = PrototypeFactoryHelper.CreateNodeFromPrototype(
                    proto!,
                    GetDouble(p, "x", 160),
                    GetDouble(p, "y", 160),
                    Path.GetFileName(fullDir));
                created.FilePath = fullDir;
                created.FileSubKind = FileMediaSubKind.Folder;
                created.FolderFileCount = totalCount;
                created.FolderEntriesPreview = preview;
                ws.Graph.Nodes.Add(created);
                PersistActiveWorkspace(ws);
                return created;
            }

            case "file.pickAndBindNode": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string? nodeId = GetString(p, "nodeId");
                string? filter = GetString(p, "filter") ?? "所有文件 (*.*)|*.*";
                string? picked = OpenFileDialog("选择本地文件绑定到节点", filter);
                if (string.IsNullOrWhiteSpace(picked)) return null;

                (string relPath, string sha) = _archiveController.ImportAssetFile(ws.RootDir, picked);
                string importedAbs = Path.GetFullPath(Path.Combine(ws.RootDir, relPath.Replace('/', Path.DirectorySeparatorChar)));
                _watcherAgent.MarkSelfWrite(importedAbs);
                FileMediaSubKind subKind = PrototypeFactoryHelper.InferFileSubKind(picked);
                string textPreview = subKind is FileMediaSubKind.Text or FileMediaSubKind.Code
                    ? File.ReadAllText(picked)
                    : string.Empty;

                CanvasNodeIR? target = !string.IsNullOrWhiteSpace(nodeId)
                    ? ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    : null;

                if (target != null) {
                    target.FilePath = relPath;
                    target.FileSubKind = subKind;
                    target.SourceFileHash = sha;
                    target.IsFileDirty = false;
                    target.Title = Path.GetFileName(picked);
                    if (!string.IsNullOrEmpty(textPreview)) target.TextContent = textPreview;
                    PersistActiveWorkspace(ws);
                    return target;
                }

                string protoId = PrototypeFactoryHelper.InferCorePrototypeByExtension(picked);
                _modRegistry.TryGetPrototype(protoId, ws.Manifest.EnabledMods, out NodePrototypeManifest? proto);
                CanvasNodeIR created = PrototypeFactoryHelper.CreateNodeFromPrototype(
                    proto!,
                    GetDouble(p, "x", 160),
                    GetDouble(p, "y", 160),
                    Path.GetFileName(picked));
                created.FilePath = relPath;
                created.FileSubKind = subKind;
                created.SourceFileHash = sha;
                created.TextContent = textPreview;
                ws.Graph.Nodes.Add(created);
                PersistActiveWorkspace(ws);
                return created;
            }

            case "file.refreshNode": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException("未找到指定节点");
                if (string.IsNullOrWhiteSpace(node.FilePath)) {
                    return node;
                }

                string rootFull = Path.GetFullPath(ws.RootDir);
                string absPath = Path.IsPathRooted(node.FilePath)
                    ? Path.GetFullPath(node.FilePath)
                    : Path.GetFullPath(Path.Combine(rootFull, node.FilePath.Replace('/', Path.DirectorySeparatorChar)));
                List<string> allowedRoots = CollectAllowedReadOnlyRoots(ws);
                if (!FileHashWatchHelper.IsPathAllowedForRead(rootFull, allowedRoots, absPath)) {
                    throw new UnauthorizedAccessException($"拒绝刷新未授权的外部文件: {node.FilePath}（请在工作区配置 allowedReadOnlyRoots 或绑定对应目录节点）");
                }
                if (!File.Exists(absPath)) {
                    throw new FileNotFoundException($"磁盘文件不存在: {node.FilePath}");
                }

                byte[] bytes = File.ReadAllBytes(absPath);
                node.SourceFileHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
                node.IsFileDirty = false;
                if (node.FileSubKind is FileMediaSubKind.Text or FileMediaSubKind.Code) {
                    string rawText = VibeJsonDefaults.ReadTextUtf8(absPath);
                    node.TextContent = FileHashWatchHelper.ExtractContentSlice(rawText, node.ContentSliceAnchor);
                }
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                PersistActiveWorkspace(ws);
                return node;
            }

            case "file.openExternal": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string? nodeId = GetString(p, "nodeId");
                string? rawPath = GetString(p, "path");
                int? line = null;
                if (p.TryGetProperty("line", out JsonElement lineEl) && lineEl.TryGetInt32(out int lVal) && lVal > 0) {
                    line = lVal;
                }

                if (!string.IsNullOrWhiteSpace(nodeId)) {
                    CanvasNodeIR? node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId);
                    if (node != null) {
                        if (!string.IsNullOrWhiteSpace(node.SourceRef)) {
                            int colon = node.SourceRef.LastIndexOf(':');
                            if (colon > 2 && int.TryParse(node.SourceRef[(colon + 1)..], out int parsedLine)) {
                                rawPath ??= node.SourceRef[..colon];
                                line ??= parsedLine;
                            }
                            else {
                                rawPath ??= node.SourceRef;
                            }
                        }
                        rawPath ??= node.FilePath;
                    }
                }

                if (string.IsNullOrWhiteSpace(rawPath)) {
                    throw new InvalidOperationException("节点未绑定可外部打开的文件或源码引用。");
                }

                string rootFull = Path.GetFullPath(ws.RootDir);
                string absPath = Path.IsPathRooted(rawPath)
                    ? Path.GetFullPath(rawPath)
                    : Path.GetFullPath(Path.Combine(rootFull, rawPath.Replace('/', Path.DirectorySeparatorChar)));
                List<string> allowedRoots = CollectAllowedReadOnlyRoots(ws);
                if (!FileHashWatchHelper.IsPathAllowedForRead(rootFull, allowedRoots, absPath)) {
                    throw new UnauthorizedAccessException($"拒绝外部打开未授权路径: {rawPath}");
                }
                if (!File.Exists(absPath) && !Directory.Exists(absPath)) {
                    throw new FileNotFoundException($"目标路径不存在: {absPath}");
                }

                string ext = Path.GetExtension(absPath).ToLowerInvariant();
                if (line.HasValue && ext is not ".md" and not ".mdset") {
                    try {
                        ProcessStartInfo vsPsi = new("code") { UseShellExecute = false, CreateNoWindow = true };
                        vsPsi.ArgumentList.Add("--goto");
                        vsPsi.ArgumentList.Add($"{absPath}:{line.Value}");
                        Process.Start(vsPsi);
                        return new { opened = true, path = absPath, launcher = "vscode", line };
                    }
                    catch {
                        // VS Code CLI not found, fall back to shell association
                    }
                }

                Process.Start(new ProcessStartInfo { FileName = absPath, UseShellExecute = true });
                return new { opened = true, path = absPath, launcher = "system" };
            }

            case "ws.addReadOnlyRoot": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string? dir = GetString(p, "root");
                if (string.IsNullOrWhiteSpace(dir)) {
                    dir = PickFolderDialog("选择授权只读外部目录（例如宿主工程或 .vibe/Corpus）");
                }
                if (string.IsNullOrWhiteSpace(dir)) return new { cancelled = true };
                string full = Path.GetFullPath(dir);
                if (!Directory.Exists(full)) throw new DirectoryNotFoundException($"目录不存在: {full}");
                if (!ws.Manifest.AllowedReadOnlyRoots.Contains(full, StringComparer.OrdinalIgnoreCase)) {
                    ws.Manifest.AllowedReadOnlyRoots.Add(full);
                }
                PersistActiveWorkspace(ws);
                return new { cancelled = false, allowedReadOnlyRoots = ws.Manifest.AllowedReadOnlyRoots };
            }

            case "ws.removeReadOnlyRoot": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string dir = GetString(p, "root") ?? string.Empty;
                ws.Manifest.AllowedReadOnlyRoots.RemoveAll(r => string.Equals(r, dir, StringComparison.OrdinalIgnoreCase));
                PersistActiveWorkspace(ws);
                return new { allowedReadOnlyRoots = ws.Manifest.AllowedReadOnlyRoots };
            }

            case "canvas.exportDocMarkdown": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string markdown = ExplainableContextHelper.BuildMermaidDocumentMarkdown(ws.Manifest, ws.Graph);
                return new { markdown, title = ws.Manifest.Title };
            }

            case "canvas.autoLayout": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                string direction = GetString(p, "direction") ?? "LR";
                bool respectGroups = !p.TryGetProperty("respectGroups", out JsonElement rgEl) || rgEl.ValueKind != JsonValueKind.False;
                CanvasLayoutAndPatchHelper.AutoLayoutCanvas(ws.Graph, direction, respectGroups);
                PersistActiveWorkspace(ws);
                return new { ok = true, direction, respectGroups, graph = ws.Graph };
            }

            case "file.readJson": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string relPath = GetString(p, "relativePath") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(relPath)) return null;
                string rootFull = Path.GetFullPath(ws.RootDir);
                string absPath = Path.IsPathRooted(relPath)
                    ? Path.GetFullPath(relPath)
                    : Path.GetFullPath(Path.Combine(rootFull, relPath.Replace('/', Path.DirectorySeparatorChar)));
                if (!FileHashWatchHelper.IsPathInsideRoot(rootFull, absPath)) {
                    throw new UnauthorizedAccessException($"拒绝读取工作区外的 JSON 文件: {relPath}");
                }
                if (!File.Exists(absPath)) return null;
                string raw = VibeJsonDefaults.ReadTextUtf8(absPath);
                return JsonDocument.Parse(raw).RootElement.Clone();
            }

            case "moduleIr.read": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException("未找到模块节点");
                if (string.IsNullOrWhiteSpace(node.ConfigIrFilePath)) {
                    ConfigIR.IR starter = ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots);
                    _archiveController.SaveModuleNodeIrFile(ws.RootDir, node, starter);
                    PersistActiveWorkspace(ws);
                }

                string absPath = Path.GetFullPath(Path.Combine(ws.RootDir, node.ConfigIrFilePath!));
                return new {
                    relativePath = node.ConfigIrFilePath,
                    absolutePath = absPath,
                    irText = File.Exists(absPath) ? VibeJsonDefaults.ReadTextUtf8(absPath) : string.Empty,
                    slots = node.Slots
                };
            }

            case "moduleIr.save": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                string irText = GetString(p, "irText") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException("未找到模块节点");

                if (!ConfigIRModuleBridge.TryParseIrText(irText, out ConfigIR.IR? parsed, out string err) || parsed == null) {
                    throw new InvalidOperationException(err);
                }

                string abs = _archiveController.SaveModuleNodeIrFile(ws.RootDir, node, parsed);
                _watcherAgent.MarkSelfWrite(abs);
                PersistActiveWorkspace(ws);
                return new { node, irText = parsed.ToString() };
            }

            case "moduleIr.saveSlots": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException("未找到模块节点");
                List<NodeSlotIR> slots = p.TryGetProperty("slots", out JsonElement sEl)
                    ? (VibeJsonDefaults.Deserialize<List<NodeSlotIR>>(sEl.GetRawText()) ?? new List<NodeSlotIR>())
                    : new List<NodeSlotIR>();
                string? title = GetString(p, "title");
                if (!string.IsNullOrWhiteSpace(title)) node.Title = title.Trim();
                if (p.TryGetProperty("summary", out JsonElement sumEl) && sumEl.ValueKind == JsonValueKind.String) {
                    node.Summary = sumEl.GetString() ?? string.Empty;
                }

                ConfigIR.IR built = ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, slots);
                string abs = _archiveController.SaveModuleNodeIrFile(ws.RootDir, node, built);
                _watcherAgent.MarkSelfWrite(abs);
                PersistActiveWorkspace(ws);
                return new { node, irText = built.ToString() };
            }

            case "moduleIr.updateSlotValue": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                string slotId = GetString(p, "slotId") ?? string.Empty;
                string value = GetString(p, "value") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException("未找到模块节点");
                NodeSlotIR? target = node.Slots.FirstOrDefault(s => s.SlotId == slotId);
                if (target != null) {
                    target.ValuePreview = value;
                }

                ConfigIR.IR built = ConfigIRModuleBridge.BuildIrFromModuleSlots(node.Title, node.Slots);
                string abs = _archiveController.SaveModuleNodeIrFile(ws.RootDir, node, built);
                _watcherAgent.MarkSelfWrite(abs);
                PersistActiveWorkspace(ws);
                return new { node, irText = built.ToString() };
            }

            case "canvas.addAsModuleNode": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string targetCanvasId = GetString(p, "canvasId") ?? string.Empty;
                double x = GetDouble(p, "x", 220);
                double y = GetDouble(p, "y", 160);
                CanvasPageEntry target = WorkspaceArchiveController.FindCanvasById(ws.Manifest.Canvases, targetCanvasId)
                    ?? throw new InvalidOperationException("未找到目标画布");

                // 读取目标画布的节点摘要，生成模块节点成员条目
                string targetPath = Path.GetFullPath(Path.Combine(ws.RootDir, target.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                CanvasGraphIR? subGraph = File.Exists(targetPath)
                    ? VibeJsonDefaults.Deserialize<CanvasGraphIR>(VibeJsonDefaults.ReadTextUtf8(targetPath))
                    : null;

                List<NodeSlotIR> slots = new() {
                    new NodeSlotIR {
                        SlotId = "canvas_ref",
                        Name = "画布引用",
                        DataType = "String",
                        ValuePreview = target.CanvasId,
                        AllowInput = false,
                        AllowOutput = true
                    }
                };
                if (subGraph != null && subGraph.Nodes.Count > 0) {
                    foreach (CanvasNodeIR subNode in subGraph.Nodes.Take(8)) {
                        slots.Add(new NodeSlotIR {
                            SlotId = "sub_" + subNode.NodeId,
                            Name = subNode.Title,
                            DataType = subNode.PrimitiveKind == NodePrimitiveKind.ModuleContainer ? "Object" : "String",
                            ValuePreview = subNode.PrimitiveKind.ToString().Replace("Container", string.Empty),
                            AllowInput = subNode.PortDirection != PortDirection.OutputOnly,
                            AllowOutput = true,
                            PreferredEdgeSemantic = subNode.PrimitiveKind == NodePrimitiveKind.ModuleContainer
                                ? EdgeSemanticKind.TypeAssociation
                                : EdgeSemanticKind.Normal
                        });
                    }
                }
                else {
                    slots.Add(new NodeSlotIR {
                        SlotId = "in_default",
                        Name = "输入",
                        DataType = "String",
                        ValuePreview = string.Empty,
                        AllowInput = true,
                        AllowOutput = false
                    });
                    slots.Add(new NodeSlotIR {
                        SlotId = "out_default",
                        Name = "输出",
                        DataType = "String",
                        ValuePreview = string.Empty,
                        AllowInput = false,
                        AllowOutput = true
                    });
                }

                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                CanvasNodeIR modNode = new() {
                    NodeId = "node_" + Guid.NewGuid().ToString("N")[..10],
                    ModId = "core",
                    PrototypeId = "core.module",
                    PrimitiveKind = NodePrimitiveKind.ModuleContainer,
                    FlowMode = FlowParadigmKind.None,
                    PortDirection = PortDirection.InputOutput,
                    Title = target.Title,
                    Summary = $"引用画布 {target.Title}",
                    X = x,
                    Y = y,
                    Width = 280,
                    Height = 200,
                    AccentColor = "#06B6D4",
                    Slots = slots,
                    CreatedAtMs = now,
                    UpdatedAtMs = now
                };
                ConfigIR.IR ir = ConfigIRModuleBridge.BuildIrFromModuleSlots(modNode.Title, slots);
                string irAbs = _archiveController.SaveModuleNodeIrFile(ws.RootDir, modNode, ir);
                _watcherAgent.MarkSelfWrite(irAbs);
                ws.Graph.Nodes.Add(modNode);
                PersistActiveWorkspace(ws);
                return modNode;
            }

            case "exec.runNode": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                using CancellationTokenSource cts = new();
                if (_runningNodeCts.TryRemove(nodeId, out CancellationTokenSource? oldCts)) {
                    try { oldCts.Cancel(); } catch { }
                }

                _runningNodeCts[nodeId] = cts;
                CanvasGraphIR runGraph = ws.Graph;
                try {
                    ExecutionRunResult res = await _dagRunner.ExecuteSingleNodeAsync(
                        runGraph,
                        nodeId,
                        ws.RootDir,
                        (nid, line) => BroadcastEvent("execLog", new { nodeId = nid, line }),
                        cts.Token,
                        prog => BroadcastEvent("execProgress", prog),
                        CollectAllowedReadOnlyRoots(ws),
                        ws.Manifest);

                    bool graphPatchApplied = res.Succeeded && !string.IsNullOrWhiteSpace(res.GraphPatchPath);
                    // 若执行期间前端触发了 ws.save 替换了 ws.Graph 引用，必须将执行结果合并回当前最新的 ws.Graph，杜绝结果丢失与回退到 running 态
                    MergeExecutionResultsIntoLiveGraph(runGraph, ws.Graph, new[] { nodeId }, graphPatchApplied);
                    PersistActiveWorkspace(ws);
                    return new {
                        succeeded = res.Succeeded,
                        canceled = cts.IsCancellationRequested,
                        exitCode = res.ExitCode,
                        stdout = res.Stdout,
                        stderr = res.Stderr,
                        tail = res.Tail,
                        graphPatchApplied,
                        graph = ws.Graph
                    };
                }
                finally {
                    _runningNodeCts.TryRemove(new KeyValuePair<string, CancellationTokenSource>(nodeId, cts));
                }
            }

            case "exec.cancelNode": {
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                bool canceled = false;
                if (!string.IsNullOrWhiteSpace(nodeId) && _runningNodeCts.TryGetValue(nodeId, out CancellationTokenSource? cts)) {
                    try { cts.Cancel(); canceled = true; } catch { }
                }
                else if (_runningDagCts != null) {
                    try { _runningDagCts.Cancel(); canceled = true; } catch { }
                }

                // 兜底解除僵尸运行态：即使后台已无对应进程，也立刻复位节点状态并持久化
                bool forcedReset = false;
                BTExecutionState? nextState = null;
                if (_activeWorkspace != null && !string.IsNullOrWhiteSpace(nodeId)) {
                    CanvasNodeIR? target = _activeWorkspace.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId);
                    if (target != null && target.ExecutionState == BTExecutionState.Running) {
                        target.ExecutionState = target.TailAttachment is { ExitCode: 0 }
                            ? BTExecutionState.Success
                            : BTExecutionState.Aborted;
                        target.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        nextState = target.ExecutionState;
                        forcedReset = !canceled;
                        if (forcedReset) PersistActiveWorkspace(_activeWorkspace);
                    }
                }

                return new { canceled, forcedReset, nodeId, executionState = nextState };
            }

            case "exec.runDag": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                using CancellationTokenSource dagCts = new();
                _runningDagCts = dagCts;
                CanvasGraphIR runGraph = ws.Graph;
                try {
                    var runs = await _dagRunner.ExecuteDagAsync(
                        runGraph,
                        ws.RootDir,
                        (nid, line) => BroadcastEvent("execLog", new { nodeId = nid, line }),
                        dagCts.Token,
                        prog => BroadcastEvent("execProgress", prog),
                        CollectAllowedReadOnlyRoots(ws),
                        ws.Manifest);

                    bool graphPatchApplied = runs.Any(r => r.Result.Succeeded && !string.IsNullOrWhiteSpace(r.Result.GraphPatchPath));
                    MergeExecutionResultsIntoLiveGraph(runGraph, ws.Graph, runs.Select(r => r.NodeId), graphPatchApplied);
                    PersistActiveWorkspace(ws);
                    return new {
                        executedCount = runs.Count,
                        allSucceeded = runs.All(r => r.Result.Succeeded),
                        graphPatchApplied,
                        graph = ws.Graph
                    };
                }
                finally {
                    if (ReferenceEquals(_runningDagCts, dagCts)) {
                        _runningDagCts = null;
                    }
                }
            }

            case "bt.runFromNode": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                if (p.TryGetProperty("graph", out JsonElement graphEl)) {
                    CanvasGraphIR? incoming = VibeJsonDefaults.Deserialize<CanvasGraphIR>(graphEl.GetRawText());
                    if (incoming != null) ws.Graph = incoming;
                }

                List<BehaviorTraceStep> trace = _btRunner.RunFromNode(ws.Graph, nodeId, subId => {
                    CanvasPageEntry? subEntry = WorkspaceArchiveController.FindCanvasById(ws.Manifest.Canvases, subId);
                    if (subEntry == null) return null;
                    string subPath = Path.GetFullPath(Path.Combine(ws.RootDir, subEntry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                    if (!FileHashWatchHelper.IsPathInsideRoot(ws.RootDir, subPath) || !File.Exists(subPath)) return null;
                    return VibeJsonDefaults.Deserialize<CanvasGraphIR>(VibeJsonDefaults.ReadTextUtf8(subPath));
                });
                PersistActiveWorkspace(ws);
                return new { trace, graph = ws.Graph };
            }

            case "mod.list": {
                _modRegistry.Reload();
                return new {
                    mods = _modRegistry.AllMods,
                    templates = _modRegistry.AllTemplates,
                    modLoadIssues = _modRegistry.LoadIssues,
                    enabledMods = _activeWorkspace?.Manifest.EnabledMods ?? new List<string> { "core" },
                    enabledPrototypes = _modRegistry.GetEnabledPrototypes(_activeWorkspace?.Manifest.EnabledMods ?? new List<string> { "core" }),
                    enabledProfiles = _modRegistry.GetEnabledProfiles(_activeWorkspace?.Manifest.EnabledMods ?? new List<string> { "core" })
                };
            }

            case "mod.installZip": {
                string? zipPath = GetString(p, "zipPath");
                if (string.IsNullOrWhiteSpace(zipPath)) {
                    zipPath = OpenFileDialog("选择 VibeDream 模组包 (.zip)", "VibeDream 模组包 (*.zip)|*.zip");
                    if (string.IsNullOrWhiteSpace(zipPath)) {
                        return new { cancelled = true };
                    }
                }

                (List<string> installedMods, List<string> installedTemplates) =
                    _modRegistry.InstallModZip(zipPath, _settingsAgent.UserModsDir);

                return new {
                    cancelled = false,
                    installedMods,
                    installedTemplates,
                    mods = _modRegistry.AllMods,
                    templates = _modRegistry.AllTemplates,
                    modLoadIssues = _modRegistry.LoadIssues,
                    enabledMods = _activeWorkspace?.Manifest.EnabledMods ?? new List<string> { "core" },
                    enabledPrototypes = _modRegistry.GetEnabledPrototypes(_activeWorkspace?.Manifest.EnabledMods ?? new List<string> { "core" }),
                    enabledProfiles = _modRegistry.GetEnabledProfiles(_activeWorkspace?.Manifest.EnabledMods ?? new List<string> { "core" })
                };
            }

            case "mod.batchToggleEnable": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                bool enable = p.TryGetProperty("enable", out JsonElement enEl) && enEl.GetBoolean();
                if (p.TryGetProperty("modIds", out JsonElement idsEl) && idsEl.ValueKind == JsonValueKind.Array) {
                    foreach (JsonElement item in idsEl.EnumerateArray()) {
                        string? modId = item.GetString();
                        if (string.IsNullOrWhiteSpace(modId) || string.Equals(modId, "core", StringComparison.OrdinalIgnoreCase)) {
                            continue;
                        }

                        if (enable) {
                            if (!ws.Manifest.EnabledMods.Contains(modId, StringComparer.OrdinalIgnoreCase)) {
                                ws.Manifest.EnabledMods.Add(modId);
                            }
                        }
                        else {
                            ws.Manifest.EnabledMods.RemoveAll(m => string.Equals(m, modId, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }

                PersistActiveWorkspace(ws);
                return new {
                    enabledMods = ws.Manifest.EnabledMods,
                    enabledPrototypes = _modRegistry.GetEnabledPrototypes(ws.Manifest.EnabledMods),
                    enabledProfiles = _modRegistry.GetEnabledProfiles(ws.Manifest.EnabledMods)
                };
            }

            case "mod.revealDir": {
                string? modId = GetString(p, "modId");
                string targetDir;
                if (!string.IsNullOrWhiteSpace(modId) && _modRegistry.TryGetMod(modId, out ModManifest? mod) && mod != null && !mod.IsCore && Directory.Exists(mod.RootDirectory)) {
                    targetDir = mod.RootDirectory;
                }
                else {
                    targetDir = WebViewEnvironmentHelper.ResolveModsRootDir();
                }

                if (Directory.Exists(targetDir)) {
                    ProcessStartInfo psi = new("explorer.exe") { UseShellExecute = false };
                    psi.ArgumentList.Add(targetDir);
                    Process.Start(psi);
                }

                return new { opened = Directory.Exists(targetDir), path = targetDir };
            }

            case "mod.getConfig": {
                string modId = GetString(p, "modId") ?? string.Empty;
                (string cfgPath, Dictionary<string, string> values) = LoadModMachineConfig(modId);
                return new { modId, configPath = cfgPath, values };
            }

            case "mod.saveConfig": {
                string modId = GetString(p, "modId") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(modId)) {
                    throw new InvalidOperationException("缺少 modId。");
                }

                Dictionary<string, string> incoming = new(StringComparer.Ordinal);
                if (p.TryGetProperty("values", out JsonElement valEl) && valEl.ValueKind == JsonValueKind.Object) {
                    foreach (JsonProperty prop in valEl.EnumerateObject()) {
                        incoming[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                            ? (prop.Value.GetString() ?? string.Empty)
                            : prop.Value.ToString();
                    }
                }

                string cfgPath = GetModConfigFilePath(modId);
                Directory.CreateDirectory(Path.GetDirectoryName(cfgPath)!);
                VibeJsonDefaults.WriteTextAtomic(cfgPath, VibeJsonDefaults.Serialize(incoming));
                return new { saved = true, modId, configPath = cfgPath, values = incoming };
            }

            case "mod.toggleEnable": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string modId = GetString(p, "modId") ?? string.Empty;
                bool enable = p.TryGetProperty("enable", out JsonElement enEl) && enEl.GetBoolean();
                if (string.Equals(modId, "core", StringComparison.OrdinalIgnoreCase)) {
                    throw new InvalidOperationException("Core 核心原语包不可禁用。");
                }

                if (enable) {
                    if (!ws.Manifest.EnabledMods.Contains(modId, StringComparer.OrdinalIgnoreCase)) {
                        ws.Manifest.EnabledMods.Add(modId);
                    }
                }
                else {
                    ws.Manifest.EnabledMods.RemoveAll(m => string.Equals(m, modId, StringComparison.OrdinalIgnoreCase));
                }

                PersistActiveWorkspace(ws);
                return new {
                    enabledMods = ws.Manifest.EnabledMods,
                    enabledPrototypes = _modRegistry.GetEnabledPrototypes(ws.Manifest.EnabledMods),
                    enabledProfiles = _modRegistry.GetEnabledProfiles(ws.Manifest.EnabledMods)
                };
            }

            case "file.reveal": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string rel = GetString(p, "relativePath") ?? string.Empty;
                string abs = string.IsNullOrWhiteSpace(rel)
                    ? ws.RootDir
                    : Path.GetFullPath(Path.Combine(ws.RootDir, rel));
                if (!FileHashWatchHelper.IsPathInsideRoot(ws.RootDir, abs)) {
                    throw new UnauthorizedAccessException($"拒绝在资源管理器中定位工作区外路径: {rel}");
                }
                if (File.Exists(abs)) {
                    ProcessStartInfo psi = new("explorer.exe") { UseShellExecute = false };
                    psi.ArgumentList.Add("/select," + abs);
                    Process.Start(psi);
                }
                else if (Directory.Exists(abs)) {
                    ProcessStartInfo psi = new("explorer.exe") { UseShellExecute = false };
                    psi.ArgumentList.Add(abs);
                    Process.Start(psi);
                }

                return new { revealed = abs };
            }

            case "settings.update": {
                if (p.TryGetProperty("theme", out JsonElement tEl) && !string.IsNullOrWhiteSpace(tEl.GetString())) {
                    _settingsAgent.Current.Theme = tEl.GetString()!;
                    UpdateThemeChromeHandler?.Invoke(_settingsAgent.Current.Theme);
                }

                if (p.TryGetProperty("ribbonMode", out JsonElement rEl) && !string.IsNullOrWhiteSpace(rEl.GetString())) {
                    _settingsAgent.Current.RibbonMode = rEl.GetString()!;
                }

                if (p.TryGetProperty("closeToTray", out JsonElement cEl)) {
                    _settingsAgent.Current.CloseToTray = cEl.GetBoolean();
                }

                _settingsAgent.SaveSettings();
                return _settingsAgent.Current;
            }

            case "settings.switchDataRoot": {
                string? dir = PickFolderDialog("选择新的 VibeDream 数据根目录");
                if (string.IsNullOrWhiteSpace(dir)) return new { cancelled = true };
                _settingsAgent.SwitchDataRootDir(dir, copyExistingConfig: true);
                return new { cancelled = false, dataRootDir = _settingsAgent.DataRootDir, defaultWorkspacesDir = _settingsAgent.DefaultWorkspacesDir };
            }

            case "settings.resetDataRoot": {
                _settingsAgent.ResetDataRootDir(copyExistingConfig: true);
                return new { dataRootDir = _settingsAgent.DataRootDir, defaultWorkspacesDir = _settingsAgent.DefaultWorkspacesDir };
            }

            case "agent.explainGraph": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                return new { summary = ExplainableContextHelper.BuildGraphSummary(ws.Manifest, ws.Graph) };
            }

            case "ws.reloadActive": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                WorkspaceOpenResult reloaded = _archiveController.OpenWorkspace(ws.RootDir, ws.ActiveCanvasId);
                ActivateWorkspace(reloaded);
                return BuildWorkspacePayload(reloaded);
            }

            case "node.gateResolve": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException($"未找到节点: {nodeId}");
                node.HumanGate ??= new HumanGateSpecIR();

                string? mode = GetString(p, "gateMode");
                if (!string.IsNullOrWhiteSpace(mode)) node.HumanGate.GateMode = mode.Trim();
                string? status = GetString(p, "approvalStatus");
                if (!string.IsNullOrWhiteSpace(status)) node.HumanGate.ApprovalStatus = status.Trim();
                if (p.TryGetProperty("humanFeedback", out JsonElement fbEl) && fbEl.ValueKind == JsonValueKind.String) {
                    node.HumanGate.HumanFeedback = fbEl.GetString() ?? string.Empty;
                }
                string? bbKey = GetString(p, "writeBlackboardKey");
                if (!string.IsNullOrWhiteSpace(bbKey)) node.HumanGate.WriteBlackboardKey = bbKey.Trim();

                node.ExecutionState = PipelineDagRunner.EvaluateHumanGate(ws.Graph, node);
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                PersistActiveWorkspace(ws);
                return new { node, blackboard = ws.Graph.Blackboard };
            }

            case "node.checklistExportMarkdown": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException($"未找到节点: {nodeId}");
                return new { markdown = ExplainableContextHelper.BuildChecklistMarkdown(node) };
            }

            case "node.syncPrototype": {
                WorkspaceOpenResult ws = RequireActiveWorkspace();
                string nodeId = GetString(p, "nodeId") ?? string.Empty;
                CanvasNodeIR node = ws.Graph.Nodes.FirstOrDefault(n => n.NodeId == nodeId)
                    ?? throw new InvalidOperationException($"未找到节点: {nodeId}");
                if (!_modRegistry.TryGetPrototype(node.PrototypeId, ws.Manifest.EnabledMods, out NodePrototypeManifest? proto) || proto == null) {
                    throw new InvalidOperationException($"未找到原型 '{node.PrototypeId}'，请确认对应模组已启用。");
                }

                node.Execution ??= new ExecutionSpecIR();
                node.Execution.ScriptKind = proto.ScriptKind;
                node.Execution.ScriptFilePath = proto.ScriptRelativePath;
                if (!string.IsNullOrWhiteSpace(proto.InlineScript)) {
                    node.Execution.ScriptContent = proto.InlineScript;
                }
                if (node.Execution.TimeoutMs <= 30000 && proto.TimeoutMs > 30000) {
                    node.Execution.TimeoutMs = proto.TimeoutMs;
                }
                if (_modRegistry.TryGetMod(node.ModId, out ModManifest? mod) && mod != null) {
                    string pid = string.IsNullOrWhiteSpace(node.Execution.ModelPresetId) || node.Execution.ModelPresetId == "default"
                        ? (proto.DefaultProfileId ?? mod.DefaultProfileId ?? "default")
                        : node.Execution.ModelPresetId;
                    ModExecutionProfile? prof = mod.Profiles.FirstOrDefault(pr => string.Equals(pr.Id, pid, StringComparison.OrdinalIgnoreCase));
                    if (prof != null) {
                        node.Execution.ModelPresetId = prof.Id;
                        node.Execution.ConfigProfileName = prof.Name;
                    }
                }
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                PersistActiveWorkspace(ws);
                return node;
            }

            case "sys.gpuStats": {
                return await QueryGpuStatsAsync();
            }

            case "sys.cleanupVram": {
                return await CleanupManagedVramAsync();
            }

            default:
                throw new InvalidOperationException($"未知的 RPC 方法: {method}");
        }
    }

    private void EnsureInitialWorkspaceLoaded() {
        if (_activeWorkspace != null) return;
        string? lastPath = _settingsAgent.Current.LastOpenedWorkspaceDir;
        if (!string.IsNullOrWhiteSpace(lastPath)
            && (File.Exists(lastPath)
                || (Directory.Exists(lastPath) && (WorkspaceArchiveController.FindProjectFileInDirectory(lastPath) != null || File.Exists(Path.Combine(lastPath, WorkspaceArchiveController.ManifestFileName)))))) {
            OpenAndActivateWorkspace(lastPath);
            return;
        }

        string defaultDir = Path.Combine(_settingsAgent.DefaultWorkspacesDir, "Starter_TextAlchemy");
        if (WorkspaceArchiveController.FindProjectFileInDirectory(defaultDir) != null
            || File.Exists(Path.Combine(defaultDir, WorkspaceArchiveController.ManifestFileName))) {
            OpenAndActivateWorkspace(defaultDir);
        }
        else {
            WorkspaceOpenResult created = _archiveController.CreateWorkspace(
                defaultDir,
                "新建工作台",
                _modRegistry,
                "blank");
            ActivateWorkspace(created);
        }
    }

    private WorkspaceOpenResult OpenAndActivateWorkspace(string dir) {
        WorkspaceOpenResult ws = _archiveController.OpenWorkspace(dir);
        ActivateWorkspace(ws);
        return ws;
    }

    private void ActivateWorkspace(WorkspaceOpenResult ws) {
        _activeWorkspace = ws;
        if (RecoverStaleRunningNodes(ws)) {
            PersistActiveWorkspace(ws);
        }
        _settingsAgent.RecordRecentProject(ws);
        // 安全监听外部 CLI 变更：绝不自动覆盖前端内存图谱，仅通过非侵入式提示条通知用户一键重载或实时推送 CLI 进度
        _watcherAgent.WatchDirectory(ws.RootDir);
        UpdateMainWindowTitleHandler?.Invoke(ws.Manifest.Title);
    }

    /// <summary> 将异步执行完成的节点运行态与小尾巴产物合并回当前最新的 ws.Graph（防止执行期间 ws.save 替换引用导致结果丢失） </summary>
    private static void MergeExecutionResultsIntoLiveGraph(
        CanvasGraphIR sourceGraph,
        CanvasGraphIR liveGraph,
        IEnumerable<string> executedNodeIds,
        bool mergePatchNodesAndEdges = false) {
        if (ReferenceEquals(sourceGraph, liveGraph)) return;
        if (sourceGraph.Blackboard != null) {
            liveGraph.Blackboard ??= new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in sourceGraph.Blackboard) {
                liveGraph.Blackboard[kv.Key] = kv.Value;
            }
        }
        HashSet<string> idSet = new(executedNodeIds, StringComparer.Ordinal);
        foreach (CanvasNodeIR src in sourceGraph.Nodes) {
            if (idSet.Contains(src.NodeId)) {
                CanvasNodeIR? dst = liveGraph.Nodes.FirstOrDefault(n => n.NodeId == src.NodeId);
                if (dst != null) {
                    dst.ExecutionState = src.ExecutionState;
                    dst.TailAttachment = src.TailAttachment;
                    dst.TailHistory = src.TailHistory;
                    dst.ActiveTailIndex = src.ActiveTailIndex;
                    dst.UpdatedAtMs = src.UpdatedAtMs;
                    if (src.Execution != null) {
                        dst.Execution ??= new ExecutionSpecIR();
                        dst.Execution.LastStdout = src.Execution.LastStdout;
                        dst.Execution.LastStderr = src.Execution.LastStderr;
                        dst.Execution.LastExitCode = src.Execution.LastExitCode;
                    }
                }
                continue;
            }

            if (mergePatchNodesAndEdges) {
                CanvasNodeIR? dst = liveGraph.Nodes.FirstOrDefault(n => n.NodeId == src.NodeId);
                if (dst == null) {
                    liveGraph.Nodes.Add(src);
                }
                else if (src.PrimitiveKind == NodePrimitiveKind.ModuleContainer && src.UpdatedAtMs > dst.UpdatedAtMs) {
                    dst.Title = src.Title;
                    dst.Summary = src.Summary;
                    dst.Slots = src.Slots;
                    dst.ConfigIrFilePath = src.ConfigIrFilePath;
                    dst.UpdatedAtMs = src.UpdatedAtMs;
                }
            }
        }

        if (mergePatchNodesAndEdges) {
            HashSet<string> liveEdgeIds = liveGraph.Edges.Select(e => e.EdgeId).ToHashSet(StringComparer.Ordinal);
            foreach (CanvasEdgeIR e in sourceGraph.Edges) {
                if (liveEdgeIds.Add(e.EdgeId)) {
                    liveGraph.Edges.Add(e);
                }
            }
        }
    }

    /// <summary> 恢复因上次异常退出/强杀残留在磁盘上的僵尸 running 节点状态，杜绝重启后永久假死 UI </summary>
    private bool RecoverStaleRunningNodes(WorkspaceOpenResult ws) {
        bool changed = false;
        foreach (CanvasNodeIR node in ws.Graph.Nodes) {
            if (node.ExecutionState == BTExecutionState.Running
                && !_runningNodeCts.ContainsKey(node.NodeId)
                && _runningDagCts == null) {
                node.ExecutionState = node.TailAttachment is { ExitCode: 0 }
                    ? BTExecutionState.Success
                    : BTExecutionState.Aborted;
                node.UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                changed = true;
            }
        }
        return changed;
    }

    private void PersistActiveWorkspace(WorkspaceOpenResult ws) {
        _watcherAgent.MarkSelfWrite(ws.ProjectFilePath);
        _watcherAgent.MarkSelfWrite(ws.ManifestPath);
        _watcherAgent.MarkSelfWrite(ws.GraphPath);
        _watcherAgent.MarkSelfWrite(Path.Combine(ws.RootDir, WorkspaceArchiveController.LegacyGraphFileName));
        _archiveController.SaveWorkspace(ws.RootDir, ws.Manifest, ws.Graph, ws.ActiveCanvasId, ws.ProjectFilePath);
        _settingsAgent.RecordRecentProject(ws);
    }

    private string GetModConfigFilePath(string modId) {
        string safe = FileHashWatchHelper.SanitizeFileName(modId, "mod");
        return Path.Combine(_settingsAgent.DataRootDir, "mod-configs", $"{safe}.json");
    }

    private (string ConfigPath, Dictionary<string, string> Values) LoadModMachineConfig(string modId) {
        string cfgPath = GetModConfigFilePath(modId);
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        if (_modRegistry.TryGetMod(modId, out ModManifest? mod) && mod != null) {
            foreach (ModSettingField field in mod.SettingsSchema) {
                values[field.Key] = field.DefaultValue ?? string.Empty;
            }
        }

        if (File.Exists(cfgPath)) {
            try {
                Dictionary<string, string>? saved = VibeJsonDefaults.Deserialize<Dictionary<string, string>>(
                    VibeJsonDefaults.ReadTextUtf8(cfgPath));
                if (saved != null) {
                    foreach (KeyValuePair<string, string> kv in saved) {
                        values[kv.Key] = kv.Value;
                    }
                }
            }
            catch {
                // ignore malformed user config and fall back to defaults
            }
        }

        return (cfgPath, values);
    }

    private ModRuntimeContext? ResolveModRuntimeContext(string modId) {
        string? modDir = _modRegistry.ResolveModRootDirectory(modId);
        if (string.IsNullOrWhiteSpace(modDir)) return null;

        (string cfgPath, Dictionary<string, string> values) = LoadModMachineConfig(modId);
        Dictionary<string, string> envOverrides = new(StringComparer.Ordinal);
        if (_modRegistry.TryGetMod(modId, out ModManifest? mod) && mod != null) {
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
            ModConfigPath = File.Exists(cfgPath) ? cfgPath : null,
            ModConfig = values,
            ModEnvOverrides = envOverrides
        };
    }

    private static List<string> CollectAllowedReadOnlyRoots(WorkspaceOpenResult ws) {
        List<string> roots = new();
        if (ws.Manifest.AllowedReadOnlyRoots != null) {
            roots.AddRange(ws.Manifest.AllowedReadOnlyRoots.Where(r => !string.IsNullOrWhiteSpace(r)));
        }
        foreach (CanvasNodeIR n in ws.Graph.Nodes) {
            if (n.PrimitiveKind == NodePrimitiveKind.FileContainer
                && n.FileSubKind == FileMediaSubKind.Folder
                && !string.IsNullOrWhiteSpace(n.FilePath)
                && Directory.Exists(n.FilePath)) {
                roots.Add(Path.GetFullPath(n.FilePath));
            }
        }
        return roots;
    }

    private WorkspaceOpenResult RequireActiveWorkspace() =>
        _activeWorkspace ?? throw new InvalidOperationException("当前未打开任何 VibeDream 工作区。");

    private object BuildWorkspacePayload(WorkspaceOpenResult ws) {
        return new {
            rootDir = ws.RootDir,
            projectFilePath = ws.ProjectFilePath,
            activeCanvasId = ws.ActiveCanvasId,
            manifest = ws.Manifest,
            graph = ws.Graph,
            enabledPrototypes = _modRegistry.GetEnabledPrototypes(ws.Manifest.EnabledMods),
            enabledProfiles = _modRegistry.GetEnabledProfiles(ws.Manifest.EnabledMods),
            recentProjects = _settingsAgent.Current.RecentProjects
        };
    }

    private void OnExternalFileChanged(string fullPath) {
        WorkspaceOpenResult? ws = _activeWorkspace;
        if (ws == null || string.IsNullOrWhiteSpace(fullPath)) return;

        string normalized = Path.GetFullPath(fullPath);

        // 1. CLI 运行期进度桥接（.runtime/cli_progress.json → 实时推送 execProgress 至桌面端进度条）
        if (normalized.EndsWith("cli_progress.json", StringComparison.OrdinalIgnoreCase)) {
            try {
                if (!File.Exists(normalized)) return;
                using JsonDocument doc = JsonDocument.Parse(VibeJsonDefaults.ReadTextUtf8(normalized));
                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("progress", out JsonElement progEl)) {
                    ExecutionProgressEvent? ev = VibeJsonDefaults.Deserialize<ExecutionProgressEvent>(progEl.GetRawText());
                    if (ev != null && !string.IsNullOrWhiteSpace(ev.NodeId)) {
                        BroadcastEvent("execProgress", ev);
                    }
                }
            }
            catch {
                // ignore transient partial writes
            }
            return;
        }

        // 2. 外部 CLI 修改了当前激活画布或工作区清单 → 仅推送非侵入式通知，由用户选择一键重载或保留当前
        bool isActiveGraph = string.Equals(normalized, Path.GetFullPath(ws.GraphPath), StringComparison.OrdinalIgnoreCase);
        bool isManifest = string.Equals(normalized, Path.GetFullPath(ws.ManifestPath), StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, Path.GetFullPath(ws.ProjectFilePath), StringComparison.OrdinalIgnoreCase);
        if (isActiveGraph || isManifest) {
            BroadcastEvent("externalCanvasChanged", new {
                canvasId = ws.ActiveCanvasId,
                path = normalized,
                updatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            });
        }
    }

    private static async Task<object> QueryGpuStatsAsync() {
        try {
            ProcessStartInfo psi = new() {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=memory.used,memory.total,temperature.gpu,power.draw,name --format=csv,noheader,nounits",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using Process? proc = Process.Start(psi);
            if (proc == null) return new { available = false };
            using CancellationTokenSource cts = new(1500);
            string output = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);
            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return new { available = false };
            string line = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            string[] parts = line.Split(',').Select(s => s.Trim()).ToArray();
            if (parts.Length < 4) return new { available = false };
            double.TryParse(parts[0], out double usedMb);
            double.TryParse(parts[1], out double totalMb);
            double.TryParse(parts[2], out double tempC);
            double.TryParse(parts[3], out double powerW);
            string name = parts.Length >= 5 ? parts[4] : "NVIDIA GPU";
            return new { available = true, usedMb, totalMb, tempC, powerW, name };
        }
        catch {
            return new { available = false };
        }
    }

    private static async Task<object> CleanupManagedVramAsync() {
        object before = await QueryGpuStatsAsync();
        List<int> killedPids = new();
        try {
            // 仅清理本机 ComfyUI/video-gen 推理工作进程（通过命令行特征精确匹配，绝不误杀无关程序）
            ProcessStartInfo psi = new() {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -Command \"Get-CimInstance Win32_Process | Where-Object { $_.Name -match '^python' -and ($_.CommandLine -match 'ComfyUI' -or $_.CommandLine -match 'video_gen_engine\\.py' -or $_.CommandLine -match '--port\\s+8189') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue; Write-Output $_.ProcessId }\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using Process? proc = Process.Start(psi);
            if (proc != null) {
                using CancellationTokenSource cts = new(5000);
                string outStr = await proc.StandardOutput.ReadToEndAsync(cts.Token);
                await proc.WaitForExitAsync(cts.Token);
                foreach (string ln in outStr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
                    if (int.TryParse(ln.Trim(), out int pid)) killedPids.Add(pid);
                }
            }
        }
        catch {
            // best-effort cleanup
        }

        if (killedPids.Count > 0) await Task.Delay(500);
        object after = await QueryGpuStatsAsync();
        return new { ok = true, killedPids, before, after };
    }

    private static string? GetString(JsonElement el, string prop) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static double GetDouble(JsonElement el, string prop, double fallback) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out JsonElement v) && v.TryGetDouble(out double num)
            ? num
            : fallback;

    private static string? ResolveInitialDirectory(string? initialPath) {
        if (string.IsNullOrWhiteSpace(initialPath)) return null;
        try {
            string cleaned = initialPath.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(cleaned)) return null;
            string full = Path.GetFullPath(cleaned);
            if (Directory.Exists(full)) return full;
            string? cur = Path.GetDirectoryName(full);
            while (!string.IsNullOrWhiteSpace(cur)) {
                if (Directory.Exists(cur)) return cur;
                cur = Path.GetDirectoryName(cur);
            }
        }
        catch {
            // ignore malformed user paths
        }

        return null;
    }

    private static string? OpenFileDialog(string title, string filter, string? initialPath = null) {
        string? picked = null;
        string? initDir = ResolveInitialDirectory(initialPath);
        string? initFile = null;
        if (!string.IsNullOrWhiteSpace(initialPath)) {
            try {
                string full = Path.GetFullPath(initialPath.Trim().Trim('"'));
                if (File.Exists(full)) initFile = Path.GetFileName(full);
            }
            catch {
                // ignore
            }
        }

        System.Windows.Application.Current.Dispatcher.Invoke(() => {
            Microsoft.Win32.OpenFileDialog dlg = new() { Title = title, Filter = filter };
            if (!string.IsNullOrWhiteSpace(initDir)) dlg.InitialDirectory = initDir;
            if (!string.IsNullOrWhiteSpace(initFile)) dlg.FileName = initFile;
            if (dlg.ShowDialog() == true) picked = dlg.FileName;
        });
        return picked;
    }

    private static string? SaveFileDialog(string title, string defaultName, string filter) {
        string? picked = null;
        System.Windows.Application.Current.Dispatcher.Invoke(() => {
            Microsoft.Win32.SaveFileDialog dlg = new() { Title = title, FileName = defaultName, Filter = filter };
            if (dlg.ShowDialog() == true) picked = dlg.FileName;
        });
        return picked;
    }

    private static string? PickFolderDialog(string description, string? initialPath = null) {
        string? picked = null;
        string? initDir = ResolveInitialDirectory(initialPath);
        System.Windows.Application.Current.Dispatcher.Invoke(() => {
            using WinForms.FolderBrowserDialog dlg = new() { Description = description };
            if (!string.IsNullOrWhiteSpace(initDir)) {
                dlg.InitialDirectory = initDir;
                dlg.SelectedPath = initDir;
            }
            if (dlg.ShowDialog() == WinForms.DialogResult.OK) picked = dlg.SelectedPath;
        });
        return picked;
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        foreach (CancellationTokenSource cts in _runningNodeCts.Values) {
            try { cts.Cancel(); } catch { }
        }
        _runningNodeCts.Clear();
        try { _runningDagCts?.Cancel(); } catch { }
        _runningDagCts = null;

        if (_activeWorkspace != null && RecoverStaleRunningNodes(_activeWorkspace)) {
            try { PersistActiveWorkspace(_activeWorkspace); } catch { }
        }
        _watcherAgent.Dispose();
    }
}
