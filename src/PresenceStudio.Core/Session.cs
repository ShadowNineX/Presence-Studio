using DiscordPresenceSharp;

namespace PresenceStudio.Core;

/// <summary>One desktop IPC client. The UI submits snapshots, never a mutable draft.</summary>
public sealed class Session(DiscordIpcOptions? options = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private DiscordPresenceClient? client;
    private bool disposed;
    public Presence? Published { get; private set; }
    public Presence? Pending { get; private set; }
    public DateTimeOffset? Started { get; private set; }
    public bool Live => Published != null && client?.IsConnected == true;

    public DateTimeOffset? TimerOrigin(Presence draft) =>
        Published is { } last && last.ProfileId == draft.ProfileId &&
        last.ApplicationId.Trim() == draft.ApplicationId.Trim() && last.Clock == draft.Clock &&
        (draft.Clock != ClockMode.Countdown || last.Minutes == draft.Minutes) ? Started : null;

    public async Task ApplyAsync(Presence draft, CancellationToken token = default, bool waitForDiscord = false)
    {
        if (!await gate.WaitAsync(0, token)) throw new InvalidOperationException("Wait for the current action to finish.");
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var id = draft.ApplicationId.Trim();
            var origin = TimerOrigin(draft);
            var activity = draft.Compose(origin ?? DateTimeOffset.UtcNow);
            Pending = draft;
            async Task Send(DiscordPresenceClient target)
            {
                // Validate before IPC, but only start a relative timer after READY.
                if (origin == null)
                {
                    origin = DateTimeOffset.UtcNow;
                    if (draft.Clock is ClockMode.Elapsed or ClockMode.Countdown)
                        activity = draft.Compose(origin.Value);
                }
                await target.SetPresenceAsync(activity, token);
            }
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
                    await Send(candidate);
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
                await Send(client);
            }
            Started = origin;
            Published = draft;
        }
        finally { Pending = null; gate.Release(); }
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
