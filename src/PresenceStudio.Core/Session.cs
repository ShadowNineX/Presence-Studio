using DiscordPresenceSharp;

namespace PresenceStudio.Core;

/// <summary>One desktop IPC client. The UI submits snapshots, never a mutable draft.</summary>
public sealed class Session(DiscordIpcOptions? options = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private DiscordPresenceClient? client;
    private bool disposed;
    public Presence? Published { get; private set; }
    public DateTimeOffset? Started { get; private set; }
    public bool Live => Published != null && client?.IsConnected == true;

    public async Task ApplyAsync(Presence draft, CancellationToken token = default, bool waitForDiscord = false)
    {
        if (!await gate.WaitAsync(0, token)) throw new InvalidOperationException("Wait for the current action to finish.");
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var id = draft.ApplicationId.Trim();
            var now = DateTimeOffset.UtcNow;
            bool keepTime = Published is { } last && last.Profile == draft.Profile &&
                last.ApplicationId.Trim() == id && last.Clock == draft.Clock && last.Minutes == draft.Minutes;
            var start = keepTime ? Started ?? now : now;
            var activity = draft.Compose(start);
            if (client != null && client.ApplicationId != id) await CloseAsync();
            if (client == null)
            {
                var candidate = new DiscordPresenceClient(id, options);
                try
                {
                    if (waitForDiscord)
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(45));
                        await candidate.WaitForConnectionAsync(timeout.Token);
                    }
                    else await candidate.ConnectAsync(token);
                    await candidate.SetPresenceAsync(activity, token);
                    client = candidate;
                }
                catch
                {
                    await candidate.DisposeAsync();
                    throw;
                }
            }
            else
            {
                if (!client.IsConnected) await client.ConnectAsync(token);
                await client.SetPresenceAsync(activity, token);
            }
            Started = start;
            Published = draft;
        }
        finally { gate.Release(); }
    }

    public async Task StopAsync()
    {
        await gate.WaitAsync();
        try { await CloseAsync(); }
        finally { gate.Release(); }
    }

    private async Task CloseAsync()
    {
        var old = client;
        client = null;
        Published = null;
        Started = null;
        // Request an explicit acknowledgement. Disposal also cancels reconnect on failure.
        if (old == null) return;
        try
        {
            if (old.IsConnected) await old.ClearPresenceAsync();
        }
        finally { await old.DisposeAsync(); }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try
        {
            disposed = true;
            await CloseAsync();
        }
        finally { gate.Release(); }
    }
}
