using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using VibeDream.Desktop.Helpers;

namespace VibeDream.Desktop;

/// <summary> 主画布窗口（保留 Windows 原生标题栏，并通过 DWM 同步深/浅/纸色/护眼绿边框与标题栏） </summary>
public partial class MainWindow : Window {
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaBorderColor = 34;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly DesktopAppContext _context;
    private bool _webViewInitialized;

    public MainWindow(DesktopAppContext context) {
        _context = context;
        InitializeComponent();
        SourceInitialized += (_, _) => UpdateThemeChrome(_context.SettingsAgent.Current.Theme);
        Closing += OnMainWindowClosing;
    }

    public async Task InitializeWebViewAsync() {
        if (_webViewInitialized) return;

        CoreWebView2Environment env = await WebViewEnvironmentHelper.GetOrCreateSharedEnvironmentAsync(
            _context.SettingsAgent.WebView2CacheDir);
        await MainWebView.EnsureCoreWebView2Async(env);
        WebViewEnvironmentHelper.ConfigureWebViewHost(
            MainWebView.CoreWebView2,
            () => _context.BridgeController.ActiveWorkspaceRoot,
            () => _context.SettingsAgent.DefaultWorkspacesDir);
        _context.BridgeController.AttachWebView(MainWebView.CoreWebView2);
        MainWebView.CoreWebView2.Navigate(WebViewEnvironmentHelper.ResolveEntryUrl());
        _webViewInitialized = true;
    }

    public void ShowAndActivate() {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        MainWebView.Focus();
    }

    public void UpdateNativeTitle(string title) {
        Title = string.IsNullOrWhiteSpace(title) ? "VibeDream Studio" : $"{title} — VibeDream Studio";
    }

    /// <summary> 同步 Windows 原生标题栏与窗口底色（彻底消除深色模式下系统白边/白线） </summary>
    public void UpdateThemeChrome(string? theme) {
        string t = (theme ?? "dark").Trim().ToLowerInvariant();
        bool isDark = t == "dark";

        System.Drawing.Color wvBg = t switch {
            "light" => System.Drawing.Color.FromArgb(0xF5, 0xF5, 0xF5),
            "sepia" => System.Drawing.Color.FromArgb(0xEF, 0xEC, 0xE6),
            "eyecare" => System.Drawing.Color.FromArgb(0xDC, 0xEA, 0xD9),
            _ => System.Drawing.Color.FromArgb(0x1A, 0x1A, 0x1A)
        };

        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(wvBg.R, wvBg.G, wvBg.B));
        try {
            MainWebView.DefaultBackgroundColor = wvBg;
        }
        catch {
            // 忽略初始化前设置异常
        }

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int useDark = isDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, Marshal.SizeOf<int>());
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref useDark, Marshal.SizeOf<int>());

        int borderColorRef = isDark ? 0x00333333 : 0x00D1D1D1; // COLORREF 0x00BBGGRR
        _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColorRef, Marshal.SizeOf<int>());
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e) {
        if (_context.IsShuttingDown) return;
        if (_context.SettingsAgent.Current.CloseToTray) {
            e.Cancel = true;
            Hide();
            return;
        }

        _context.ExitApplication();
    }
}
