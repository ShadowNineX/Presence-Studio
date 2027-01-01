using System.Net;
using System.Net.Sockets;

namespace PresenceStudio.Core;

/// <summary>Anonymous, bounded requests for the two image fields only.</summary>
public sealed class WebArtwork(HttpClient client)
{
    public const int Limit = 20 * 1024 * 1024;
    public static WebArtwork Shared { get; } = new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = ConnectAsync,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }));

    public static Uri? Source(string value)
    {
        var link = value.Trim();
        return link.Length <= 1024 && !link.Any(char.IsWhiteSpace) &&
            Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
            uri.UserInfo.Length == 0 && uri.IsDefaultPort && !uri.IsLoopback &&
            uri.HostNameType == UriHostNameType.Dns && uri.IdnHost.Contains('.') ? uri : null;
    }

    private static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6) return (bytes[0] & 0xe0) == 0x20;
        return bytes is not ([0 or 10 or 127 or >= 224, ..] or [169, 254, ..] or [192, 168, ..]
            or [172, >= 16 and <= 31, ..] or [100, >= 64 and <= 127, ..] or [198, 18 or 19, ..]);
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token).ConfigureAwait(false);
        var allowed = addresses.Where(PublicAddress).ToArray();
        if (allowed.Length == 0) throw new HttpRequestException("Image host is not public.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, endpoint.Port, token).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    public async Task<byte[]> DownloadAsync(Uri uri, CancellationToken token)
    {
        for (int hop = 0; hop <= 4; hop++)
        {
            if (Source(uri.AbsoluteUri) == null) throw new InvalidDataException("Unsupported image address.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("PresenceStudio-Preview/1.0");
            request.Headers.Accept.ParseAdd("image/*");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
            {
                var next = new Uri(uri, location);
                if (!uri.IdnHost.Equals(next.IdnHost, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("This image redirects to a different host. Use its direct link.");
                if (uri.Scheme == "https" && next.Scheme != "https") throw new InvalidDataException("Insecure image redirect.");
                uri = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > Limit or 0) throw new InvalidDataException("Invalid image size.");
            await response.Content.LoadIntoBufferAsync(Limit, token).ConfigureAwait(false);
            return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }
        throw new InvalidDataException("Too many image redirects.");
    }
}
