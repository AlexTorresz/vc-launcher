using System.Buffers.Binary;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;

namespace Launcher.Core;

public static class DiscordPresence
{
    private const int Handshake = 0;
    private const int Frame = 1;
    private const int Close = 2;
    private const int Ping = 3;
    private const int Pong = 4;

    public static bool IsValidId(string? value) =>
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;

    internal static async Task RunAsync(string applicationId, DateTimeOffset start, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = await ConnectAsync(stop);
                if (pipe is not null)
                    await PublishAsync(pipe, applicationId, start, stop);
                await Task.Delay(TimeSpan.FromSeconds(5), stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                InvalidDataException or JsonException or OperationCanceledException)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(5), stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private static async Task<NamedPipeClientStream?> ConnectAsync(CancellationToken stop)
    {
        for (int index = 0; index < 10; index++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{index}", PipeDirection.InOut,
                PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(50, stop);
                return pipe;
            }
            catch (TimeoutException) { pipe.Dispose(); }
            catch { pipe.Dispose(); throw; }
        }
        return null;
    }

    private static async Task PublishAsync(Stream pipe, string applicationId, DateTimeOffset start, CancellationToken stop)
    {
        using (var handshakeTimeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            handshakeTimeout.CancelAfter(TimeSpan.FromSeconds(2));
            var token = handshakeTimeout.Token;
            await WriteAsync(pipe, Handshake, JsonSerializer.SerializeToUtf8Bytes(new { v = 1, client_id = applicationId }), token);
            var (opcode, payload) = await ReadAsync(pipe, token);
            if (opcode != Frame)
                return;
            using var response = JsonDocument.Parse(payload);
            if (response.RootElement.ValueKind != JsonValueKind.Object ||
                !response.RootElement.TryGetProperty("evt", out var evt) ||
                evt.ValueKind != JsonValueKind.String || evt.GetString() != "READY")
                return;
        }

        try
        {
            var activity = new { type = 0, details = "Jogando GTA VI", timestamps = new { start = start.ToUnixTimeSeconds() } };
            await SetActivityAsync(pipe, activity, stop);
            while (true)
            {
                var (opcode, payload) = await ReadAsync(pipe, stop);
                if (opcode == Close)
                    return;
                if (opcode == Ping)
                    await WriteAsync(pipe, Pong, payload, stop);
            }
        }
        finally
        {
            if (stop.IsCancellationRequested)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
                try { await SetActivityAsync(pipe, null, cleanup.Token); }
                catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
            }
        }
    }

    private static Task SetActivityAsync(Stream pipe, object? activity, CancellationToken token) =>
        WriteAsync(pipe, Frame, JsonSerializer.SerializeToUtf8Bytes(new
        {
            cmd = "SET_ACTIVITY",
            args = new { pid = Environment.ProcessId, activity },
            nonce = Guid.NewGuid().ToString("N")
        }), token);

    private static async Task WriteAsync(Stream pipe, int opcode, byte[] payload, CancellationToken token)
    {
        var message = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(message, opcode);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(4), payload.Length);
        payload.CopyTo(message, 8);
        await pipe.WriteAsync(message, token);
    }

    private static async Task<(int Opcode, byte[] Payload)> ReadAsync(Stream pipe, CancellationToken token)
    {
        var header = new byte[8];
        await pipe.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length is < 0 or > 65536)
            throw new InvalidDataException("Mensagem inválida do Discord.");
        var payload = new byte[length];
        await pipe.ReadExactlyAsync(payload, token);
        return (BinaryPrimitives.ReadInt32LittleEndian(header), payload);
    }
}
