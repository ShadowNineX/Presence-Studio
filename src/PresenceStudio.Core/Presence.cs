using System.Text;
using DiscordPresenceSharp;

namespace PresenceStudio.Core;

public enum ClockMode { None, Elapsed, Countdown, Custom }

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

    public DiscordActivity Compose(DateTimeOffset now)
    {
        var id = ApplicationId.Trim();
        if (id.Length is < 17 or > 20 || !id.All(char.IsAsciiDigit) || !ulong.TryParse(id, out var value) || value == 0)
            throw new ArgumentException("Enter the numeric Application ID from the Discord Developer Portal.");
        if (!Enum.IsDefined(Clock) || !Enum.IsDefined(Type) || !Enum.IsDefined(Display))
            throw new ArgumentException("Choose a supported activity, display and timer.");
        var details = Text(Details, "Details");
        var state = Text(State, "State");
        if (Display == StatusDisplayType.Details && details == null)
            throw new ArgumentException("Fill in Details or change the status display to Name.");
        if (Display == StatusDisplayType.State && state == null)
            throw new ArgumentException("Fill in State or change the status display to Name.");

        var activity = DiscordActivity.Create()
            .WithName(Text(Name, "Activity name")).WithType(Type, Display)
            .WithDetails(details, Link(DetailsUrl, "details", details))
            .WithState(state, Link(StateUrl, "state", state))
            .WithLargeImage(Image(Large, LargeText, LargeUrl, "large image"))
            .WithSmallImage(Image(Small, SmallText, SmallUrl, "small image"));

        List<ActivityButton> buttons = [];
        AddButton(Label1, Link1, "first");
        AddButton(Label2, Link2, "second");
        void AddButton(string label, string url, string which)
        {
            if (string.IsNullOrWhiteSpace(label) && string.IsNullOrWhiteSpace(url)) return;
            var title = Text(label, $"The {which} button label", 32);
            if (title == null || string.IsNullOrWhiteSpace(url))
                throw new ArgumentException($"Enter both a label and a URL for the {which} button.");
            buttons.Add(new(title, Link(url, $"{which} button", title)!));
        }
        activity = activity.WithButtons([.. buttons]);

        if (!string.IsNullOrWhiteSpace(Size) || !string.IsNullOrWhiteSpace(Capacity))
        {
            if (Type != ActivityType.Playing) throw new ArgumentException("Remove the party size or select Playing.");
            if (!int.TryParse(Size, out int size) || !int.TryParse(Capacity, out int max) ||
                size < 1 || size > max || max > 10000)
                throw new ArgumentException("Enter a party size from 1 to capacity, with capacity at most 10,000.");
            activity = activity.WithParty(new($"studio-{id}", size, max));
        }

        if (Type == ActivityType.Competing && Clock != ClockMode.None)
            throw new ArgumentException("Turn off the timer for Competing activities.");
        if (Clock == ClockMode.Elapsed) return activity.WithTimestamps(now);
        if (Clock == ClockMode.Countdown)
        {
            if (!int.TryParse(Minutes, out int minutes) || minutes is < 1 or > 10080)
                throw new ArgumentException("Enter a countdown of 1 to 10,080 whole minutes.");
            return activity.WithTimestamps(now, now.AddMinutes(minutes));
        }
        if (Clock == ClockMode.Custom)
        {
            var start = ParseTime(Start);
            var end = ParseTime(End);
            if (start == null && end == null || end <= start)
                throw new ArgumentException("Enter a start or end time. The end must follow the start.");
            return activity.WithTimestamps(start, end);
        }
        return activity;
    }

    private static DateTimeOffset? ParseTime(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!DateTime.TryParseExact(value.Trim(), "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var wallTime))
            throw new ArgumentException("Use local time in YYYY-MM-DD HH:mm format.");
        if (TimeZoneInfo.Local.IsInvalidTime(wallTime))
            throw new ArgumentException("That local time is skipped by daylight saving. Choose a different time.");
        var result = new DateTimeOffset(wallTime);
        if (result < DateTimeOffset.UnixEpoch) throw new ArgumentException("Choose a time after the start of 1970 UTC.");
        return result;
    }

    private static string? Text(string input, string field, int limit = 128)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        string text = input.Trim();
        if (Encoding.UTF8.GetByteCount(text) > limit)
            throw new ArgumentException($"{field} must fit in {limit} UTF-8 bytes. Shorten it and try again.");
        return text;
    }

    private static string? Link(string input, string field, string? target)
    {
        var url = Text(input, $"The {field} link", 512);
        if (url == null) return null;
        if (target == null) throw new ArgumentException($"Add the {field} before linking it.");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")
            || uri.UserInfo.Length != 0 || uri.Host.Length == 0 || url.Any(char.IsWhiteSpace))
            throw new ArgumentException($"Use a full HTTP or HTTPS URL for the {field}, without spaces or credentials.");
        return url;
    }

    private static ActivityAsset? Image(string input, string hover, string link, string field)
    {
        var key = Text(input, $"The {field} key", 256);
        if (key == null && (!string.IsNullOrWhiteSpace(hover) || !string.IsNullOrWhiteSpace(link)))
            throw new ArgumentException($"Enter a key or image URL for the {field} first.");
        if (key == null) return null;
        if (key.IndexOfAny([':', '/', '\\']) >= 0) Link(key, field, key);
        return new(key, Text(hover, $"The {field} hover text"), Link(link, field, key));
    }
}
