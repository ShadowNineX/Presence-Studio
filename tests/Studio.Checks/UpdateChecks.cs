using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PresenceStudio.Core;

internal static class UpdateChecks
{
    private const string Repo = "ShadowNineX/Presence-Studio";
    private const string Asset = "PresenceStudio-win-x64.exe";
    private const string Url = $"https://github.com/{Repo}/releases/download/v1.1.0/{Asset}";
    private const string Api = $"https://api.github.com/repos/{Repo}/releases/latest";
    private const string ContentHost = "https://release-assets.githubusercontent.com/asset";
    private static readonly Version Installed = new(1, 0, 0, 0);
    private static readonly Version Newer = new(1, 1, 0, 0);

    private sealed class Fixture(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls++;
            Checks.Require(request.Method == HttpMethod.Get && request.Headers.UserAgent.Count == 1
                && request.Headers.Authorization == null && request.Content == null, "anonymous update GET");
            return Task.FromResult(respond(request.RequestUri!));
        }
    }

    internal static async Task Run()
    {
        var bytes = Encoding.UTF8.GetBytes("private release fixture");
        var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string Json(string tag = "v1.1.0", bool draft = false, bool prerelease = false, int assets = 1,
            string name = Asset, string url = Url, string? hash = null, long? size = null, string state = "uploaded") =>
            JsonSerializer.Serialize(new
            {
                tag_name = tag, draft, prerelease,
                assets = Enumerable.Repeat(new { name, browser_download_url = url, state,
                    digest = hash ?? digest, size = size ?? bytes.Length }, assets)
            });

        string json = Json(), redirect = ContentHost;
        int code = 200;
        var body = bytes;
        var handler = new Fixture(uri => uri.AbsoluteUri switch
        {
            Api => new((HttpStatusCode)code) { Content = new StringContent(json, Encoding.UTF8, "application/json") },
            Url => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(redirect) } },
            ContentHost => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) },
            _ => throw new Exception("Unexpected outbound request in fixture")
        });
        using var http = new HttpClient(handler);
        var client = new GitHubUpdates(http);
        Task<Release?> Latest() => client.LatestAsync(Installed, default);
        var update = await Latest() ?? throw new Exception("Missing update");
        Checks.Require(update.Version == Newer && update.Download.AbsoluteUri == Url, "new release available");
        using var output = new MemoryStream();
        await client.DownloadAsync(update, output, null, default);
        output.Position = 0;
        Checks.Require(GitHubUpdates.Repository == Repo, "only the official GitHub repository is configured");
        Checks.Require(bytes.SequenceEqual(output.ToArray()) && handler.Calls == 3, "verified package bytes and redirect");

        int requests = handler.Calls;
        json = Json("v1.2.0", url: Url.Replace("v1.1.0", "v1.2.0"));
        var refreshed = await Latest();
        Checks.Require(refreshed?.Version == new Version(1, 2, 0, 0), "newer offer replaces a pending update");
        json = Json("v1.0.0");
        Checks.Require(await Latest() == null && handler.Calls == requests + 2, "withdrawn update clears without downloading");

        foreach (var tag in new[] { "v1.0.0", "v0.9.9" })
        {
            json = Json(tag);
            if (tag == "v0.9.9") await Refuse(() => Latest(), "pre-1.0 tag");
            else Checks.Require(await Latest() == null, "equal version skipped");
        }
        json = Json();
        Checks.Require(await client.LatestAsync(new(2, 0, 0, 0), default) == null, "older version skipped");
        foreach (var invalid in new[]
        {
            Json("1.1.0"), Json("v1.1.0-preview"), Json("v1.01.0"), Json("v1.1.0.0"), Json("v1.65536.0"),
            Json(draft: true), Json(prerelease: true), Json(assets: 0), Json(assets: 2), Json(name: "Other.exe"),
            Json(url: "https://example.org/other.exe"), Json(url: Url.Replace(Repo, "other/studio")), Json(hash: "sha256:bad"), Json(size: 0),
            Json(size: 600_000_000), Json(state: "open")
        })
        {
            json = invalid;
            await Refuse(() => Latest(), "unusable release");
        }
        code = 404;
        await Refuse<HttpRequestException>(() => Latest(), "missing release");
        code = 200;
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await Refuse<OperationCanceledException>(() => client.LatestAsync(Installed, canceled.Token), "canceled check");
        }
        Task Download() => client.DownloadAsync(update, Stream.Null, null, default);
        foreach (var host in new[] { "https://example.org/asset", "http://release-assets.githubusercontent.com/asset",
            "https://release-assets.githubusercontent.com:9443/asset" })
        {
            redirect = host;
            await Refuse(Download, "unexpected download host");
        }
        redirect = ContentHost;
        body = bytes[..^1];
        await Refuse(Download, "truncated download");
        body = bytes.ToArray();
        body[0] ^= 1;
        await Refuse(Download, "digest mismatch");
        await Refuse(() =>
        {
            GitHubUpdates.ValidateExecutable(Environment.ProcessPath!, Newer);
            return Task.CompletedTask;
        }, "unrelated executable");
        Console.WriteLine("PASS GitHub-only release, hash, download host and EXE checks (offline)");
    }
    private static Task Refuse(Func<Task> action, string reason) => Refuse<InvalidDataException>(action, reason);
    private static async Task Refuse<T>(Func<Task> action, string reason) where T : Exception
    {
        try { await action(); }
        catch (T) { Checks.Require(true, reason); return; }
        throw new Exception("Accepted " + reason);
    }
}
