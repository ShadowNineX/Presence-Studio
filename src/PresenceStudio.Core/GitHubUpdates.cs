using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PresenceStudio.Core;

public sealed record InstalledApp(string Name, string Publisher, Version Version);
public sealed record Release(Version Version, Uri Download, long Size, string Digest);

/// <summary>Reads one stable x64 asset. The caller supplies an HTTP client with redirects disabled.</summary>
public sealed class GitHubUpdates
{
    private const string Asset = "PresenceStudio-win-x64.msix";
    private const long MaximumBytes = 512L * 1024 * 1024;
    private readonly HttpClient http;
    private readonly string repository;

    public GitHubUpdates(HttpClient http, string repository)
    {
        if (!Regex.IsMatch(repository, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_][A-Za-z0-9._-]{0,99}\z"))
            throw new ArgumentException("Expected a GitHub owner and repository.");
        this.repository = repository;
        this.http = http;
    }

    private static HttpRequestMessage Get(Uri uri)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("PresenceStudio-Updates/1.0");
        return request;
    }

    public async Task<Release?> LatestAsync(Version installed, CancellationToken token)
    {
        using var request = Get(new Uri($"https://api.github.com/repos/{repository}/releases/latest"));
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(1024 * 1024, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        var release = document.RootElement;
        string? tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()
            || tag is not ['v', ..] || !Version.TryParse(tag[1..], out var parsed) || parsed.Build < 0
            || parsed.Major is < 1 or > 65535 || parsed.Minor > 65535 || parsed.Build > 65535 || tag != "v" + parsed.ToString(3))
            throw new InvalidDataException("Expected a stable version tag.");
        var version = new Version(parsed.Major, parsed.Minor, parsed.Build, 0);
        if (version <= installed) return null;

        var assets = release.GetProperty("assets").EnumerateArray()
            .Where(item => item.GetProperty("name").GetString() == Asset).Take(2).ToArray();
        if (assets.Length != 1) throw new InvalidDataException("Expected one Windows x64 package.");
        var asset = assets[0];
        string url = $"https://github.com/{repository}/releases/download/{tag}/{Asset}";
        long size = asset.GetProperty("size").GetInt64();
        string? digest = asset.GetProperty("digest").GetString();
        if (asset.GetProperty("state").GetString() != "uploaded" || asset.GetProperty("browser_download_url").GetString() != url
            || size is <= 0 or > MaximumBytes || digest == null || !Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z"))
            throw new InvalidDataException("Incomplete or unexpected GitHub asset.");
        return new(version, new Uri(url), size, digest[7..]);
    }

    private async Task<HttpResponseMessage> OpenAsync(Release release, CancellationToken token)
    {
        var expected = $"https://github.com/{repository}/releases/download/v{release.Version.ToString(3)}/{Asset}";
        if (release.Download.OriginalString != expected || release.Size is <= 0 or > MaximumBytes)
            throw new InvalidDataException("Unexpected release URL or size.");
        using var request = Get(release.Download);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect)) return response;
        using (response)
        {
            var next = response.Headers.Location;
            if (next is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 }
                || next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("Unexpected GitHub download host.");
            using var redirected = Get(next);
            return await http.SendAsync(redirected, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }
    }

    public async Task DownloadAsync(Release release, Stream output, IProgress<int>? progress, CancellationToken token)
    {
        using var response = await OpenAsync(release, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("GitHub download failed.");
        if (response.Content.Headers.ContentLength is long length && length != release.Size)
            throw new InvalidDataException("Incorrect download length.");
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long received = 0;
        int previous = -1;
        while (await source.ReadAsync(buffer, token).ConfigureAwait(false) is int read and > 0)
        {
            received += read;
            if (received > release.Size) throw new InvalidDataException("Download was too large.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            int percent = (int)(100 * received / release.Size);
            if (percent != previous) progress?.Report(previous = percent);
        }
        if (received != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Release size or SHA-256 mismatch.");
    }

    // Windows validates the package signature and trust chain during deployment.
    public static void ValidatePackage(Stream input, InstalledApp current, Version advertised)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, true);
        var manifests = archive.Entries.Where(x => x.FullName.Equals("AppxManifest.xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (manifests is not [{ Length: > 0 and <= 1024 * 1024 } manifest] || archive.GetEntry("AppxSignature.p7x") is not { Length: > 0 })
            throw new InvalidDataException("Missing package signature or manifest.");
        using var stream = manifest.Open();
        using var reader = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 1024 * 1024 });
        XNamespace ns = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        var root = XElement.Load(reader);
        var identities = root.Elements(ns + "Identity").ToArray();
        if (root.Name != ns + "Package" || identities is not [var id] || advertised <= current.Version
            || (string?)id.Attribute("Name") != current.Name || (string?)id.Attribute("Publisher") != current.Publisher
            || (string?)id.Attribute("ProcessorArchitecture") != "x64" || (string?)id.Attribute("Version") != advertised.ToString(4))
            throw new InvalidDataException("The update does not match the installed app.");
    }
}
