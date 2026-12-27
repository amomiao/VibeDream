using System.Collections.Concurrent;
using System.IO;

namespace VibeDream.Desktop.Agents;

/// <summary>
/// 工作目录外部文件/.ir 变更防抖监听 Agent：
/// 仅监听外部资产与模块 .ir 文件变动，主动忽略内部画布/清单自保存文件，
/// 彻底杜绝快速连续拖拽节点时触发旧图回写导致的位移回退。
/// </summary>
public sealed class WorkspaceWatcherAgent : IDisposable {
    private readonly int _debounceMs;
    private readonly ConcurrentDictionary<string, long> _selfWriteMap = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounceTimer;
    private string? _lastChangedPath;

    public event Action<string>? ExternalFileChangedEvt;

    public WorkspaceWatcherAgent(int debounceMs = 400) {
        _debounceMs = debounceMs;
    }

    public void WatchDirectory(string? workspaceRoot) {
        StopWatching();
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot)) {
            return;
        }

        _watcher = new FileSystemWatcher(workspaceRoot) {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
        };
        _watcher.Changed += OnFsEvent;
        _watcher.Created += OnFsEvent;
        _watcher.Renamed += OnFsEvent;
        _watcher.EnableRaisingEvents = true;
    }

    public void MarkSelfWrite(string filePath) {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        _selfWriteMap[Path.GetFullPath(filePath)] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 3000;
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e) {
        string full = Path.GetFullPath(e.FullPath);
        string fileName = Path.GetFileName(full);

        // 1. 显式放行 CLI 实时进度文件与外部画布/清单变更（由 _selfWriteMap 防止自身保存自触发循环）
        bool isCliProgress = string.Equals(fileName, "cli_progress.json", StringComparison.OrdinalIgnoreCase);
        bool isTrackedWorkspaceFile = isCliProgress
            || full.Contains("\\canvases\\", StringComparison.OrdinalIgnoreCase)
            || full.EndsWith(".vibedream", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "manifest.json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "graph.json", StringComparison.OrdinalIgnoreCase);

        // 2. 忽略原子写入临时文件以及 .runtime/runs/ / .runtime/thumbs/ 等内部运行时缓存
        if (full.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
            || full.Contains(".tmp.", StringComparison.OrdinalIgnoreCase)) {
            return;
        }

        if (!isTrackedWorkspaceFile && full.Contains("\\.runtime\\", StringComparison.OrdinalIgnoreCase)) {
            return;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_selfWriteMap.TryGetValue(full, out long expireAt) && now < expireAt) {
            return;
        }

        // CLI 进度文件免防抖即时推送，避免丢失中间进度帧
        if (isCliProgress) {
            ExternalFileChangedEvt?.Invoke(full);
            return;
        }

        _lastChangedPath = full;
        _debounceTimer?.Dispose();
        _debounceTimer = new System.Threading.Timer(_ => {
            string? path = _lastChangedPath;
            if (!string.IsNullOrEmpty(path)) {
                ExternalFileChangedEvt?.Invoke(path);
            }
        }, null, _debounceMs, Timeout.Infinite);
    }

    public void StopWatching() {
        _debounceTimer?.Dispose();
        _debounceTimer = null;
        if (_watcher != null) {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void Dispose() => StopWatching();
}
