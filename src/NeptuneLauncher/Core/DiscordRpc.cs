using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Neptune;

/// <summary>
/// Minimal Discord Rich Presence client over the local Discord IPC pipe. No external package:
/// it speaks the two opcodes the presence needs (HANDSHAKE and SET_ACTIVITY).
/// Any connection problem is ignored: Discord may not be running.
/// </summary>
public sealed class DiscordRpcService : IDisposable
{
    private const int OpHandshake = 0;
    private const int OpFrame = 1;
    private const int OpClose = 2;
    private const int OpPing = 3;
    private const int OpPong = 4;

    private readonly SemaphoreSlim _wake = new(0);
    private readonly object _writeLock = new();

    private Stream? _stream;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    private string _clientId = "";
    private bool _enabled;
    private string _details = "";
    private string _state = "";
    private long _startUnix;
    private bool _disposed;

    public DiscordRpcService()
    {
        _startUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    public bool IsConnected { get; private set; }

    /// <summary>Reads the settings and restarts the connection when the switch or the built-in application ID changed.</summary>
    public void Configure(Settings settings)
    {
        var clientId = LauncherContent.DiscordAppId.Trim();
        var enabled = settings.DiscordRpc && clientId.Length > 0;
        if (enabled == _enabled && clientId == _clientId && _loop is not null) return;

        _enabled = enabled;
        _clientId = clientId;
        Restart();
    }

    public void SetIdle()
    {
        SetActivity(Loc.T("Rpc_Idle"), "");
    }

    public void SetPlaying(string instanceName, string versionLine, string? serverName)
    {
        var details = Loc.F("Rpc_Playing", instanceName);
        var state = string.IsNullOrWhiteSpace(serverName)
            ? versionLine
            : $"{versionLine} · {Loc.F("Rpc_OnServer", serverName)}";
        SetActivity(details, state);
    }

    public void SetActivity(string details, string state)
    {
        _details = details ?? "";
        _state = state ?? "";
        if (IsConnected) PushActivity();
        _wake.Release();
    }

    private void Restart()
    {
        StopLoop();

        if (_disposed || !_enabled)
        {
            IsConnected = false;
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loop = Task.Run(() => RunAsync(token));
    }

    private void StopLoop()
    {
        try
        {
            _cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already stopped.
        }

        CloseStream();
        _cts?.Dispose();
        _cts = null;
        _loop = null;
        IsConnected = false;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_enabled || _clientId.Length == 0)
                {
                    await Task.Delay(1000, ct);
                    continue;
                }

                var stream = await ConnectAsync(ct);
                if (stream is null)
                {
                    await DelayOrWakeAsync(TimeSpan.FromSeconds(10), ct);
                    continue;
                }

                lock (_writeLock) _stream = stream;
                await SendAsync(stream, OpHandshake, new { v = 1, client_id = _clientId }, ct);
                var ready = await ReadFrameAsync(stream, ct);
                if (ready is not { Opcode: OpFrame })
                {
                    CloseStream();
                    await DelayOrWakeAsync(TimeSpan.FromSeconds(10), ct);
                    continue;
                }

                IsConnected = true;
                await PushActivityAsync(ct);
                await ReadLoopAsync(stream, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // Discord closed the pipe or is not running: retry later.
            }
            finally
            {
                IsConnected = false;
                CloseStream();
            }

            if (!ct.IsCancellationRequested) await DelayOrWakeAsync(TimeSpan.FromSeconds(10), ct);
        }
    }

    private async Task ReadLoopAsync(Stream stream, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var frame = await ReadFrameAsync(stream, ct);
            if (frame is null) return;

            if (frame.Value.Opcode == OpClose) return;
            if (frame.Value.Opcode == OpPing)
            {
                await SendRawAsync(stream, OpPong, frame.Value.Payload, ct);
            }
        }
    }

    private async Task DelayOrWakeAsync(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await _wake.WaitAsync(delay, ct);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
    }

    private void PushActivity()
    {
        var stream = _stream;
        if (stream is null) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await PushActivityAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                // The read loop notices the broken pipe and reconnects.
            }
        });
    }

    private async Task PushActivityAsync(CancellationToken ct)
    {
        var stream = _stream;
        if (stream is null) return;

        var activity = new Dictionary<string, object?>
        {
            ["details"] = _details.Length > 0 ? _details : Loc.T("Rpc_Idle"),
            ["state"] = _state.Length > 0 ? _state : null
        };

        if (_details.Length > 0 || _state.Length > 0)
        {
            activity["timestamps"] = new Dictionary<string, object> { ["start"] = _startUnix };
        }

        if (activity["state"] is null) activity.Remove("state");

        var payload = new Dictionary<string, object?>
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new Dictionary<string, object?>
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = activity
            },
            ["nonce"] = Guid.NewGuid().ToString()
        };

        await SendAsync(stream, OpFrame, payload, ct);
    }

    private async Task<Stream?> ConnectAsync(CancellationToken ct)
    {
        for (var index = 0; index <= 9; index++)
        {
            if (ct.IsCancellationRequested) return null;

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var pipe = new NamedPipeClientStream(".", $"discord-ipc-{index}", PipeDirection.InOut, PipeOptions.Asynchronous);
                    await pipe.ConnectAsync(200, ct);
                    return pipe;
                }

                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                var path = IpcPath(index);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Try the next slot.
            }
        }

        return null;
    }

    private static string IpcPath(int index)
    {
        foreach (var dir in new[]
                 {
                     Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
                     Environment.GetEnvironmentVariable("TMPDIR"),
                     Environment.GetEnvironmentVariable("TMP"),
                     "/tmp"
                 })
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) return Path.Combine(dir, $"discord-ipc-{index}");
        }

        return $"/tmp/discord-ipc-{index}";
    }

    private static Task SendAsync(Stream stream, int opcode, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload);
        return SendRawAsync(stream, opcode, json, ct);
    }

    private static async Task SendRawAsync(Stream stream, int opcode, string payload, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        var frame = new byte[8 + bytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), bytes.Length);
        bytes.CopyTo(frame, 8);

        lock (stream)
        {
            stream.Write(frame, 0, frame.Length);
            stream.Flush();
        }

        await Task.CompletedTask;
    }

    private static async Task<(int Opcode, string Payload)?> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        if (!await ReadExactAsync(stream, header, ct)) return null;

        var opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        if (length < 0 || length > 1_000_000) return null;

        var payload = new byte[length];
        if (!await ReadExactAsync(stream, payload, ct)) return null;
        return (opcode, Encoding.UTF8.GetString(payload));
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct);
            if (read <= 0) return false;
            offset += read;
        }

        return true;
    }

    private void CloseStream()
    {
        Stream? stream;
        lock (_writeLock)
        {
            stream = _stream;
            _stream = null;
        }

        try
        {
            stream?.Dispose();
        }
        catch (Exception)
        {
            // The pipe is already gone.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _enabled = false;
        StopLoop();
        _wake.Dispose();
    }
}
