using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace BamCam.App.Services.Mcp;

/// <summary>One AI assistant connected to this BamCam: its name, and whether the user lets it change the drawing.</summary>
public sealed class McpConnection
{
    /// <summary>The name the assistant gives itself.</summary>
    public string Client = "";

    /// <summary>Null until the user was asked.</summary>
    public bool? MayChange;
}

/// <summary>
/// The local channel between <c>BamCam --mcp</c> (started by the AI assistant) and the running BamCam: a named pipe that
/// only programs of the same user can open; no network port. One JSON object per line in each direction.
/// </summary>
public static class McpChannel
{
    /// <summary>
    /// The name of the pipe: one per user and system folder, so that a BamCam with its own BAMCAM_SYSTEM has its own.
    /// Short, since on macOS and Linux it is a file whose path may not be long.
    /// </summary>
    public static string PipeName { get; } = "bamcam-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Environment.UserName + "|" + (OperatingSystem.IsWindows() ? SystemLibrary.SystemFolder.ToLowerInvariant() : SystemLibrary.SystemFolder))))[..12].ToLowerInvariant();

    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>A line longer than this is no message of ours.</summary>
    private const int MaxLine = 16 * 1024 * 1024;

    /// <summary>Reads one line; null at the end.</summary>
    internal static async Task<string?> ReadLine(StreamReader reader, CancellationToken cancel)
    {
        var line = await reader.ReadLineAsync(cancel);
        return line is { Length: > MaxLine } ? throw new InvalidDataException("The message is too long.") : line;
    }
}

/// <summary>The side of the running BamCam: takes connections and hands their calls to <paramref name="call"/>.</summary>
public sealed class McpServer(Func<McpConnection, string, JsonObject, Task<JsonObject>> call, string? pipeName = null, string? lockFile = null) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly List<McpConnection> _connections = [];

    /// <summary>A connection was made, named or closed (raised on a worker thread).</summary>
    public event Action? ConnectionsChanged;

    public IReadOnlyList<McpConnection> Connections()
    {
        lock (_connections) return _connections.ToList();
    }

    public void Start() => _ = Task.Run(Accept);

    private async Task Accept()
    {
        var name = pipeName ?? McpChannel.PipeName;
        try
        {
            using var only = await OnlyOne();
            while (!_stop.IsCancellationRequested)
            {
                NamedPipeServerStream pipe;
                try
                {
                    pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                }
                catch (IOException)
                {
                    await Task.Delay(1000, _stop.Token); // all connections taken
                    continue;
                }
                try
                {
                    await pipe.WaitForConnectionAsync(_stop.Token);
                }
                catch (Exception ex)
                {
                    await pipe.DisposeAsync();
                    if (ex is OperationCanceledException) throw;
                    continue;
                }
                _ = Serve(pipe);
            }
        }
        catch (OperationCanceledException)
        {
            // Switched off or BamCam closes.
        }
    }

    /// <summary>With several BamCam windows the first one takes the connections, and the next one when it closes.</summary>
    private async Task<IDisposable> OnlyOne()
    {
        var file = lockFile ?? Path.Combine(SystemLibrary.SystemFolder, "mcp.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        while (true)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(2000, _stop.Token);
            }
        }
    }

    private async Task Serve(NamedPipeServerStream pipe)
    {
        var connection = new McpConnection();
        lock (_connections) _connections.Add(connection);
        try
        {
            await using (pipe)
            {
                using var reader = new StreamReader(pipe, McpChannel.Utf8, false, 4096, leaveOpen: true);
                while (await McpChannel.ReadLine(reader, _stop.Token) is { } line)
                {
                    JsonObject answer;
                    try
                    {
                        var message = JsonNode.Parse(line)!.AsObject();
                        // Shown in the question to the user: one short line.
                        var client = new string(((string?)message["client"] ?? "").Where(c => !char.IsControl(c)).Take(60).ToArray()).Trim();
                        if (connection.Client != client)
                        {
                            connection.Client = client;
                            ConnectionsChanged?.Invoke();
                        }
                        answer = await call(connection, (string)message["tool"]!, message["arguments"]!.AsObject());
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        answer = McpProtocol.Failure(ex.Message);
                    }
                    await pipe.WriteAsync(McpChannel.Utf8.GetBytes(answer.ToJsonString(McpProtocol.Json) + "\n"), _stop.Token);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException)
        {
            // The assistant went away, or the connection was switched off.
        }
        finally
        {
            lock (_connections) _connections.Remove(connection);
            ConnectionsChanged?.Invoke();
        }
    }

    public void Dispose() => _stop.Cancel();
}

/// <summary>
/// <c>BamCam --mcp</c>: started by the AI assistant, opens no window. Speaks MCP on standard input and output and passes
/// the calls on to the running BamCam; connects again when BamCam was closed and started anew.
/// </summary>
public sealed class McpBridge(string? pipeName = null) : IDisposable
{
    public const string Option = "--mcp";

    private readonly SemaphoreSlim _one = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private StreamReader? _reader;

    public static int RunBridge()
    {
        using var bridge = new McpBridge();
        using var input = new StreamReader(Console.OpenStandardInput(), McpChannel.Utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), McpChannel.Utf8);
        var version = typeof(McpBridge).Assembly.GetName().Version?.ToString(3) ?? "";
        new McpProtocol(bridge.Call, version).Run(input, output).GetAwaiter().GetResult();
        return 0;
    }

    public async Task<JsonObject> Call(string client, string tool, JsonObject arguments)
    {
        await _one.WaitAsync();
        try
        {
            var line = new JsonObject { ["client"] = client, ["tool"] = tool, ["arguments"] = arguments.DeepClone() }.ToJsonString(McpProtocol.Json) + "\n";
            var bytes = McpChannel.Utf8.GetBytes(line);
            // Writing to a BamCam closed since the last call fails: then a new connection, once. A call that was sent is
            // not repeated, it may have changed something.
            if (_pipe != null)
            {
                try
                {
                    await _pipe.WriteAsync(bytes);
                }
                catch (IOException)
                {
                    Close();
                }
            }
            if (_pipe == null)
            {
                if (!await Connect())
                    return McpProtocol.Failure("BamCam is not running, or the connection is switched off there. Ask the user to start BamCam and to tick Tools > Options > AI Assistants > Allow AI Assistants (MCP).");
                await _pipe!.WriteAsync(bytes);
            }
            if (await McpChannel.ReadLine(_reader!, default) is { } answer) return JsonNode.Parse(answer)!.AsObject();
            Close();
            return McpProtocol.Failure("BamCam closed the connection before it answered. Call get_drawing to see the state of the drawing.");
        }
        catch (IOException ex)
        {
            Close();
            return McpProtocol.Failure("The connection to BamCam was lost: " + ex.Message);
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task<bool> Connect()
    {
        var pipe = new NamedPipeClientStream(".", pipeName ?? McpChannel.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(3000);
            _pipe = pipe;
            _reader = new StreamReader(pipe, McpChannel.Utf8, false, 4096, leaveOpen: true);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            await pipe.DisposeAsync();
            return false;
        }
    }

    private void Close()
    {
        _reader?.Dispose();
        _pipe?.Dispose();
        _reader = null;
        _pipe = null;
    }

    public void Dispose() => Close();
}
