using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace VibeDream.Launcher;

/// <summary> 零黑框单文件 Windows 启动器（支持透传含中文与空格的归档路径唤起 VibeDreamDesktop.exe） </summary>
internal static class Program {
    [STAThread]
    private static void Main(string[] args) {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates = {
            Path.Combine(baseDir, "dist", "VibeDreamDesktop", "VibeDreamDesktop.exe"),
            Path.Combine(baseDir, "VibeDreamDesktop.exe"),
            Path.GetFullPath(Path.Combine(baseDir, "src", "VibeDream.Desktop", "bin", "Release", "net8.0-windows", "VibeDreamDesktop.exe"))
        };

        string? exe = candidates.FirstOrDefault(File.Exists);
        if (string.IsNullOrEmpty(exe)) {
            MessageBox.Show(
                "未找到 VibeDreamDesktop.exe，请先运行根目录 BuildRelease.bat 构建发布包。",
                "VibeDream 启动器",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        ProcessStartInfo psi = new() {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? baseDir,
            UseShellExecute = false
        };
        for (int i = 0; i < args.Length; i++) {
            psi.ArgumentList.Add(args[i]);
        }

        Process.Start(psi);
    }
}
