using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using DiscordPresenceSharp;

// A private, randomly named pipe. It cannot collide with Discord's discovery endpoints.
internal sealed class DiscordPeer : IAsyncDisposable
{
    private readonly string name = $"studio-test-{Guid.NewGuid():N}";
    private readonly NamedPipeServerStream server;
    private readonly CancellationTokenSource deadline = new(TimeSpan.FromSeconds(8));

    public DiscordPeer() => server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    public DiscordIpcOptions Options => new()
    {
        AutoReconnect = false,
        CommandTimeout = TimeSpan.FromSeconds(2),
        Transport = async token =>
        {
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await client.ConnectAsync(token); return client; }
            catch { client.Dispose(); throw; }
        }
    };

    internal async Task Handshake(string expected)
    {
        await server.WaitForConnectionAsync(deadline.Token);
        var hello = await Read(0);
        Checks.Require(hello.GetProperty("client_id").GetString() == expected, "handshake has the supplied application ID");
    }

    internal async Task<bool> ClosedWithoutSending() =>
        await server.ReadAsync(new byte[1], deadline.Token) == 0;

    internal async Task Ready(string expected)
    {
        await Handshake(expected);
        await Write(new { cmd = "DISPATCH", evt = "READY", data = new { v = 1, user = new { id = "40", username = "fixture" } } });
    }

    internal async Task<JsonElement> Activity(bool reject = false)
    {
        var request = await Read(1);
        string? nonce = request.GetProperty("nonce").GetString();
        Checks.Require(request.GetProperty("cmd").GetString() == "SET_ACTIVITY" && nonce != null, "ordered RPC command");
        var args = request.GetProperty("args");
        Checks.Require(args.GetProperty("pid").GetInt32() == Environment.ProcessId, "correct process ID");
        if (reject) await Write(new { cmd = "SET_ACTIVITY", evt = "ERROR", nonce, data = new { code = 4000, message = "test rejection" } });
        else await Write(new { cmd = "SET_ACTIVITY", nonce, data = (string?)null });
        return args.TryGetProperty("activity", out var activity) ? activity : default;
    }

    private async Task<JsonElement> Read(int opcode)
    {
        byte[] header = new byte[8];
        await server.ReadExactlyAsync(header, deadline.Token);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        Checks.Require(BinaryPrimitives.ReadInt32LittleEndian(header) == opcode && size is >= 0 and <= 65536, "valid IPC header");
        var payload = new byte[size];
        await server.ReadExactlyAsync(payload, deadline.Token);
        return JsonSerializer.Deserialize<JsonElement>(payload);
    }

    private async Task Write(object message)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message);
        byte[] frame = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, 1);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), payload.Length);
        payload.CopyTo(frame, 8);
        await server.WriteAsync(frame, deadline.Token);
    }

    public ValueTask DisposeAsync()
    {
        deadline.Dispose();
        return server.DisposeAsync();
    }
}
