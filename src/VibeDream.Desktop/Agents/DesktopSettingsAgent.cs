using System.IO;
using VibeDream.Core.Helpers;
using VibeDream.Core.Workspace;

namespace VibeDream.Desktop.Agents;

public sealed class BootstrapPointer {
    public string DataRootDir { get; set; } = string.Empty;
}

public sealed class DesktopSettingsModel {
    public bool CloseToTray { get; set; }
    public string Theme { get; set; } = "dark";
    public string RibbonMode { get; set; } = "classic";
    public string? LastOpenedWorkspaceDir { get; set; }
    public List<RecentProjectEntry> RecentProjects { get; set; } = new();
}

/// <summary>
/// APP 本体与增量数据物理分离管理 Agent（对齐 MDSet Studio）：
/// %LocalAppData%\VibeDream\bootstrap.json 仅保存一条可迁移指针 DataRootDir，
/// 默认数据根目录位于「我的文档\VibeDream」。
/// </summary>
public sealed class DesktopSettingsAgent {
    private static readonly string BootstrapDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VibeDream");

    private static readonly string LegacyDefaultDataDir = Path.Combine(BootstrapDir, "Data");
    private static readonly string BootstrapFilePath = Path.Combine(BootstrapDir, "bootstrap.json");

    public string DefaultDataRootDir { get; }
    public string DataRootDir { get; private set; }
    public string ConfigDir => Path.Combine(DataRootDir, "config");
    public string WebView2CacheDir => Path.Combine(DataRootDir, "cache", "WebView2Data");
    public string DefaultWorkspacesDir => Path.Combine(DataRootDir, "workspaces");
    public string UserModsDir => Path.Combine(DataRootDir, "mods");
    public string SettingsFilePath => Path.Combine(ConfigDir, "settings.json");

    public DesktopSettingsModel Current { get; private set; } = new();

    public DesktopSettingsAgent() {
        DefaultDataRootDir = GetDefaultDataRootDir();
        DataRootDir = ResolveDataRootDir();
        EnsureDataDirs();
        LoadSettings();
    }

    /// <summary> 默认保存目录：我的文档\VibeDream（对齐 MDSet Studio） </summary>
    public static string GetDefaultDataRootDir() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "VibeDream");

    private string ResolveDataRootDir() {
        Directory.CreateDirectory(BootstrapDir);
        if (File.Exists(BootstrapFilePath)) {
            try {
                BootstrapPointer? ptr = VibeJsonDefaults.Deserialize<BootstrapPointer>(
                    VibeJsonDefaults.ReadTextUtf8(BootstrapFilePath));
                if (!string.IsNullOrWhiteSpace(ptr?.DataRootDir)) {
                    string resolved = Path.GetFullPath(ptr.DataRootDir);
                    // 从旧版 %LocalAppData%\VibeDream\Data 平滑迁移至「我的文档\VibeDream」
                    if (!string.Equals(resolved, Path.GetFullPath(LegacyDefaultDataDir), StringComparison.OrdinalIgnoreCase)) {
                        return resolved;
                    }
                }
            }
            catch {
                // 回退默认目录
            }
        }

        string fallback = DefaultDataRootDir;
        SaveBootstrapPointer(fallback);
        return fallback;
    }

    private static void SaveBootstrapPointer(string newDataRoot) {
        Directory.CreateDirectory(BootstrapDir);
        VibeJsonDefaults.WriteTextAtomic(
            BootstrapFilePath,
            VibeJsonDefaults.Serialize(new BootstrapPointer { DataRootDir = Path.GetFullPath(newDataRoot) }));
    }

    private void EnsureDataDirs() {
        Directory.CreateDirectory(DataRootDir);
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(WebView2CacheDir);
        Directory.CreateDirectory(DefaultWorkspacesDir);
        Directory.CreateDirectory(UserModsDir);
    }

    private void LoadSettings() {
        if (!File.Exists(SettingsFilePath)) {
            SaveSettings();
            return;
        }

        try {
            Current = VibeJsonDefaults.Deserialize<DesktopSettingsModel>(
                VibeJsonDefaults.ReadTextUtf8(SettingsFilePath)) ?? new DesktopSettingsModel();
        }
        catch {
            Current = new DesktopSettingsModel();
        }
    }

    public void SaveSettings() {
        EnsureDataDirs();
        VibeJsonDefaults.WriteTextAtomic(SettingsFilePath, VibeJsonDefaults.Serialize(Current));
    }

    public void RecordRecentProject(WorkspaceOpenResult ws) {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        RecentProjectEntry? existing = Current.RecentProjects.FirstOrDefault(r =>
            string.Equals(Path.GetFullPath(r.RootDir), Path.GetFullPath(ws.RootDir), StringComparison.OrdinalIgnoreCase));

        bool pinned = existing?.Pinned ?? false;
        Current.RecentProjects.RemoveAll(r =>
            string.Equals(Path.GetFullPath(r.RootDir), Path.GetFullPath(ws.RootDir), StringComparison.OrdinalIgnoreCase));

        Current.RecentProjects.Insert(0, new RecentProjectEntry {
            ProjectId = ws.Manifest.ProjectId,
            Title = ws.Manifest.Title,
            RootDir = ws.RootDir,
            ProjectFilePath = ws.ProjectFilePath,
            TemplateId = ws.Manifest.TemplateId,
            Pinned = pinned,
            NodeCount = ws.Graph.Nodes.Count,
            CanvasCount = WorkspaceArchiveController.FlattenCanvases(ws.Manifest.Canvases).Count,
            EnabledModCount = ws.Manifest.EnabledMods.Count,
            LastOpenedAtMs = now
        });

        if (Current.RecentProjects.Count > 30) {
            Current.RecentProjects = Current.RecentProjects.Take(30).ToList();
        }

        Current.LastOpenedWorkspaceDir = ws.ProjectFilePath;
        SaveSettings();
    }

    public void TogglePinRecent(string rootDir) {
        RecentProjectEntry? entry = Current.RecentProjects.FirstOrDefault(r =>
            string.Equals(r.RootDir, rootDir, StringComparison.OrdinalIgnoreCase));
        if (entry != null) {
            entry.Pinned = !entry.Pinned;
            SaveSettings();
        }
    }

    public void RemoveRecentShallow(string rootDir) {
        Current.RecentProjects.RemoveAll(r =>
            string.Equals(r.RootDir, rootDir, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
    }

    public void SwitchDataRootDir(string newDir, bool copyExistingConfig) {
        string fullTarget = Path.GetFullPath(newDir);
        string appBinRoot = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        if (fullTarget.Equals(appBinRoot, StringComparison.OrdinalIgnoreCase)
            || fullTarget.StartsWith(appBinRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("请勿将数据根目录设在应用程序安装目录内部。");
        }

        Directory.CreateDirectory(fullTarget);
        if (copyExistingConfig && Directory.Exists(ConfigDir)) {
            string destConfig = Path.Combine(fullTarget, "config");
            Directory.CreateDirectory(destConfig);
            foreach (string f in Directory.GetFiles(ConfigDir)) {
                File.Copy(f, Path.Combine(destConfig, Path.GetFileName(f)), overwrite: true);
            }
        }

        SaveBootstrapPointer(fullTarget);
        DataRootDir = fullTarget;
        EnsureDataDirs();
        SaveSettings();
    }

    public void ResetDataRootDir(bool copyExistingConfig) {
        SwitchDataRootDir(DefaultDataRootDir, copyExistingConfig);
    }
}
