using VibeDream.Desktop.Agents;
using VibeDream.Desktop.Controllers;

namespace VibeDream.Desktop;

/// <summary> 桌面应用显式装配上下文（遵循 VIBE 规约：零 DI 容器、零反射、全生命周期确定掌控） </summary>
public sealed class DesktopAppContext : IDisposable {
    public DesktopSettingsAgent SettingsAgent { get; }
    public SingleInstanceAgent SingleInstanceAgent { get; }
    public CanvasBridgeController BridgeController { get; }
    public TrayIconAgent TrayAgent { get; }

    public MainWindow? MainWindow { get; private set; }
    public bool IsShuttingDown { get; private set; }

    public DesktopAppContext(SingleInstanceAgent singleInstanceAgent) {
        SingleInstanceAgent = singleInstanceAgent;
        SettingsAgent = new DesktopSettingsAgent();
        BridgeController = new CanvasBridgeController(SettingsAgent);
        TrayAgent = new TrayIconAgent(ShowMainWindow, ExitApplication);

        BridgeController.ShowMainWindowHandler = ShowMainWindow;
        BridgeController.UpdateMainWindowTitleHandler = title => {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => MainWindow?.UpdateNativeTitle(title));
        };
        BridgeController.UpdateThemeChromeHandler = theme => {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => MainWindow?.UpdateThemeChrome(theme));
        };
    }

    public async Task StartAsync(string[] args) {
        TrayAgent.Initialize();

        SingleInstanceAgent.ActivationReceivedEvt += forwardedArgs => {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => {
                ShowMainWindow();
                if (forwardedArgs.Length > 0) {
                    BridgeController.HandleShellOpenPath(forwardedArgs[0]);
                }
            });
        };

        MainWindow = new MainWindow(this);
        bool startInTray = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        if (!startInTray) {
            MainWindow.Show();
        }

        await MainWindow.InitializeWebViewAsync();

        string? fileArg = args.FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(fileArg)) {
            BridgeController.HandleShellOpenPath(fileArg);
        }
    }

    public void ShowMainWindow() {
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => MainWindow?.ShowAndActivate());
    }

    public void ExitApplication() {
        if (IsShuttingDown) return;
        IsShuttingDown = true;
        Dispose();
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => System.Windows.Application.Current.Shutdown());
    }

    public void Dispose() {
        TrayAgent.Dispose();
        BridgeController.Dispose();
        SingleInstanceAgent.Dispose();
    }
}
