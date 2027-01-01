using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using PresenceStudio.Core;
using System.Net;

namespace PresenceStudio;

public sealed partial class MainPage
{
    private Task? updateTask;
    private CancellationTokenSource? scheduledCheck;
    private Release? available;
    private (Release Release, string Folder)? prepared;

    private void DiscardPrepared()
    {
        if (prepared is not { } package) return;
        prepared = null;
        PortableUpdateWorker.DiscardStagingDirectory(package.Folder);
    }

    private async Task ApplyOnQuitAsync()
    {
        if (prepared is not { } package) return;
        try
        {
            if (!UserInstall.Installed || !Data.AutomaticUpdates || package.Release != available) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await PortableUpdateWorker.StartAsync(package.Folder, package.Release.Digest, timeout.Token, onQuit: true);
            prepared = null;
        }
        catch (Exception ex)
        {
            UpdateFailure.Record(package.Release.Digest, "Windows couldn’t start the update helper. The current version is unchanged.");
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally { DiscardPrepared(); }
    }
    private string updateStatus = PortableUpdateWorker.Recovered
        ? "The update didn’t start. Your previous version was restored."
        : "Updates come only from ShadowNineX/Presence-Studio on GitHub.";
    private event Action? UpdateChanged;

    private async Task WatchReleasesAsync(CancellationToken token)
    {
        if (!WindowsRelease.Portable) return;
        var failure = UpdateFailure.Read();
        if (failure != null)
        {
            updateStatus = failure.Value.Message + " Check for updates to retry.";
            UpdateIndicator.Visibility = Visibility.Visible;
            ToolTipService.SetToolTip(UpdateIndicator, updateStatus);
            if (!Notice.IsOpen && !Data.StartInTray && !Data.AutoApply) Warn(updateStatus);
        }
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), token);
            while (!token.IsCancellationRequested)
            {
                if (Data.AutomaticUpdates && !readOnly) await UpdateAsync(automatic: true);
                await Task.Delay(TimeSpan.FromHours(6), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private Task UpdateAsync(bool automatic)
    {
        if (quitting || updateTask is { IsCompleted: false }) return Task.CompletedTask;
        // A scheduled check must never restart the app or interrupt a live presence.
        var requested = automatic ? null : available;
        updateTask = CheckOrInstallAsync(automatic, requested);
        UpdateChanged?.Invoke();
        return updateTask;
    }

    private async Task CheckOrInstallAsync(bool automatic, Release? requested)
    {
        using var check = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        if (automatic) scheduledCheck = check;
        updateStatus = "Checking GitHub Releases…";
        string? staged = null;
        bool finished = false;
        try
        {
            // Revalidate the release before downloading. If it changed, let the user
            // review the new version before committing to a restart.
            available = await WindowsRelease.LatestAsync(check.Token);
            check.Token.ThrowIfCancellationRequested();
            if (prepared?.Release != available) DiscardPrepared();
            if (available == null) { updateStatus = "You’re up to date."; return; }
            var version = available.Version.ToString(3);
            if (requested != available && UpdateFailure.Read() is { } failure &&
                failure.Digest.Equals(available.Digest, StringComparison.OrdinalIgnoreCase))
            {
                DiscardPrepared();
                updateStatus = failure.Message + $" Automatic retries for {version} are paused. Choose Update to retry.";
                return;
            }
            bool onQuit = requested == null && UserInstall.Installed && Data.AutomaticUpdates;
            if (!onQuit && requested != available)
            {
                updateStatus = $"Version {version} is available. Restarting ends your current Discord connection.";
                return;
            }

            var progress = new Progress<int>(percent =>
            {
                if (finished || quitting) return;
                updateStatus = $"Downloading {version} · {percent}%";
                UpdateChanged?.Invoke();
            });
            if (prepared is { } ready)
            {
                staged = ready.Folder;
                prepared = null;
            }
            else staged = await WindowsRelease.DownloadAsync(available, progress, check.Token);
            check.Token.ThrowIfCancellationRequested();
            if (onQuit)
            {
                if (!Data.AutomaticUpdates) { updateStatus = "Automatic updates are off."; return; }
                prepared = (available, staged);
                staged = null;
                updateStatus = $"Version {version} is ready. Choose Quit to install it without reopening the app.";
                return;
            }
            updateStatus = "Preparing to restart…";
            UpdateChanged?.Invoke();
            await Host.RestartForUpdateAsync(staged, available.Digest, check.Token);
            staged = null; // The worker owns the directory now.
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested) { updateStatus = "Update canceled."; }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            available = null;
            DiscardPrepared();
            updateStatus = "No public release found. Try again later.";
        }
        catch (Exception ex)
        {
            updateStatus = ex switch
            {
                InvalidDataException or System.Text.Json.JsonException or BadImageFormatException =>
                    "Couldn’t verify this release. The current version is unchanged.",
                HttpRequestException or OperationCanceledException => "Couldn’t reach GitHub. Check your connection and try again.",
                _ => "Couldn’t update. Save your profile and check that the app’s folder is writable."
            };
        }
        finally
        {
            finished = true;
            if (staged != null) PortableUpdateWorker.DiscardStagingDirectory(staged);
            scheduledCheck = null;
            if (!quitting)
            {
                UpdateIndicator.Visibility = Visible(available != null || PortableUpdateWorker.Recovered);
                DispatcherQueue.TryEnqueue(() => UpdateChanged?.Invoke());
            }
        }
    }

    private Action AddUpdateControls(StackPanel panel)
    {
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8 };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var button = new Button();
        button.Click += async (_, _) => await UpdateAsync(automatic: false);
        panel.Children.Add(button);
        panel.Children.Add(status);
        void Render()
        {
            status.Text = updateStatus;
            button.Content = available == null ? "Check for updates" : $"Update to {available.Version.ToString(3)} and restart";
            button.IsEnabled = updateTask is not { IsCompleted: false };
        }
        Render();
        UpdateChanged += Render;
        return () => UpdateChanged -= Render;
    }
}
