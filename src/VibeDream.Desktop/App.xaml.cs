using System.Windows;
using VibeDream.Desktop.Agents;

namespace VibeDream.Desktop;

public partial class App : System.Windows.Application {
    private DesktopAppContext? _appContext;

    protected override async void OnStartup(StartupEventArgs e) {
        base.OnStartup(e);

        SingleInstanceAgent singleInstance = new();
        if (!singleInstance.IsPrimaryInstance) {
            SingleInstanceAgent.ForwardArgsToPrimary(e.Args);
            singleInstance.Dispose();
            Shutdown();
            return;
        }

        _appContext = new DesktopAppContext(singleInstance);
        await _appContext.StartAsync(e.Args);
    }

    protected override void OnExit(ExitEventArgs e) {
        _appContext?.Dispose();
        base.OnExit(e);
    }
}
