using System.Text;
using VibeDream.Cli.Controllers;

namespace VibeDream.Cli;

/// <summary> VibeDream Agent 命令行协作桥入口（强制无 BOM UTF-8 控制台编码） </summary>
public static class Program {
    public static int Main(string[] args) {
        Encoding utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.OutputEncoding = utf8NoBom;
        Console.InputEncoding = utf8NoBom;
        return CliCommandRouterController.Execute(args);
    }
}
