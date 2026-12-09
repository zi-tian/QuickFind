using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace QuickFind.Platform;

/// <summary>
/// 单实例命令通道：Explorer 右键菜单启动的第二个进程把“搜索哪个路径”
/// 发给正在运行的 QuickFind，避免只能唤起旧窗口却带不上参数。
/// </summary>
public static class CommandPipe
{
    private const string PipeName = "QuickFind.Command.v1";
    private static CancellationTokenSource? _cts;

    public static event Action<string>? Received;

    public static void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    string? line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(line))
                        Received?.Invoke(line);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // 端口被占用/客户端瞬断时稍等再重建，不能把常驻程序带崩。
                    try { await Task.Delay(120, token).ConfigureAwait(false); } catch { break; }
                }
            }
        }, token);
    }

    /// <summary>把一条命令送给已在运行的实例；实例不在或启动中则返回 false。</summary>
    public static bool TrySend(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(350);
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            writer.WriteLine(command);
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
