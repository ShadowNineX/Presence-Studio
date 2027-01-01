using Microsoft.Win32;
using PresenceStudio.Core;
using System.Reflection;
using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace PresenceStudio;

/// <summary>Package identity, per-user startup and deferred MSIX registration.</summary>
internal static class WindowsRelease
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "Presence Studio";
    private const string StartupId = "PresenceStudioStartup";
    private static readonly Assembly Assembly = typeof(App).Assembly;
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(30) };

    internal static InstalledApp? Installed { get; } = ReadIdentity();
    internal static Version Version => Installed?.Version ?? Assembly.GetName().Version!;

    [DllImport("kernel32")]
    private static extern int GetCurrentPackageFullName(ref uint length, nint buffer);

    private static InstalledApp? ReadIdentity()
    {
        uint length = 0;
        if (GetCurrentPackageFullName(ref length, 0) != 122) return null; // No package name buffer required.
        var id = Package.Current.Id;
        var v = id.Version;
        return new(id.Name, id.Publisher, new(v.Major, v.Minor, v.Build, v.Revision));
    }

    internal static async Task<bool> StartsAtLoginAsync()
    {
        if (Installed != null)
            return (await StartupTask.GetAsync(StartupId)).State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) is string;
    }

    internal static async Task SetStartupAsync(bool start)
    {
        if (Installed != null)
        {
            var task = await StartupTask.GetAsync(StartupId);
            if (start) await task.RequestEnableAsync();
            else task.Disable();
            if ((task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy) != start)
                throw new InvalidOperationException("Check Startup Apps in Windows Settings.");
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (start) key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(AppName, false);
    }

    internal static async Task<Version?> StageLatestAsync(IProgress<string> progress, CancellationToken token)
    {
        var current = Installed ?? throw new InvalidOperationException("Install the MSIX edition to update.");
        var repository = Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "ReleaseRepository").Value!;
        var updates = new GitHubUpdates(Http, repository);
        using var check = CancellationTokenSource.CreateLinkedTokenSource(token);
        check.CancelAfter(TimeSpan.FromSeconds(30));
        var release = await updates.LatestAsync(current.Version, check.Token);
        if (release == null) return null;

        var version = release.Version.ToString(3);
        var percent = new Progress<int>(value => progress.Report($"Downloading {version} · {value}%"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var path = Path.Combine(Windows.Storage.ApplicationData.Current.TemporaryFolder.Path, $"Studio-{Guid.NewGuid():N}.msix");
        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
                128 * 1024, FileOptions.Asynchronous))
            {
                await updates.DownloadAsync(release, file, percent, timeout.Token);
                await file.FlushAsync(timeout.Token);
                file.Position = 0;
                GitHubUpdates.ValidatePackage(file, current, release.Version);
            }
            timeout.Token.ThrowIfCancellationRequested();
            progress.Report($"Preparing {version} for the next launch…");
            var manager = new PackageManager();
            var options = new AddPackageOptions { DeferRegistrationWhenPackagesAreInUse = true };
            var result = await manager.AddPackageByUriAsync(new Uri(path), options).AsTask(timeout.Token);
            if (result.ExtendedErrorCode is { HResult: < 0 } error) throw error;
            return release.Version;
        }
        finally
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
