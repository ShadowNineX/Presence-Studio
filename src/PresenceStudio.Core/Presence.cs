using System.Text;
using DiscordPresenceSharp;

namespace PresenceStudio.Core;

public enum ClockMode { None, Elapsed, Countdown, Custom, LocalTime }

public sealed class DraftError(string propertyName, string message) : ArgumentException(message)
{
    public string Field => propertyName;
}

public sealed record Presence
{
    public Guid ProfileId { get; init; } = Guid.NewGuid();
    public string Profile { get; init; } = "My presence";
    public string ApplicationId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Details { get; init; } = "";
    public string State { get; init; } = "";
    public string DetailsUrl { get; init; } = "";
    public string StateUrl { get; init; } = "";
    public ActivityType Type { get; init; }
    public StatusDisplayType Display { get; init; }
    public ClockMode Clock { get; init; }
    public string Minutes { get; init; } = "45";
    public string Start { get; init; } = "";
    public string End { get; init; } = "";
    public string Large { get; init; } = "";
    public string LargeText { get; init; } = "";
    public string LargeUrl { get; init; } = "";
    public string Small { get; init; } = "";
    public string SmallText { get; init; } = "";
    public string SmallUrl { get; init; } = "";
    public string Label1 { get; init; } = "";
    public string Link1 { get; init; } = "";
    public string Label2 { get; init; } = "";
    public string Link2 { get; init; } = "";
    public string Size { get; init; } = "";
    public string Capacity { get; init; } = "";

    public static Presence Example => new()
    {
        Profile = "After hours", Name = "Night Shift", Details = "Building a new world",
        State = "In the workshop", Clock = ClockMode.Elapsed
    };

    public bool HasParty() => !string.IsNullOrWhiteSpace(Size) || !string.IsNullOrWhiteSpace(Capacity);
    public bool PartyConflict() => HasParty() && Type != ActivityType.Playing;
    public bool TimerConflict() => Type == ActivityType.Competing && Clock != ClockMode.None;

    // Discord displays elapsed seconds. Use the current offset even on days
    // when the clocks changed between midnight and now.
    internal static DateTimeOffset LocalClockStart(DateTimeOffset localNow) => localNow - localNow.TimeOfDay;

    public DiscordActivity Compose(DateTimeOffset now)
    {
        var id = ApplicationId.Trim();
        if (id.Length is < 17 or > 20 || !id.All(char.IsAsciiDigit) || !ulong.TryParse(id, out var value) || value == 0)
            throw new DraftError(nameof(ApplicationId), "Enter the numeric Application ID from the Discord Developer Portal.");
        if (!Enum.IsDefined(Clock) || !Enum.IsDefined(Type) || !Enum.IsDefined(Display))
            throw new ArgumentException("Choose a supported activity, display and timer.");
        var details = Text(Details, "Details", nameof(Details));
        var state = Text(State, "State", nameof(State));
        if (Display == StatusDisplayType.Details && details == null)
            throw new DraftError(nameof(Details), "Fill in Details or change the status display to Name.");
        if (Display == StatusDisplayType.State && state == null)
            throw new DraftError(nameof(State), "Fill in State or change the status display to Name.");

        var activity = DiscordActivity.Create()
            .WithName(Text(Name, "Activity name", nameof(Name))).WithType(Type, Display)
            .WithDetails(details, Link(DetailsUrl, "details", details, nameof(DetailsUrl), nameof(Details)))
            .WithState(state, Link(StateUrl, "state", state, nameof(StateUrl), nameof(State)))
            .WithLargeImage(Image(Large, LargeText, LargeUrl, "large image", nameof(Large)))
            .WithSmallImage(Image(Small, SmallText, SmallUrl, "small image", nameof(Small)));

        List<ActivityButton> buttons = [];
        AddButton(Label1, Link1, "first", nameof(Label1), nameof(Link1));
        AddButton(Label2, Link2, "second", nameof(Label2), nameof(Link2));
        void AddButton(string label, string url, string which, string labelField, string linkField)
        {
            if (string.IsNullOrWhiteSpace(label) && string.IsNullOrWhiteSpace(url)) return;
            var title = Text(label, $"The {which} button label", labelField, 32);
            if (title == null || string.IsNullOrWhiteSpace(url))
                throw new DraftError(title == null ? labelField : linkField, $"Enter both a label and a URL for the {which} button.");
            buttons.Add(new(title, Link(url, $"{which} button", title, linkField)!));
        }
        activity = activity.WithButtons([.. buttons]);

        if (HasParty())
        {
            if (PartyConflict()) throw new DraftError(string.IsNullOrWhiteSpace(Size) ? nameof(Capacity) : nameof(Size),
                "Remove the party size or select Playing.");
            if (!int.TryParse(Size, out int size) || !int.TryParse(Capacity, out int max) ||
                size < 1 || size > max || max > 10000)
                throw new DraftError(size < 1 ? nameof(Size) : nameof(Capacity), "Enter a party size from 1 to capacity, with capacity at most 10,000.");
            activity = activity.WithParty(new($"studio-{id}", size, max));
        }

        if (TimerConflict())
            throw new DraftError(nameof(Clock), "Turn off the timer for Competing activities.");
        if (Clock == ClockMode.Elapsed) return activity.WithTimestamps(now);
        if (Clock == ClockMode.LocalTime) return activity.WithTimestamps(LocalClockStart(now));
        if (Clock == ClockMode.Countdown)
        {
            if (!int.TryParse(Minutes, out int minutes) || minutes is < 1 or > 10080)
                throw new DraftError(nameof(Minutes), "Enter a countdown of 1 to 10,080 whole minutes.");
            return activity.WithTimestamps(now, now.AddMinutes(minutes));
        }
        if (Clock == ClockMode.Custom)
        {
            var start = ParseTime(Start, nameof(Start));
            var end = ParseTime(End, nameof(End));
            if (start == null && end == null || end <= start)
                throw new DraftError(start == null ? nameof(Start) : nameof(End), "Enter a start or end time. The end must follow the start.");
            return activity.WithTimestamps(start, end);
        }
        return activity;
    }

    private static DateTimeOffset? ParseTime(string value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!DateTime.TryParseExact(value.Trim(), "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var wallTime))
            throw new DraftError(field, "Use local time in YYYY-MM-DD HH:mm format.");
        if (TimeZoneInfo.Local.IsInvalidTime(wallTime))
            throw new DraftError(field, "That local time is skipped by daylight saving. Choose a different time.");
        var result = new DateTimeOffset(wallTime);
        if (result < DateTimeOffset.UnixEpoch) throw new DraftError(field, "Choose a time after the start of 1970 UTC.");
        return result;
    }

    private static string? Text(string input, string field, string control, int limit = 128)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        string text = input.Trim();
        if (Encoding.UTF8.GetByteCount(text) > limit)
            throw new DraftError(control, $"{field} must fit in {limit} UTF-8 bytes. Shorten it and try again.");
        return text;
    }

    private static string? Link(string input, string field, string? target, string control, string? targetField = null)
    {
        var url = Text(input, $"The {field} link", control, 512);
        if (url == null) return null;
        if (target == null) throw new DraftError(targetField ?? control, $"Add the {field} before linking it.");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")
            || uri.UserInfo.Length != 0 || uri.Host.Length == 0 || url.Any(char.IsWhiteSpace))
            throw new DraftError(control, $"Use a full HTTP or HTTPS URL for the {field}, without spaces or credentials.");
        return url;
    }

    private static ActivityAsset? Image(string input, string hover, string link, string field, string control)
    {
        var key = Text(input, $"The {field} key", control, 256);
        if (key == null && (!string.IsNullOrWhiteSpace(hover) || !string.IsNullOrWhiteSpace(link)))
            throw new DraftError(control, $"Enter a key or image URL for the {field} first.");
        if (key == null) return null;
        if (key.IndexOfAny([':', '/', '\\']) >= 0) Link(key, field, key, control);
        return new(key, Text(hover, $"The {field} hover text", control + "Text"), Link(link, field, key, control + "Url"));
    }
}
