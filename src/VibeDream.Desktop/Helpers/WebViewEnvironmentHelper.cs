using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using VibeDream.Core.Workspace;

namespace VibeDream.Desktop.Helpers;

/// <summary>
/// 共享 CoreWebView2Environment 与免端口虚拟主机 / vibedream:// 锁定源本地媒体协议门面
/// </summary>
public static class WebViewEnvironmentHelper {
    public const string VirtualHostName = "app.vibedream.local";

    private static readonly SemaphoreSlim InitGate = new(1, 1);
    private static CoreWebView2Environment? _sharedEnv;

    public static async Task<CoreWebView2Environment> GetOrCreateSharedEnvironmentAsync(string userDataDir) {
        if (_sharedEnv != null) {
            return _sharedEnv;
        }

        await InitGate.WaitAsync();
        try {
            if (_sharedEnv != null) {
                return _sharedEnv;
            }

            Directory.CreateDirectory(userDataDir);
            string trustedOrigin = $"https://{VirtualHostName}";

            CoreWebView2CustomSchemeRegistration scheme = new("vibedream") {
                TreatAsSecure = true,
                HasAuthorityComponent = true,
                AllowedOrigins = { trustedOrigin }
            };

            string? devUrl = Environment.GetEnvironmentVariable("VIBEDREAM_DEV_URL");
            if (!string.IsNullOrWhiteSpace(devUrl) && Uri.TryCreate(devUrl, UriKind.Absolute, out Uri? devUri)) {
                scheme.AllowedOrigins.Add(devUri.GetLeftPart(UriPartial.Authority));
            }

            CoreWebView2EnvironmentOptions options = new(
                additionalBrowserArguments: null,
                language: "zh-CN",
                targetCompatibleBrowserVersion: null,
                allowSingleSignOnUsingOSPrimaryAccount: false,
                customSchemeRegistrations: new List<CoreWebView2CustomSchemeRegistration> { scheme });

            _sharedEnv = await CoreWebView2Environment.CreateAsync(null, userDataDir, options);
            return _sharedEnv;
        }
        finally {
            InitGate.Release();
        }
    }

    public static string ResolveWwwRootDir() {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates = {
            Path.Combine(baseDir, "wwwroot"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "wwwroot")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "VibeDream.Desktop", "wwwroot"))
        };

        for (int i = 0; i < candidates.Length; i++) {
            if (Directory.Exists(candidates[i]) && File.Exists(Path.Combine(candidates[i], "index.html"))) {
                return candidates[i];
            }
        }

        string fallback = Path.Combine(baseDir, "wwwroot");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    public static string ResolveModsRootDir() {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates = {
            Path.Combine(baseDir, "mods"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "mods")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "mods"))
        };

        for (int i = 0; i < candidates.Length; i++) {
            if (Directory.Exists(candidates[i])) {
                return candidates[i];
            }
        }

        return Path.Combine(baseDir, "mods");
    }

    public static string ResolveEntryUrl() {
        string? devUrl = Environment.GetEnvironmentVariable("VIBEDREAM_DEV_URL");
        if (!string.IsNullOrWhiteSpace(devUrl)) {
            return devUrl.TrimEnd('/') + "/";
        }

        return $"https://{VirtualHostName}/index.html";
    }

    public static void ConfigureWebViewHost(
        CoreWebView2 coreWebView,
        Func<string?> activeWorkspaceRootProvider,
        Func<string?> fallbackRootProvider) {
        coreWebView.Settings.AreDefaultContextMenusEnabled = false;
        coreWebView.Settings.IsStatusBarEnabled = false;
        coreWebView.Settings.AreBrowserAcceleratorKeysEnabled = true;

#if DEBUG
        coreWebView.Settings.AreDevToolsEnabled = true;
#else
        coreWebView.Settings.AreDevToolsEnabled = false;
#endif

        string wwwRoot = ResolveWwwRootDir();
        coreWebView.SetVirtualHostNameToFolderMapping(
            VirtualHostName,
            wwwRoot,
            CoreWebView2HostResourceAccessKind.Allow);

        string trustedOrigin = $"https://{VirtualHostName}";
        string? devUrl = Environment.GetEnvironmentVariable("VIBEDREAM_DEV_URL");
        string? devOrigin = !string.IsNullOrWhiteSpace(devUrl) && Uri.TryCreate(devUrl, UriKind.Absolute, out Uri? u)
            ? u.GetLeftPart(UriPartial.Authority)
            : null;

        coreWebView.AddWebResourceRequestedFilter("vibedream://*", CoreWebView2WebResourceContext.All);
        coreWebView.WebResourceRequested += (_, args) => {
            HandleLocalMediaScheme(coreWebView, args, activeWorkspaceRootProvider, fallbackRootProvider, trustedOrigin, devOrigin);
        };
    }

    private static void HandleLocalMediaScheme(
        CoreWebView2 webView,
        CoreWebView2WebResourceRequestedEventArgs args,
        Func<string?> activeRootProvider,
        Func<string?> fallbackRootProvider,
        string trustedOrigin,
        string? devOrigin) {
        try {
            Uri uri = new(args.Request.Uri);
            string relPath = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            string? resolved = TryResolveInRoot(activeRootProvider(), relPath)
                               ?? TryResolveInRoot(fallbackRootProvider(), relPath);

            if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved)) {
                args.Response = webView.Environment.CreateWebResourceResponse(null, 404, "Not Found", string.Empty);
                return;
            }

            string allowOrigin = !string.IsNullOrEmpty(devOrigin) ? devOrigin : trustedOrigin;
            int? maxWidth = ParseMaxWidthQuery(uri.Query);
            string servePath = resolved;
            string mime = GetMimeType(resolved);
            string cacheControl = "no-cache";

            if (maxWidth.HasValue && IsResizableRasterImage(resolved)) {
                string? thumbPath = TryGetOrCreateThumbnail(resolved, activeRootProvider(), maxWidth.Value);
                if (!string.IsNullOrEmpty(thumbPath) && File.Exists(thumbPath)) {
                    servePath = thumbPath;
                    mime = "image/jpeg";
                    cacheControl = "public, max-age=3600";
                }
            }

            FileInfo serveInfo = new(servePath);
            long totalLen = serveInfo.Length;
            string? rangeHeader = null;
            try { rangeHeader = args.Request.Headers.GetHeader("Range"); } catch { }

            if (!string.IsNullOrWhiteSpace(rangeHeader)
                && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)
                && totalLen > 0) {
                const long MaxRangeChunkBytes = 4L * 1024 * 1024; // 单次 Range 响应上限 4 MB，防止大视频 OOM
                string spec = rangeHeader["bytes=".Length..].Split(',')[0].Trim();
                string[] parts = spec.Split('-');
                long start = 0;
                long end = totalLen - 1;
                if (parts.Length == 2) {
                    if (!string.IsNullOrEmpty(parts[0]) && long.TryParse(parts[0], out long s)) start = Math.Clamp(s, 0, totalLen - 1);
                    if (!string.IsNullOrEmpty(parts[1]) && long.TryParse(parts[1], out long e)) end = Math.Clamp(e, start, totalLen - 1);
                }
                end = Math.Min(end, start + MaxRangeChunkBytes - 1);
                long chunkLen = end - start + 1;
                byte[] buf = new byte[chunkLen];
                using (FileStream fsRange = File.OpenRead(servePath)) {
                    fsRange.Seek(start, SeekOrigin.Begin);
                    int read = 0;
                    while (read < chunkLen) {
                        int n = fsRange.Read(buf, read, (int)(chunkLen - read));
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read < chunkLen) Array.Resize(ref buf, read);
                }
                MemoryStream ms = new(buf, writable: false);
                string rangeHeaders =
                    $"Content-Type: {mime}\r\n" +
                    $"Accept-Ranges: bytes\r\n" +
                    $"Content-Length: {buf.Length}\r\n" +
                    $"Content-Range: bytes {start}-{start + buf.Length - 1}/{totalLen}\r\n" +
                    $"Access-Control-Allow-Origin: {allowOrigin}\r\n" +
                    $"Cache-Control: {cacheControl}";
                args.Response = webView.Environment.CreateWebResourceResponse(ms, 206, "Partial Content", rangeHeaders);
                return;
            }

            FileStream fs = File.OpenRead(servePath);
            string headers =
                $"Content-Type: {mime}\r\n" +
                $"Accept-Ranges: bytes\r\n" +
                $"Content-Length: {totalLen}\r\n" +
                $"Access-Control-Allow-Origin: {allowOrigin}\r\n" +
                $"Cache-Control: {cacheControl}";
            args.Response = webView.Environment.CreateWebResourceResponse(fs, 200, "OK", headers);
        }
        catch {
            args.Response = webView.Environment.CreateWebResourceResponse(null, 500, "Error", string.Empty);
        }
    }

    private static string? TryResolveInRoot(string? root, string relPath) {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relPath)) {
            return null;
        }

        string candidate = Path.GetFullPath(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar)));
        return FileHashWatchHelper.IsPathInsideRoot(root, candidate) && File.Exists(candidate) ? candidate : null;
    }

    private static int? ParseMaxWidthQuery(string query) {
        if (string.IsNullOrWhiteSpace(query)) return null;
        foreach (string part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)) {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            if (string.Equals(part[..eq], "w", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(part[(eq + 1)..], out int w)
                && w >= 64) {
                return Math.Clamp(w, 64, 2048);
            }
        }
        return null;
    }

    private static bool IsResizableRasterImage(string filePath) {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".bmp";
    }

    private static string? TryGetOrCreateThumbnail(string sourcePath, string? workspaceRoot, int maxWidth) {
        try {
            FileInfo fi = new(sourcePath);
            if (!fi.Exists || fi.Length < 256 * 1024) return null;

            string thumbDir = !string.IsNullOrWhiteSpace(workspaceRoot)
                ? Path.Combine(workspaceRoot, ".runtime", "thumbs")
                : Path.Combine(Path.GetTempPath(), "VibeDreamThumbs");
            Directory.CreateDirectory(thumbDir);

            string keyRaw = $"{sourcePath}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}|w{maxWidth}";
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyRaw)))[..16].ToLowerInvariant();
            string thumbPath = Path.Combine(thumbDir, $"{hash}_w{maxWidth}.jpg");
            if (File.Exists(thumbPath)) return thumbPath;

            BitmapImage bmp = new();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = maxWidth;
            bmp.UriSource = new Uri(sourcePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            JpegBitmapEncoder encoder = new() { QualityLevel = 84 };
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            string tmp = thumbPath + ".tmp";
            using (FileStream outFs = File.Create(tmp)) {
                encoder.Save(outFs);
            }
            File.Move(tmp, thumbPath, overwrite: true);
            return thumbPath;
        }
        catch {
            return null;
        }
    }

    private static string GetMimeType(string filePath) {
        return Path.GetExtension(filePath).ToLowerInvariant() switch {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            ".ogg" => "audio/ogg",
            ".m4a" => "audio/mp4",
            ".json" => "application/json; charset=utf-8",
            ".ir" or ".toml" or ".txt" or ".md" or ".cs" or ".ps1" or ".bat" => "text/plain; charset=utf-8",
            _ => "application/octet-stream"
        };
    }
}
