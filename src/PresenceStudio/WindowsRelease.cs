using Microsoft.Win32;
using PresenceStudio.Core;
using System.Reflection;

namespace PresenceStudio;

internal static class WindowsRelease
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "Presence Studio";
    private static readonly Assembly Assembly = typeof(App).Assembly;
    private static readonly GitHubUpdates Releases = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(30) });

    internal static Version Version => Assembly.GetName().Version!;
    internal static bool Portable { get; } = Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Any(a => a is { Key: "StudioDistribution", Value: "Portable" });

    internal static bool StartsAtLogin()
    {
        if (App.Isolated) return false;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) is string value &&
            value.Equals($"\"{Environment.ProcessPath}\"", StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetStartup(bool start)
    {
        if (App.Isolated) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (start) key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(AppName, false);
    }

    internal static bool MoveStartup(string source, string? destination)
    {
        if (App.Isolated) return false;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(AppName) is not string command ||
            !command.Equals($"\"{source}\"", StringComparison.OrdinalIgnoreCase)) return false;
        if (destination == null) key.DeleteValue(AppName, false);
        else key.SetValue(AppName, $"\"{destination}\"");
        return true;
    }

    internal static string? MoveExistingStartup(string source, string destination)
    {
        if (App.Isolated) return null;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        var previous = StartupEntry.PreviousCopy(key?.GetValue(AppName) as string, source, path =>
        {
            if (new DriveInfo(path[..3]).DriveType != DriveType.Fixed) return false;
            if (!File.Exists(path)) return Path.GetFileName(path) is "PresenceStudio-win-x64.exe" or "PresenceStudio.exe";
            return System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductName == AppName;
        });
        if (previous == null || destination.Equals(previous, StringComparison.OrdinalIgnoreCase)) return null;
        return MoveStartup(previous, destination) ? previous : null;
    }

    internal static async Task<Release?> LatestAsync(CancellationToken token)
    {
        if (!Portable) return null;
        using var check = CancellationTokenSource.CreateLinkedTokenSource(token);
        check.CancelAfter(TimeSpan.FromSeconds(30));
        return await Releases.LatestAsync(Version, check.Token);
    }

    internal static async Task<string> DownloadAsync(Release release, IProgress<int> progress, CancellationToken token)
    {
        if (!Portable || Environment.ProcessPath is not { } path || release.Version <= Version)
            throw new InvalidOperationException("Updates require a newer portable release.");
        GitHubUpdates.ValidateExecutable(path, Version);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var directory = PortableUpdateWorker.CreateStagingDirectory(path);
        try
        {
            string target = Path.Combine(directory, PortableUpdateWorker.PackageFileName);
            await using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                128 * 1024, FileOptions.Asynchronous))
                await Releases.DownloadAsync(release, file, progress, timeout.Token);
            GitHubUpdates.ValidateExecutable(target, release.Version);
            return directory;
        }
        catch
        {
            PortableUpdateWorker.DiscardStagingDirectory(directory);
            throw;
        }
    }
}
