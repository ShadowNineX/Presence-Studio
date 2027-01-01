using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using System.Net;

namespace PresenceStudio;

public sealed partial class MainPage
{
    private Task? updateTask;
    private CancellationTokenSource? scheduledCheck;
    private bool restartPending;
    private string updateStatus = "Checks GitHub Releases and prepares signed updates for the next launch.";
    private event Action? UpdateChanged;

    private async Task WatchReleasesAsync(CancellationToken token)
    {
        if (WindowsRelease.Installed == null) return;
        try
        {
            // Keep the first render and a Discord reconnect independent of GitHub.
            await Task.Delay(TimeSpan.FromSeconds(20), token);
            while (!token.IsCancellationRequested && !restartPending)
            {
                if (Data.AutomaticUpdates && !readOnly) await CheckForUpdatesAsync(automatic: true);
                await Task.Delay(TimeSpan.FromHours(6), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private Task CheckForUpdatesAsync(bool automatic)
    {
        if (quitting || restartPending || updateTask is { IsCompleted: false }) return Task.CompletedTask;
        updateTask = CheckReleaseAsync(automatic);
        UpdateChanged?.Invoke();
        return updateTask;
    }

    private async Task CheckReleaseAsync(bool automatic)
    {
        using var check = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        if (automatic) scheduledCheck = check;
        updateStatus = "Checking GitHub Releases…";
        bool finished = false;
        var progress = new Progress<string>(message =>
        {
            if (finished || quitting) return;
            updateStatus = message;
            UpdateChanged?.Invoke();
        });
        try
        {
            var next = await WindowsRelease.StageLatestAsync(progress, check.Token);
            restartPending = next != null;
            updateStatus = next == null ? "You’re up to date." :
                $"{next.ToString(3)} is ready. Quit Presence Studio and reopen it to finish updating.";
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested) { updateStatus = "Update check canceled."; }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            updateStatus = "No public release found. Try again later.";
        }
        catch (Exception ex)
        {
            updateStatus = ex switch
            {
                InvalidDataException or System.Text.Json.JsonException or System.Xml.XmlException =>
                    "Couldn’t verify this release. The current version is unchanged.",
                HttpRequestException or OperationCanceledException => "Couldn’t reach GitHub. Check your connection and try again.",
                _ => $"Windows couldn’t prepare the update (0x{ex.HResult:X8}). Check the package signature and try again."
            };
        }
        finally
        {
            finished = true;
            scheduledCheck = null;
            DispatcherQueue.TryEnqueue(() => UpdateChanged?.Invoke());
        }
    }

    private Action AddUpdateControls(StackPanel panel)
    {
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8 };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var button = new Button { Content = "Check for updates" };
        button.Click += async (_, _) => await CheckForUpdatesAsync(automatic: false);
        panel.Children.Add(button);
        panel.Children.Add(status);
        void Render()
        {
            status.Text = updateStatus;
            button.IsEnabled = !restartPending && updateTask is not { IsCompleted: false };
        }
        Render();
        UpdateChanged += Render;
        return () => UpdateChanged -= Render;
    }
}
