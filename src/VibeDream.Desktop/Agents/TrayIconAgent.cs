using System.Drawing;
using WinForms = System.Windows.Forms;

namespace VibeDream.Desktop.Agents;

/// <summary> 系统托盘常驻管理 Agent </summary>
public sealed class TrayIconAgent : IDisposable {
    private readonly Action _openMainHandler;
    private readonly Action _exitAppHandler;
    private WinForms.NotifyIcon? _notifyIcon;
    private bool _disposed;

    public TrayIconAgent(Action openMainHandler, Action exitAppHandler) {
        _openMainHandler = openMainHandler;
        _exitAppHandler = exitAppHandler;
    }

    public void Initialize() {
        Icon? appIcon = null;
        try {
            if (!string.IsNullOrEmpty(Environment.ProcessPath)) {
                appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
            }
        }
        catch {
            // 回退默认图标
        }

        _notifyIcon = new WinForms.NotifyIcon {
            Icon = appIcon ?? SystemIcons.Application,
            Text = "VibeDream Studio",
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => _openMainHandler();

        WinForms.ContextMenuStrip menu = new();
        menu.Items.Add("打开 VibeDream 主窗口", null, (_, _) => _openMainHandler());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("退出 VibeDream", null, (_, _) => _exitAppHandler());
        _notifyIcon.ContextMenuStrip = menu;
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        if (_notifyIcon != null) {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
    }
}
