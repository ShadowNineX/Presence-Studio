using Microsoft.UI.Xaml;
using System.Security.Principal;

namespace PresenceStudio;

public partial class App : Application
{
    internal static readonly string DataPath = Environment.GetEnvironmentVariable("PRESENCE_STUDIO_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Presence Studio");
    internal static bool Quiet => Environment.GetEnvironmentVariable("PRESENCE_STUDIO_SILENT") == "1";
    internal static bool Isolated => Quiet && Environment.GetEnvironmentVariable("PRESENCE_STUDIO_DATA") is not null;

    private MainWindow? window;
    private EventWaitHandle? restore;
    private RegisteredWaitHandle? callback;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (await PortableUpdateWorker.TryHandleLaunchAsync()) return;
        await UserInstall.WaitForHandoffAsync();
        string key = @"Local\PresenceStudio." + WindowsIdentity.GetCurrent().User!.Value;
        // Isolated UI tests must never activate or control the user's running editor.
        if (Isolated)
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(DataPath)).ToUpperInvariant();
            key += ".Test." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)));
        }
        restore = new(false, EventResetMode.AutoReset, key, out bool first);
        if (!first)
        {
            if (UserInstall.RemovalRequested) UserInstall.ExplainRunning();
            else restore.Set();
            restore.Dispose();
            Exit();
            return;
        }
        ElementSoundPlayer.State = ElementSoundPlayerState.Off;
        window = new MainWindow();
        var queue = window.DispatcherQueue;
        callback = ThreadPool.RegisterWaitForSingleObject(restore,
            (_, _) => queue.TryEnqueue(window.Restore), null, Timeout.Infinite, false);
        window.Closed += (_, _) =>
        {
            callback.Unregister(null);
            restore.Dispose();
        };
        window.Start();
        PortableUpdateWorker.ReportReady();
    }
}
