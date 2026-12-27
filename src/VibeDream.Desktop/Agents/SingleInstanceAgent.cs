using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace VibeDream.Desktop.Agents;

/// <summary> 单实例守护与当前用户 ACL 鉴权命名管道参数转发 Agent </summary>
public sealed class SingleInstanceAgent : IDisposable {
    private const string MutexName = "Local\\VibeDream_Desktop_SingleInstance_Mutex";
    private const string PipeName = "VibeDream_Desktop_Activation_Pipe";

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public bool IsPrimaryInstance { get; }
    public event Action<string[]>? ActivationReceivedEvt;

    public SingleInstanceAgent() {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        IsPrimaryInstance = createdNew;
        if (IsPrimaryInstance) {
            _ = Task.Run(() => ListenLoopAsync(_cts.Token));
        }
    }

    public static void ForwardArgsToPrimary(string[] args) {
        try {
            using NamedPipeClientStream client = new(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            string payload = string.Join("\n", args);
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
        }
        catch {
            // 主实例未就绪时忽略
        }
    }

    private static PipeSecurity CreateCurrentUserPipeSecurity() {
        PipeSecurity security = new();
        SecurityIdentifier? currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser != null) {
            security.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.FullControl, AccessControlType.Allow));
        }

        return security;
    }

    private async Task ListenLoopAsync(CancellationToken ct) {
        PipeSecurity pipeSecurity = CreateCurrentUserPipeSecurity();
        while (!ct.IsCancellationRequested) {
            try {
                await using NamedPipeServerStream server = NamedPipeServerStreamAcl.Create(
                    PipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    0,
                    0,
                    pipeSecurity);
                await server.WaitForConnectionAsync(ct);
                using StreamReader reader = new(server, Encoding.UTF8);
                string payload = await reader.ReadToEndAsync(ct);
                string[] args = string.IsNullOrWhiteSpace(payload)
                    ? Array.Empty<string>()
                    : payload.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                ActivationReceivedEvt?.Invoke(args);
            }
            catch (OperationCanceledException) {
                break;
            }
            catch {
                await Task.Delay(250, ct);
            }
        }
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
        if (IsPrimaryInstance) {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
    }
}
