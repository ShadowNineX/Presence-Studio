using DiscordPresenceSharp;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using PresenceStudio.Core;

namespace PresenceStudio;

public sealed partial class MainPage : Page
{
    internal MainWindow Host { get; set; } = null!;
    internal Library Data { get; private set; } = new();
    private readonly LibraryStore store = new(Path.Combine(App.DataPath, "profiles.json"));
    private readonly Session session = new();
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(1) };
    private static readonly ActivityType[] Types = Enum.GetValues<ActivityType>();
    private bool loading = true, busy, clearing, dirty, readOnly, quitting;
    private string? validationError;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? restoring;
    private long retryClockAt;
    private readonly UIElement[] panels;
    private bool stacked;
    private double textScale = 1;
    internal bool Active => session.Published != null || busy || Data.Resume != null;
    internal bool Busy => busy || clearing;
    internal bool NeedsAttention => Notice.IsOpen || dirty;
    internal bool ResumeAtRisk => store.ResumeAtRisk(Data);

    public MainPage()
    {
        InitializeComponent();
        largeArtwork = new(LargePreview, Art, PreviewResult);
        smallArtwork = new(SmallPreview, SmallIcon, PreviewResult);
        panels = [ActivityPanel, ImagesPanel, ButtonsPanel, TimingPanel];
        foreach (var panel in panels)
            panel.Transitions = new TransitionCollection { new EntranceThemeTransition { FromVerticalOffset = 10 } };
        if (PortableUpdateWorker.Probing || UserInstall.RemovalRequested) return;
        try
        {
            Data = store.Load(out var warning);
            if (warning != null) Warn(warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            readOnly = true;
            Warn("Couldn’t open the profile folder. Check permissions, then reopen the app. You can still export edits.");
        }
        LoadProfile();
        Monitor.SizeChanged += (_, _) => PlaceActions();
        Scroller.SizeChanged += (_, _) => PlaceActions();
        saveTimer.Tick += (_, _) => Save();
        pulse.Tick += OnPulse;
        pulse.Start();
        _ = WatchReleasesAsync(lifetime.Token);
    }

    private async void OnPulse(object? sender, object e)
    {
        if (quitting) return;
        // This runs in the tray too. Discord advances the timer on its own
        // between midnight, offset changes and the first tick after sleep.
        if (!busy && !clearing && session.LocalTimeRefreshDue && Environment.TickCount64 >= retryClockAt)
        {
            busy = true;
            RefreshStatus();
            try { await session.RefreshLocalTimeAsync(lifetime.Token); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or OperationCanceledException)
            {
                retryClockAt = Environment.TickCount64 + 30_000;
            }
            finally { busy = false; }
        }
        if (!quitting && Host.AppWindow.IsVisible &&
            (Active || Data.Current.Clock is ClockMode.Elapsed or ClockMode.Countdown or ClockMode.LocalTime))
            RefreshStatus();
    }

    private void LayoutChanged(object sender, SizeChangedEventArgs e)
    {
        if (Monitor == null) return;
        var width = e.NewSize.Width;
        var scale = new Windows.UI.ViewManagement.UISettings().TextScaleFactor;
        textScale = scale;
        stacked = width < 870 * Math.Min(scale, 1.4);
        Banner.Visibility = Visible(e.NewSize.Height >= (stacked ? 680 : 560));
        Left.Width = new GridLength(3, GridUnitType.Star);
        Right.Width = new GridLength(stacked ? 0 : 2, GridUnitType.Star);
        Grid.SetColumn(Monitor, stacked ? 0 : 1);
        Grid.SetRow(Monitor, stacked ? 1 : 0);
        int edge = width < 650 ? 16 : 32;
        Form.Padding = new Thickness(edge, 10, edge, 26);
        Monitor.Margin = new Thickness(stacked ? edge : 0, 6, edge, 26);
        Toolbar.Padding = new Thickness(edge, 10, edge, 16);
        Profiles.MaxWidth = Math.Clamp(width - (width < 640 ? 230 : 400), 170, 300);
        Saved.Visibility = width < 640 ? Visibility.Collapsed : Visibility.Visible;
        bool compact = (stacked ? width : width * .6) - 2 * edge < 405 * scale;
        Tabs.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactTabs.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        PlaceActions();
    }

    private void PlaceActions()
    {
        // Compare the full preview with the space before docking. Measuring
        // only the remaining scroll viewport would keep the dock stuck open.
        var space = Body.RowDefinitions[2].ActualHeight + Body.RowDefinitions[3].ActualHeight;
        var content = Monitor.ActualHeight;
        if (Actions.Visibility == Visibility.Visible)
            content -= Actions.ActualHeight + ShareStatus.ActualHeight + 18 + 6;
        var commands = 18 + 6 + Math.Max(44, 24 * textScale) + 20 * textScale;
        bool dock = stacked || content + commands + Monitor.Margin.Top + 8 > space;
        Dock.Visibility = Visible(dock);
        ShareStatus.Visibility = Actions.Visibility = Visible(!dock);
    }

    private void JumpToPreview(object sender, RoutedEventArgs e)
    {
        FrameworkElement target = Monitor.ActualHeight <= Scroller.ViewportHeight ? Monitor : PreviewType;
        double top = target.TransformToVisual(Workspace).TransformPoint(default).Y;
        Scroller.ChangeView(null, Math.Clamp(top - 16, 0, Scroller.ScrollableHeight), null);
    }

    private void CompactChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || CompactTabs.SelectedIndex < 0) return;
        Tabs.SelectedItem = Tabs.Items[CompactTabs.SelectedIndex];
    }

    private void TabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (loading || sender.SelectedItem == null) return;
        int index = sender.Items.IndexOf(sender.SelectedItem);
        CompactTabs.SelectedIndex = index;
        for (int i = 0; i < panels.Length; i++) panels[i].Visibility = Visible(index == i);
        Scroller.ChangeView(null, 0, null, true);
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void LoadProfile()
    {
        loading = true;
        Profiles.ItemsSource = Data.Profiles.Select(p => new ProfileCaption(p.Profile)).ToList();
        Profiles.SelectedIndex = Data.Selected;
        var p = Data.Current;
        ToolTipService.SetToolTip(Profiles, p.Profile);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Profiles, $"Profile, {p.Profile}");
        EditApplicationId.Text = p.ApplicationId;
        EditName.Text = p.Name;
        EditDetails.Text = p.Details;
        EditState.Text = p.State;
        EditDetailsUrl.Text = p.DetailsUrl;
        EditStateUrl.Text = p.StateUrl;
        EditLarge.Text = p.Large;
        EditLargeText.Text = p.LargeText;
        EditLargeUrl.Text = p.LargeUrl;
        EditSmall.Text = p.Small;
        EditSmallText.Text = p.SmallText;
        EditSmallUrl.Text = p.SmallUrl;
        EditLabel1.Text = p.Label1;
        EditLink1.Text = p.Link1;
        EditLabel2.Text = p.Label2;
        EditLink2.Text = p.Link2;
        EditMinutes.Text = p.Minutes;
        EditStart.Text = p.Start;
        EditEnd.Text = p.End;
        EditSize.Text = p.Size;
        EditCapacity.Text = p.Capacity;
        Kind.SelectedIndex = Array.IndexOf(Types, p.Type);
        Display.SelectedIndex = (int)p.Display;
        Clock.SelectedIndex = (int)p.Clock;
        Links.IsExpanded = p.DetailsUrl != "" || p.StateUrl != "";
        loading = false;
        Saved.Text = readOnly ? "Read only" : dirty ? "Saving…" : "Saved locally";
        RefreshPreview();
    }

    private void Edited(object sender, RoutedEventArgs args)
    {
        if (loading || Kind.SelectedIndex < 0 || Display.SelectedIndex < 0 || Clock.SelectedIndex < 0) return;
        var previous = Data.Current;
        Data.Current = previous with
        {
            ApplicationId = EditApplicationId.Text,
            Name = EditName.Text,
            Details = EditDetails.Text,
            State = EditState.Text,
            DetailsUrl = EditDetailsUrl.Text,
            StateUrl = EditStateUrl.Text,
            Large = EditLarge.Text,
            LargeText = EditLargeText.Text,
            LargeUrl = EditLargeUrl.Text,
            Small = EditSmall.Text,
            SmallText = EditSmallText.Text,
            SmallUrl = EditSmallUrl.Text,
            Label1 = EditLabel1.Text,
            Link1 = EditLink1.Text,
            Label2 = EditLabel2.Text,
            Link2 = EditLink2.Text,
            Minutes = EditMinutes.Text,
            Start = EditStart.Text,
            End = EditEnd.Text,
            Size = EditSize.Text,
            Capacity = EditCapacity.Text,
            Type = Types[Kind.SelectedIndex],
            Display = (StatusDisplayType)Display.SelectedIndex,
            Clock = (ClockMode)Clock.SelectedIndex
        };
        // Once neither original link remains, there is nothing left to approve.
        if (Data.BlockedPreviews.Contains(previous.ProfileId) &&
            WebArtwork.Source(Data.Current.Large) == null && WebArtwork.Source(Data.Current.Small) == null)
            Data.BlockedPreviews.Remove(previous.ProfileId);
        if (validationError != null && validationError == Notice.Message)
        {
            try { Data.Current.Compose(DateTimeOffset.Now); validationError = null; }
            catch (ArgumentException ex) { validationError = ex.Message; }
            Notice.IsOpen = validationError == Notice.Message;
        }
        RefreshPreview();
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        dirty = true;
        Saved.Text = "Saving…";
        saveTimer.Stop();
        saveTimer.Start();
    }

    internal bool Save()
    {
        saveTimer.Stop();
        if (!dirty) return true;
        try
        {
            if (readOnly) throw new IOException("Reopen the app once the profile folder is accessible.");
            store.Save(Data);
            dirty = false;
            Saved.Text = "Saved locally";
            if (Notice.ActionButton != null)
            {
                Notice.ActionButton = null;
                Notice.IsOpen = false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Saved.Text = "Not saved";
            Warn(ResumeAtRisk
                ? "The previous activity is still saved and may be shared on the next launch. Fix folder access and retry saving."
                : $"Couldn’t save. Export this draft or fix the folder and retry. {ex.Message}");
            var retry = new Button { Content = "Retry save" };
            retry.Click += (_, _) => Save();
            Notice.ActionButton = retry;
            if (ResumeAtRisk) Host.Restore();
            return false;
        }
    }

    internal void Warn(string message)
    {
        if (Notice.ActionButton != null && ResumeAtRisk) { Notice.IsOpen = true; return; }
        Notice.ActionButton = null;
        Notice.Message = message;
        Notice.IsOpen = true;
    }

    private static void Line(TextBlock label, string value)
    {
        label.Text = value.Trim();
        label.Visibility = Visible(label.Text.Length > 0);
    }

    private void RefreshPreview()
    {
        var p = Data.Current;
        DatesPanel.Visibility = Visible(p.Clock == ClockMode.Custom);
        DurationPanel.Visibility = Visible(p.Clock == ClockMode.Countdown);
        TimerHint.Text = p.Clock == ClockMode.LocalTime
            ? "Discord’s elapsed timer shows your local 24-hour time. It resets at midnight, even in the tray."
            : "Timers are unavailable for Competing. Clear and reapply to restart a timer.";
        PreviewType.Text = p.Type switch
        {
            ActivityType.Playing => "Playing a game", ActivityType.Listening => "Listening to",
            ActivityType.Watching => "Watching", _ => "Competing in"
        };
        PreviewName.Text = string.IsNullOrWhiteSpace(p.Name) ? "Application name" : p.Name.Trim();
        string label = p.Display switch
        {
            StatusDisplayType.State => p.State.Trim(),
            StatusDisplayType.Details => p.Details.Trim(),
            _ => PreviewName.Text
        };
        Member.Text = label == "" ? $"Add {p.Display.ToString().ToLowerInvariant()}" :
            $"{(p.Type == ActivityType.Playing ? "Playing" : PreviewType.Text)} {label}";
        ToolTipService.SetToolTip(Member, Member.Text);
        Line(PreviewDetails, p.Details);
        Line(TimingIssue, (p.PartyConflict(), p.TimerConflict()) switch
        {
            (true, true) => "Time & party · Remove the party and turn off the timer for Competing.",
            (true, false) => "Time & party · Only Playing supports a party. Clear both size fields to continue.",
            (false, true) => "Time & party · Turn off the timer for Competing.",
            _ => ""
        });
        var party = !p.PartyConflict() && !string.IsNullOrWhiteSpace(p.Size) && !string.IsNullOrWhiteSpace(p.Capacity)
            ? $" ({p.Size.Trim()} of {p.Capacity.Trim()})" : "";
        Line(PreviewState, p.State.Trim() + party);
        Art.Glyph = !string.IsNullOrWhiteSpace(p.Large) ? "\uEB9F" : p.Type switch
        {
            ActivityType.Playing => "\uE7FC", ActivityType.Listening => "\uE8D6",
            ActivityType.Watching => "\uE714", _ => "\uE735"
        };
        ToolTipService.SetToolTip(ArtFrame, string.IsNullOrWhiteSpace(p.LargeText) ? p.Large : p.LargeText);
        ToolTipService.SetToolTip(SmallArt, string.IsNullOrWhiteSpace(p.SmallText) ? p.Small : p.SmallText);
        SmallArt.Visibility = Visible(!string.IsNullOrWhiteSpace(p.Small));
        RefreshArtwork();
        Caption1.Text = p.Label1.Trim();
        Caption2.Text = p.Label2.Trim();
        ToolTipService.SetToolTip(PreviewButton1, p.Link1);
        ToolTipService.SetToolTip(PreviewButton2, p.Link2);
        PreviewButton1.Visibility = Visible(Caption1.Text.Length > 0);
        PreviewButton2.Visibility = Visible(Caption2.Text.Length > 0);
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var p = Data.Current;
        var live = session.Published;
        bool same = live != null && (live with { Profile = p.Profile }) == p;
        var activeName = Data.Profiles.FirstOrDefault(x => x.ProfileId == live?.ProfileId)?.Profile ?? live?.Profile;
        bool connected = session.Live;
        bool clockPending = !clearing && session.LocalTimeRefreshDue;
        DraftState.Text = same && connected ? clockPending ? "Time pending" : "On Discord" : "Draft";
        Status.Text = clearing ? "Clearing…" : restoring != null ? "Waiting for Discord…" : busy ? "Working…" :
            clockPending ? "Retrying clock update…" : connected ? "Presence active" : live != null ? "Reconnecting…" : "Not sharing";
        CompactStatus.Text = live == null ? Status.Text : $"{Status.Text}  ·  {activeName}";
        LiveDot.Visibility = Visible(!busy && !clearing && connected);
        StatusDot.Visibility = Visible(!busy && !clearing && !connected);
        Working.Visibility = Visible(busy || clearing);
        Working.IsActive = busy || clearing;
        Guidance.Text = live != null
            ? !connected ? "Open Discord desktop to reconnect, or clear to stop trying."
              : clockPending ? "Discord still shows the previous timer. Only the shared activity will be retried."
              : same ? $"Sharing “{p.Profile}” on Discord." : $"“{activeName}” is active. Your changes are local until you apply them."
            : string.IsNullOrWhiteSpace(p.ApplicationId) ? "Create or select an app in the Developer Portal. Copy its Application ID here, then open Discord desktop."
            : "Open Discord desktop and enable activity sharing to show this on your profile.";
        Apply.IsEnabled = CompactApply.IsEnabled = !busy && !clearing;
        CompactApply.Content = ApplyLabel.Text = live == null ? "Set presence" : "Update presence";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Apply, ApplyLabel.Text);
        Clear.Visibility = CompactClear.Visibility = Visible(Active);
        Clear.IsEnabled = CompactClear.IsEnabled = !clearing;
        var elapsed = session.TimerOrigin(p) is { } origin ? DateTimeOffset.UtcNow - origin : TimeSpan.Zero;
        string timer = p.Clock switch
        {
            ClockMode.Elapsed => Format(elapsed) + " elapsed",
            ClockMode.LocalTime => DateTimeOffset.Now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + " local time",
            ClockMode.Countdown when int.TryParse(p.Minutes, out int m) && m is > 0 and <= 10080 =>
                Format(TimeSpan.FromMinutes(m) - elapsed) + " left",
            ClockMode.Custom => string.Join(" – ", new[] { p.Start.Trim(), p.End.Trim() }.Where(v => v.Length > 0)),
            _ => ""
        };
        Line(PreviewTimer, p.TimerConflict() ? "" : timer);
        static string Format(TimeSpan t) => t < TimeSpan.Zero ? "0:00" :
            t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private async void OnApply(object sender, RoutedEventArgs e) => await ApplyAsync();
    private async void OnClear(object sender, RoutedEventArgs e) => await StopAsync();

    internal async Task StopAsync()
    {
        if (clearing || quitting) return;
        clearing = true;
        restoring?.Cancel();
        RefreshStatus();
        // Clear launch intent before awaiting a possibly in-flight SET_ACTIVITY.
        Remember(null);
        try
        {
            await session.StopAsync();
            if (!quitting && Data.Sounds && !App.Quiet) ElementSoundPlayer.Play(ElementSoundKind.Hide);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException)
        {
            Warn("Disconnected. Discord didn’t confirm the clear. Check your profile.");
            Host.Restore();
        }
        finally
        {
            clearing = false;
            if (!quitting) RefreshStatus();
        }
    }

    private void Remember(Presence? snapshot)
    {
        Data.Remember(snapshot);
        ScheduleSave();
        Save();
    }

    internal async Task ApplyAsync(Presence? resume = null)
    {
        if (busy || clearing || quitting) return;
        busy = true;
        if (resume != null) restoring = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        Notice.IsOpen = false;
        RefreshStatus();
        try
        {
            Save();
            await session.ApplyAsync(resume ?? Data.Current, restoring?.Token ?? lifetime.Token, resume != null);
            retryClockAt = 0;
            if (quitting || clearing || session.Published == null) return;
            if (Data.AutoApply) Remember(session.Published);
            if (Data.Sounds && !App.Quiet) ElementSoundPlayer.Play(ElementSoundKind.Invoke);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException
            or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            if (quitting || clearing || restoring?.IsCancellationRequested == true) return;
            Warn(ex switch
            {
                ArgumentException => ex.Message,
                DiscordRpcException rpc => $"Discord rejected the activity ({rpc.Code}). Check your Application ID, images and links.",
                _ => "Can’t connect to Discord. Open the desktop app, check your Application ID and try again."
            });
            Host.Restore();
            if (ex is ArgumentException)
            {
                validationError = ex.Message;
                if (ex is DraftError error && (resume == null || resume == Data.Current))
                    FocusField(error.Field);
            }
        }
        finally
        {
            restoring?.Dispose();
            restoring = null;
            busy = false;
            if (!quitting) RefreshStatus();
        }
    }

    private void FocusField(string field)
    {
        int tab = field switch
        {
            nameof(Presence.Large) or nameof(Presence.LargeText) or nameof(Presence.LargeUrl)
                or nameof(Presence.Small) or nameof(Presence.SmallText) or nameof(Presence.SmallUrl) => 1,
            nameof(Presence.Label1) or nameof(Presence.Label2) or nameof(Presence.Link1) or nameof(Presence.Link2) => 2,
            nameof(Presence.Clock) or nameof(Presence.Minutes) or nameof(Presence.Start) or nameof(Presence.End)
                or nameof(Presence.Size) or nameof(Presence.Capacity) => 3,
            _ => 0
        };
        Tabs.SelectedItem = Tabs.Items[tab];
        if (field is nameof(Presence.DetailsUrl) or nameof(Presence.StateUrl)) Links.IsExpanded = true;
        var target = field == nameof(Presence.Clock) ? Clock : FindName("Edit" + field) as Control;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (quitting || target == null) return;
            target.Focus(FocusState.Programmatic);
            target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = .45 });
        });
    }

    internal async Task ShutdownAsync()
    {
        quitting = true;
        largeArtwork.Show(null);
        smallArtwork.Show(null);
        pulse.Stop();
        saveTimer.Stop();
        lifetime.Cancel();
        if (updateTask != null) await updateTask;
        await ApplyOnQuitAsync();
        try { await session.DisposeAsync(); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { }
        lifetime.Dispose();
    }
}
