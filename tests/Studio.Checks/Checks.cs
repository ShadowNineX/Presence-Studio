using System.Text.Json;
using DiscordPresenceSharp;
using PresenceStudio.Core;

internal static class Checks
{
    private static int count;

    internal static void Require(bool condition, string rule)
    {
        if (!condition) throw new Exception($"FAILED: {rule}");
        count++;
    }

    private static async Task Refuses<T>(Func<Task> action, string reason) where T : Exception
    {
        try { await action(); }
        catch (T) { count++; return; }
        throw new Exception($"FAILED: accepted {reason}");
    }

    internal static async Task Run(string? supplied)
    {
        var draft = Presence.Example with
        {
            ApplicationId = supplied ?? new string('2', 18), DetailsUrl = "https://example.org/details",
            StateUrl = "https://example.org/state", Size = "2", Capacity = "4", Display = StatusDisplayType.State,
            Large = "sunset", LargeUrl = "https://example.org/large", LargeText = "Dusk",
            Small = "https://example.org/icon.png", SmallText = "Studio", SmallUrl = "https://example.org/small",
            Label1 = "Listen", Link1 = "https://example.org", Label2 = "Join", Link2 = "https://example.org/join"
        };
        var now = DateTimeOffset.FromUnixTimeSeconds(1760000000);
        var full = draft.Compose(now);
        Require(full.Start == now && full.End == null && full.State == draft.State, "elapsed time and state");
        foreach (ActivityType type in Enum.GetValues<ActivityType>())
        foreach (StatusDisplayType display in Enum.GetValues<StatusDisplayType>())
        {
            var p = draft with { Type = type, Display = display, Size = "", Capacity = "", Clock = ClockMode.None };
            var a = p.Compose(now);
            Require(a.Type == type && a.StatusDisplay == display && a.Party == null && a.Start == null, "activity type and display");
        }
        foreach (string minutes in new[] { "1", "60", "10080" })
        {
            var a = (draft with { Clock = ClockMode.Countdown, Minutes = minutes }).Compose(now);
            Require(a.Start == now && a.End == now.AddMinutes(int.Parse(minutes)), "countdown bounds");
        }
        var range = (draft with { Clock = ClockMode.Custom, Start = "2026-03-01 09:00", End = "2026-03-01 11:00" }).Compose(now);
        Require(range.End - range.Start == TimeSpan.FromHours(2), "custom date interval");
        var skipped = new DateTime(2027, 3, 28, 2, 30, 0);
        if (TimeZoneInfo.Local.IsInvalidTime(skipped))
            await Refuses<ArgumentException>(() => Task.FromResult(
                (draft with { Clock = ClockMode.Custom, Start = "2027-03-28 02:30" }).Compose(now)), "skipped local time");
        Require((draft with { Name = new string('é', 64) }).Compose(now).Name!.Length == 64, "UTF-8 boundary");
        Require((draft with { Size = "1", Capacity = "1" }).Compose(now).Party?.Size == 1, "full party valid");
        Require((draft with { Size = "1", Capacity = "10000" }).Compose(now).Party?.Capacity == 10000, "maximum capacity");
        var competing = draft with { Type = ActivityType.Competing };
        Require(competing.PartyConflict() && competing.TimerConflict(), "both incompatible controls flagged");
        var blank = competing with { Size = " ", Capacity = " ", Clock = ClockMode.None };
        Require(!blank.PartyConflict() && !blank.TimerConflict() && blank.Compose(now).Party == null,
            "blank optional fields are absent from preview and activity");
        foreach (var (bad, field) in new (Presence, string)[]
        {
            (draft with { ApplicationId = "" }, nameof(Presence.ApplicationId)),
            (draft with { StateUrl = "bad" }, nameof(Presence.StateUrl)),
            (draft with { State = "", Display = StatusDisplayType.Name }, nameof(Presence.State)),
            (draft with { Details = "", Display = StatusDisplayType.Name }, nameof(Presence.Details)),
            (draft with { LargeUrl = "file:///local" }, nameof(Presence.LargeUrl)),
            (draft with { Link1 = "" }, nameof(Presence.Link1)),
            (draft with { Label2 = " " }, nameof(Presence.Label2)),
            (competing, nameof(Presence.Size)),
            (competing with { Size = "  " }, nameof(Presence.Capacity)),
            (blank with { Clock = ClockMode.Elapsed }, nameof(Presence.Clock)),
            (draft with { Clock = ClockMode.Custom, End = "bad" }, nameof(Presence.End))
        })
        {
            try { bad.Compose(now); throw new Exception($"Accepted invalid {field}"); }
            catch (DraftError error) { Require(error.Field == field, $"focus invalid {field}"); }
        }
        Console.WriteLine($"PASS mapping and boundaries ({count})");

        int opened = 0;
        await using var offline = new Session(new() { Transport = _ => { opened++; throw new IOException("offline"); } });
        foreach (var bad in new[]
        {
            draft with { ApplicationId = "" }, draft with { ApplicationId = "-1" }, draft with { ApplicationId = "abc" },
            draft with { ApplicationId = new string('0', 18) }, draft with { ApplicationId = new string('9', 21) },
            draft with { State = "" }, draft with { DetailsUrl = "file:///x" }, draft with { Large = "" },
            draft with { Large = @"C:\example.png" }, draft with { LargeUrl = "bad" }, draft with { SmallUrl = "https://a:b@example.org" },
            draft with { Name = new string('é',65) }, draft with { Label1 = "" }, draft with { Label2 = new string('a',33) },
            draft with { Link1 = "" }, draft with { Link2 = "http://bad url" }, draft with { Size = "0" },
            draft with { Size = "-1" }, draft with { Size = "5" }, draft with { Size = "1.5" }, draft with { Capacity = "10001" },
            draft with { Clock = ClockMode.Custom, Start = "2026-01-01 10:00", End = "2026-01-01 09:00" },
            draft with { Clock = ClockMode.Custom, Start = "invalid" }, draft with { Clock = ClockMode.Custom },
            draft with { Clock = ClockMode.Countdown, Minutes = "0" }, draft with { Clock = ClockMode.Countdown, Minutes = "10081" },
            draft with { Type = ActivityType.Watching }, draft with { Type = ActivityType.Competing, Size = "", Capacity = "" }
        }) await Refuses<ArgumentException>(() => offline.ApplyAsync(bad), "invalid draft");
        Require(opened == 0, "validation precedes connection");
        for (int i = 0; i < 2; i++) await Refuses<IOException>(() => offline.ApplyAsync(draft), "offline");
        Require(opened == 2 && !offline.Live && offline.Published == null, "retry after offline");
        using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(120)))
            await Refuses<OperationCanceledException>(() => offline.ApplyAsync(draft, cancel.Token, true), "cancel startup wait");
        Require(offline.Published == null, "cancelled startup stays offline");
        Console.WriteLine("PASS 28 invalid drafts and offline retry");

        await TestStorage();
        await UpdateChecks.Run();
        const string former = @"C:\Downloads\PresenceStudio-win-x64.exe";
        const string current = @"C:\Tools\Studio.exe";
        Require(StartupEntry.PreviousCopy($"\"{former}\"", current, path => path == former) == former,
            "install from a different folder migrates the previously registered Studio copy");
        Require(StartupEntry.PreviousCopy($"\"{current}\"", current, _ => false) == current, "current autorun entry recognized");
        Require(StartupEntry.PreviousCopy($"\"{former}\"", current, _ => false) == null, "unrelated executable not migrated");
        Require(StartupEntry.PreviousCopy($"\"{former}\" --custom", current, _ => true) == null &&
            StartupEntry.PreviousCopy(null, current, _ => true) == null, "preserve custom or disabled autorun");
        await TestArtwork();
        await TestLocalTime(draft);
        await TestWithdrawBeforeReady(draft);
        await TestPendingClear(draft);
        await using var peer = new DiscordPeer();
        await using var session = new Session(peer.Options);
        var publish = session.ApplyAsync(draft);
        await peer.Ready(draft.ApplicationId);
        Require(!session.Live && session.Published == null, "no live claim before acknowledgement");
        await Refuses<InvalidOperationException>(() => session.ApplyAsync(draft), "overlap");
        var wire = await peer.Activity();
        await publish;
        Require(session.Live && session.Published == draft, "acknowledged draft promoted");
        Require(wire.GetProperty("name").GetString() == draft.Name && wire.GetProperty("details").GetString() == draft.Details &&
            wire.GetProperty("state").GetString() == draft.State && wire.GetProperty("type").GetInt32() == 0 &&
            wire.GetProperty("status_display_type").GetInt32() == 1, "text and display payload");
        Require(wire.GetProperty("details_url").GetString() == draft.DetailsUrl && wire.GetProperty("state_url").GetString() == draft.StateUrl,
            "text links");
        var art = wire.GetProperty("assets");
        Require(art.GetProperty("large_image").GetString() == draft.Large && art.GetProperty("small_image").GetString() == draft.Small &&
            art.GetProperty("large_text").GetString() == draft.LargeText && art.GetProperty("small_text").GetString() == draft.SmallText &&
            art.GetProperty("large_url").GetString() == draft.LargeUrl && art.GetProperty("small_url").GetString() == draft.SmallUrl, "artwork fields");
        Require(wire.GetProperty("buttons").GetArrayLength() == 2 && wire.GetProperty("buttons")[1].GetProperty("url").GetString() == draft.Link2,
            "two buttons");
        Require(wire.GetProperty("party").GetProperty("size").GetRawText() == "[2,4]", "party count");
        var changed = draft with { State = "Private edit" };
        Require(session.Published == draft, "draft stays local");
        var rejected = session.ApplyAsync(changed);
        await peer.Activity(true);
        await Refuses<DiscordRpcException>(() => rejected, "rejected update");
        Require(session.Published == draft && session.Live, "rejection retains acknowledged snapshot");
        var update = session.ApplyAsync(changed);
        var next = await peer.Activity();
        await update;
        Require(next.GetProperty("state").GetString() == changed.State && session.Published == changed, "update acknowledged");
        Require(wire.GetProperty("timestamps").GetRawText() == next.GetProperty("timestamps").GetRawText(), "update preserves timer");
        var stop = session.StopAsync();
        Require((await peer.Activity()).ValueKind is JsonValueKind.Null or JsonValueKind.Undefined, "clear frame removes activity");
        await stop.WaitAsync(TimeSpan.FromSeconds(5));
        await session.StopAsync();
        Require(!session.Live && session.Published == null && session.Started == null, "stop detaches and resets");
        await session.DisposeAsync();
        await Refuses<ObjectDisposedException>(() => session.ApplyAsync(draft), "reopening a disposed session");
        Console.WriteLine("PASS DiscordPresenceSharp named pipe set, reject, retry, update, clear and disposal");
        Console.WriteLine($"PASS {count} checks. Sampled with local files and a private IPC endpoint.");
    }

    private sealed class ArtworkFixture : HttpMessageHandler
    {
        public int Requests;
        public string Next = "/picture.gif";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Require(request.Method == HttpMethod.Get && request.Headers.Authorization == null &&
                request.Headers.Referrer == null && !request.Headers.Contains("Cookie"), "anonymous artwork requests");
            if (request.RequestUri!.AbsolutePath == "/redirect")
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Redirect)
                    { Headers = { Location = new Uri(Next, UriKind.RelativeOrAbsolute) } });
            var content = new ByteArrayContent("GIF89a"u8.ToArray());
            if (request.RequestUri.AbsolutePath == "/oversize") content.Headers.ContentLength = WebArtwork.Limit + 1;
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }

    private static async Task TestArtwork()
    {
        foreach (var value in new[] { "local-key", "file:///test.png", "http://localhost/test", "https://127.0.0.1/a",
                    "https://example.org:8443/b", "https://user@example.org/path", "https://[::1]/" })
            Require(WebArtwork.Source(value) == null, "skip keys and non-public web links");
        var fixture = new ArtworkFixture();
        using var http = new HttpClient(fixture);
        var loader = new WebArtwork(http);
        var url = WebArtwork.Source("  https://example.org/redirect ")!;
        var bytes = await loader.DownloadAsync(url, default);
        Require(fixture.Requests == 2 && bytes.AsSpan().SequenceEqual("GIF89a"u8), "direct GIF bytes survive relative redirects");
        foreach (var target in new[] { "http://example.org/image", "https://127.0.0.1/image", "/oversize", "/redirect",
                     "https://other.example.org/image.gif" })
        {
            fixture.Next = target;
            int before = fixture.Requests;
            await Refuses<InvalidDataException>(() => loader.DownloadAsync(url, default), "bad or oversized image");
            if (target.Contains("other.example.org")) Require(fixture.Requests == before + 1, "no request to a second host");
        }
        Console.WriteLine("PASS web preview addresses, redirects and size limits");
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("Fixture", Now.Offset, "Fixture", "Fixture");
    }

    private static async Task TestLocalTime(Presence draft)
    {
        var clock = new TestClock(new(2027, 3, 27, 23, 59, 57, TimeSpan.FromMinutes(345)));
        var shared = draft with { Clock = ClockMode.LocalTime, Start = "unused", Minutes = "0" };
        var preview = shared.Compose(clock.Now);
        Require(preview.End == null && clock.Now - preview.Start == clock.Now.TimeOfDay, "local clock uses wall time including fractional offsets");
        Require((shared with { Type = ActivityType.Competing }).TimerConflict(), "Competing excludes local time");
        await using var peer = new DiscordPeer();
        await using var session = new Session(peer.Options, clock);
        var apply = session.ApplyAsync(shared);
        await peer.Ready(shared.ApplicationId);
        var initial = await peer.Activity();
        await apply;
        CheckClock(initial);
        var library = new Library { Current = shared with { Details = "Private edit", Clock = ClockMode.None } };
        clock.Now = clock.Now.AddSeconds(2);
        Require(!session.LocalTimeRefreshDue, "no per-second RPC");
        await session.RefreshLocalTimeAsync();
        clock.Now = clock.Now.AddSeconds(1);
        Require(session.LocalTimeRefreshDue, "new day refreshes published clock");
        var rollover = session.RefreshLocalTimeAsync();
        var midnight = await peer.Activity();
        await rollover;
        CheckClock(midnight);
        Require(!session.LocalTimeRefreshDue && session.Started == clock.Now, "clock resets at midnight");
        Require(midnight.GetProperty("details").GetString() == shared.Details && library.Current.Details != shared.Details,
            "automatic refresh sends only the published activity");
        clock.Now = clock.Now.AddHours(2).ToOffset(clock.Now.Offset.Add(TimeSpan.FromHours(1)));
        Require(session.LocalTimeRefreshDue, "offset change requires a correction");
        var rejected = session.RefreshLocalTimeAsync();
        await peer.Activity(true);
        await Refuses<DiscordRpcException>(() => rejected, "failed clock correction");
        Require(session.LocalTimeRefreshDue, "rejected correction can retry");
        var retry = session.RefreshLocalTimeAsync();
        var corrected = await peer.Activity();
        await retry;
        CheckClock(corrected);
        Require(!session.LocalTimeRefreshDue, "clock corrected after time zone change");
        clock.Now = clock.Now.AddDays(2);
        var wake = session.RefreshLocalTimeAsync();
        var clear = session.StopAsync();
        CheckClock(await peer.Activity());
        await wake;
        Require((await peer.Activity()).ValueKind is JsonValueKind.Null or JsonValueKind.Undefined, "clear follows clock refresh");
        await clear;
        clock.Now = clock.Now.AddDays(1);
        await session.RefreshLocalTimeAsync();
        Require(!session.LocalTimeRefreshDue && session.Published == null, "clock never revives cleared activity");
        Console.WriteLine("PASS local clock, midnight, offset correction, private edits and queued clear");

        void CheckClock(JsonElement activity)
        {
            var stamp = activity.GetProperty("timestamps");
            Require(stamp.GetProperty("start").GetInt64() == (clock.Now - clock.Now.TimeOfDay).ToUnixTimeSeconds()
                && !stamp.TryGetProperty("end", out _), "Discord receives the local clock as elapsed time");
        }
    }

    private static async Task TestWithdrawBeforeReady(Presence draft)
    {
        foreach (bool restore in new[] { false, true })
        {
            await using var peer = new DiscordPeer();
            await using var session = new Session(peer.Options);
            var publish = session.ApplyAsync(draft, waitForDiscord: restore);
            await peer.Handshake(draft.ApplicationId);
            await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
            await Refuses<OperationCanceledException>(() => publish, "withdrew draft before READY");
            Require(await peer.ClosedWithoutSending() && session.Published == null && session.Pending == null,
                "withdrawn draft never sent");
        }
    }

    private static async Task TestPendingClear(Presence draft)
    {
        await using var peer = new DiscordPeer();
        await using var session = new Session(peer.Options);
        var original = draft with { Clock = ClockMode.Countdown, Minutes = "1" };
        var library = new Library { Current = original, AutoApply = true };
        var apply = session.ApplyAsync(original);
        Require(!library.CanRemove(session), "protect pending publication");
        await Task.Delay(100);
        var ready = DateTimeOffset.UtcNow;
        await peer.Ready(draft.ApplicationId);
        var payload = await peer.Activity();
        await apply;
        Require(session.Started >= ready && payload.GetProperty("timestamps").GetProperty("end").GetInt64()
            >= ready.AddMinutes(1).ToUnixTimeSeconds(), "countdown starts after READY");
        var start = session.Started;
        library.Remember(session.Published);
        library.Current = original with { Profile = "Renamed", Details = "Private edit" };
        Require(!library.CanRemove(session) && library.Resume?.Details == original.Details &&
            session.TimerOrigin(library.Current) == start, "renaming keeps identity and timer without publishing");
        var changes = session.ApplyAsync(library.Current);
        library.Remember(null);
        var clear = session.StopAsync();
        Require(!clear.IsCompleted, "clear waits on pending update");
        var update = await peer.Activity();
        await changes;
        Require(payload.GetProperty("timestamps").GetRawText() == update.GetProperty("timestamps").GetRawText(),
            "rename preserves published clock");
        Require((await peer.Activity()).ValueKind is JsonValueKind.Null or JsonValueKind.Undefined, "queued clear is last");
        await clear;
        Require(library.CanRemove(session) && !session.Live && session.Published == null && library.Resume == null,
            "clear after pending update leaves no activity or resume intent");
    }

    private static async Task TestStorage()
    {
        var dir = Directory.CreateDirectory(Path.Combine("artifacts", "checks", Guid.NewGuid().ToString("N")));
        try
        {
            string path = Path.Combine(dir.FullName, "library.json"), export = Path.Combine(dir.FullName, "export.json");
            var store = new LibraryStore(path);
            var data = store.Load(out var warning);
            var unicode = new Library { Current = new() { Profile = new string('a', 39) + "😀" } };
            unicode.Add(unicode.Current);
            Require(unicode.Current.Profile.IsNormalized() && unicode.Current.Profile == new string('a', 39) + " (2)",
                "duplicate name ends on a text element boundary");
            Require(warning == null && data.Selected == 0 && data.Profiles.Count == 1 && data.Theme == 0, "first run follows Windows");
            data.Add(data.Current);
            Require(data.Selected == 1 && data.Current.Profile == "After hours (2)", "unique duplicate selected");
            data.Current = data.Current with { Details = "Persistent draft", Clock = ClockMode.LocalTime };
            data.Sounds = false;
            data.AutomaticUpdates = false;
            data.StartInTray = true;
            Require(data.LaunchHidden(true, false) && !data.LaunchHidden(false, false) && !data.LaunchHidden(true, true),
                "start hidden only when the tray is available and the library loaded");
            data.Remember(data.Current);
            Require(data.Resume == null, "resume requires opt-in");
            data.AutoApply = true;
            data.Remember(data.Current);
            data.Current = data.Current with { Details = "Private edit" };
            store.Save(data);
            var roundTrip = store.Load(out warning);
            Require(roundTrip.Current == data.Current && !roundTrip.Sounds && roundTrip.StartInTray, "settings and selected draft restored");
            Require(!roundTrip.AutomaticUpdates, "update opt-out persists");
            Require(roundTrip.Resume?.Details == "Persistent draft", "resume excludes private edits");
            Require(roundTrip.Resume?.Clock == ClockMode.LocalTime && roundTrip.WebPreviews && !roundTrip.InstallChoiceMade,
                "local time round trips and existing profiles get preview and setup defaults");
            var imports = new Library { InstallChoiceMade = true };
            imports.Add(new Presence { Small = "https://example.org/icon.gif" }, imported: true);
            Require(!imports.CanPreview, "imported links need approval");
            imports.Add(imports.Current);
            Require(!imports.CanPreview, "duplicating blocked imports cannot grant approval");
            imports.WebPreviews = false;
            store.Save(imports);
            var reloaded = store.Load(out _);
            Require(reloaded.InstallChoiceMade && !reloaded.WebPreviews, "installation choice and web preview setting survive restart");
            reloaded.WebPreviews = true;
            Require(!reloaded.CanPreview, "global toggle cannot grant import approval");
            reloaded.BlockedPreviews.Remove(reloaded.Current.ProfileId);
            Require(reloaded.CanPreview, "approved profile loads links");
            reloaded.Remove();
            Require(!reloaded.CanPreview, "approval does not transfer between profiles");
            File.WriteAllText(path, """{"Profiles":[{"Profile":"Old","Small":"https://example.org/a.gif"},{"Profile":"Keys","Large":"badge"},{"Profile":"Imported","Large":"https://example.org/b.gif"}]}""");
            var old = store.Load(out warning);
            Require(warning == null && old.BlockedPreviews.Count == 2 && !old.CanPreview, "1.0 links without provenance stay blocked");
            old.BlockedPreviews.Remove(old.Current.ProfileId);
            store.Save(old);
            var migrated = store.Load(out warning);
            Require(migrated.CanPreview && migrated.BlockedPreviews.SetEquals([migrated.Profiles[2].ProfileId]),
                "approved 1.0 profiles stay approved without exposing other profiles");
            store.Save(data);
            roundTrip.Remember(null);
            Require(roundTrip.Resume == null, "clear removes resume data");
            if (OperatingSystem.IsWindows())
            {
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    try { store.Save(roundTrip); throw new Exception("Saved over a locked file."); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { count++; }
                }
                Require(store.ResumeAtRisk(roundTrip), "failed clear still warns of possible automatic sharing");
                store.Save(roundTrip);
                Require(!store.ResumeAtRisk(roundTrip) && store.Load(out _).Resume == null, "retry removes saved activity");
            }
            LibraryStore.Export(export, data.Current);
            Require(LibraryStore.Import(export) == data.Current, "profile export round trip");
            data.Resume = data.Current with { ProfileId = Guid.NewGuid() };
            store.Save(data);
            var stale = store.Load(out warning);
            Require(warning != null && stale.Resume == null && stale.Current == data.Current,
                "mismatched explicit IDs keep the draft but cannot resume by name");
            File.WriteAllText(path, """{"Profiles":[{"Profile":"Legacy"}],"AutoApply":true,"Resume":{"Profile":"Legacy","State":"Old"}}""");
            var legacy = store.Load(out warning);
            Require(warning == null && legacy.Current.ProfileId == legacy.Resume?.ProfileId && legacy.Resume?.State == "Old",
                "unique legacy pair migrates");
            File.WriteAllText(path, """{"Profiles":[{"Profile":"A"},{"Profile":"A"}],"AutoApply":true,"Resume":{"Profile":"A"}}""");
            var ambiguous = store.Load(out warning);
            Require(warning != null && ambiguous.Resume == null && ambiguous.Profiles.Count == 2, "ambiguous legacy pair stays private");
            data.Remove();
            data.Remove();
            Require(data.Profiles.Count == 1 && data.Selected == 0 && data.Current.Name == "", "last profile yields empty draft");
            foreach (var invalid in new[] { "{", "null", """{"Profiles":[null]}""", """{"Selected":99}""", """{"Profiles":[]}""",
                """{"Profiles":[{"Name":null}]}""", """{"Profiles":[{}],"Theme":9}""",
                """{"AutoApply":true,"Resume":{"Profile":"After hours"}}""" })
            {
                File.WriteAllText(path, invalid);
                var reset = store.Load(out warning);
                Require(warning != null && reset.Selected == 0 && reset.Profiles.Count == 1 &&
                    dir.GetFiles("*.unreadable-*").Any(f => File.ReadAllText(f.FullName) == invalid), "invalid library preserved");
            }
            File.WriteAllText(export, "{}");
            await Refuses<InvalidDataException>(() => Task.Run(() => LibraryStore.Import(export)), "non-profile JSON");
            var blocked = new LibraryStore(Path.Combine(export, "file.json"));
            await Refuses<IOException>(() => Task.Run(() => blocked.Save(data)), "unwritable save");
            Require(data.Current.Profile == "My presence", "failed write retains draft");
            Console.WriteLine("PASS profile persistence, export, backup and failed save");
        }
        finally
        {
            foreach (var file in dir.GetFiles()) file.Delete();
            dir.Delete();
        }
    }
}
