using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PresenceStudio.Core;

internal static class UpdateChecks
{
    private const string Repo = "example/studio";
    private const string Asset = "PresenceStudio-win-x64.msix";
    private const string Url = $"https://github.com/{Repo}/releases/download/v1.1.0/{Asset}";
    private const string Api = $"https://api.github.com/repos/{Repo}/releases/latest";
    private const string ContentHost = "https://release-assets.githubusercontent.com/asset";
    private static readonly InstalledApp Installed = new("Studio.Test", "CN=Example", new(1, 0, 0, 0));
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

    private static byte[] Package(string name = "Studio.Test", string publisher = "CN=Example",
        string arch = "x64", string version = "1.1.0.0", bool signatureEntry = true, bool duplicate = false)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("AppxManifest.xml").Open()))
                writer.Write($"""
                    <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
                      <Identity Name="{name}" Publisher="{publisher}" ProcessorArchitecture="{arch}" Version="{version}"/>
                    </Package>
                    """);
            if (duplicate) zip.CreateEntry("appxmanifest.XML");
            // Only exercise the structural check. Actual signature verification belongs to Windows.
            if (signatureEntry)
            {
                using var entry = zip.CreateEntry("AppxSignature.p7x").Open();
                entry.WriteByte(0);
            }
        }
        return buffer.ToArray();
    }

    internal static async Task Run()
    {
        var bytes = Package();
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
        var client = new GitHubUpdates(http, Repo);
        Task<Release?> Latest() => client.LatestAsync(Installed.Version, default);
        var update = await Latest() ?? throw new Exception("Missing update");
        Checks.Require(update.Version == Newer && update.Download.AbsoluteUri == Url, "new release available");
        using var output = new MemoryStream();
        await client.DownloadAsync(update, output, null, default);
        output.Position = 0;
        GitHubUpdates.ValidatePackage(output, Installed, update.Version);
        Checks.Require(bytes.SequenceEqual(output.ToArray()) && handler.Calls == 3, "verified package bytes and redirect");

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
            Json(draft: true), Json(prerelease: true), Json(assets: 0), Json(assets: 2), Json(name: "Other.msix"),
            Json(url: "https://example.org/other.msix"), Json(hash: "sha256:bad"), Json(size: 0),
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
            await Refuse<OperationCanceledException>(() => client.LatestAsync(Installed.Version, canceled.Token), "canceled check");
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
        foreach (var invalid in new[] { Package(name: "Other"), Package(publisher: "CN=Other"), Package(arch: "arm64"),
            Package(version: "1.0.1.0"), Package(signatureEntry: false), Package(duplicate: true) })
        {
            using var stream = new MemoryStream(invalid);
            await Refuse(() => { GitHubUpdates.ValidatePackage(stream, Installed, Newer); return Task.CompletedTask; }, "package mismatch");
        }
        Console.WriteLine("PASS GitHub release, asset and MSIX identity fixtures (no network or installation)");
    }

    private static Task Refuse(Func<Task> action, string reason) => Refuse<InvalidDataException>(action, reason);
    private static async Task Refuse<T>(Func<Task> action, string reason) where T : Exception
    {
        try { await action(); }
        catch (T) { Checks.Require(true, reason); return; }
        throw new Exception("Accepted " + reason);
    }
}
