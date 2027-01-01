using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;

namespace PresenceStudio.Core;

public sealed class Library
{
    public const int Limit = 100;
    [JsonRequired]
    public List<Presence> Profiles { get; set; } = [Presence.Example];
    public int Selected { get; set; }
    public bool Sounds { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool MinimizeToTray { get; set; }
    public bool StartInTray { get; set; }
    public bool AutoApply { get; set; }
    public bool AutomaticUpdates { get; set; } = true;
    public bool WebPreviews { get; set; } = true;
    public bool InstallChoiceMade { get; set; }
    public HashSet<Guid> BlockedPreviews { get; set; } = [];
    public Presence? Resume { get; set; }
    public int Theme { get; set; }

    public void Remember(Presence? acknowledged) => Resume = AutoApply ? acknowledged : null;

    public bool LaunchHidden(bool trayAvailable, bool warning) => StartInTray && trayAvailable && !warning;

    [JsonIgnore]
    public Presence Current
    {
        get => Profiles[Selected];
        set => Profiles[Selected] = value;
    }

    [JsonIgnore]
    public bool CanPreview => WebPreviews && !BlockedPreviews.Contains(Current.ProfileId);

    public void Add(Presence draft, bool imported = false)
    {
        if (Profiles.Count >= Limit) throw new ArgumentException("Delete a profile before adding another. The limit is 100.");
        var title = draft.Profile.Trim();
        if (title.Length == 0) title = "New profile";
        string name = title;
        int cut = title.Length <= 40 ? title.Length : StringInfo.ParseCombiningCharacters(title).Last(i => i <= 40);
        string prefix = cut == 0 ? "Profile" : title[..cut].TrimEnd();
        for (int i = 2; Profiles.Any(p => string.Equals(p.Profile, name, StringComparison.OrdinalIgnoreCase)); i++)
            name = $"{prefix} ({i})";
        Profiles.Add(draft with { ProfileId = Guid.NewGuid(), Profile = name });
        Selected = Profiles.Count - 1;
        if (BlockedPreviews.Contains(draft.ProfileId) ||
            imported && (WebArtwork.Source(draft.Large) != null || WebArtwork.Source(draft.Small) != null))
            BlockedPreviews.Add(Current.ProfileId);
    }

    public bool CanRemove(Session session) => Current.ProfileId != session.Pending?.ProfileId &&
        Current.ProfileId != session.Published?.ProfileId && Current.ProfileId != Resume?.ProfileId;

    public void Remove()
    {
        BlockedPreviews.Remove(Current.ProfileId);
        Profiles.RemoveAt(Selected);
        if (Profiles.Count == 0) Profiles.Add(new());
        Selected = Math.Min(Selected, Profiles.Count - 1);
    }
}

public sealed class LibraryStore(string path)
{
    private Presence? savedResume;
    public bool ResumeAtRisk(Library data) => savedResume != null && (!data.AutoApply || savedResume != data.Resume);
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };

    private static JsonDocument Read(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > 4_000_000) throw new InvalidDataException("This file is larger than 4 MB.");
        return JsonDocument.Parse(stream);
    }

    private static bool Valid(Presence? item) => item != null && item.Profile.Trim().Length is > 0 and <= 48
        && Enum.IsDefined(item.Clock) && Enum.IsDefined(item.Type) && Enum.IsDefined(item.Display)
        && typeof(Presence).GetProperties().Where(p => p.PropertyType == typeof(string) && !p.GetMethod!.IsStatic)
            .All(p => p.GetValue(item) is string s && s.Length <= 1024);

    public Library Load(out string? warning)
    {
        warning = null;
        try
        {
            using var document = Read(path);
            var root = document.RootElement;
            var data = root.Deserialize<Library>(Options) ?? throw new InvalidDataException("Empty profile file.");
            if (data.Profiles.Count is < 1 or > Library.Limit || data.Profiles.Any(p => !Valid(p))
                || data.Profiles.Any(p => p.ProfileId == Guid.Empty)
                || data.Profiles.Select(p => p.ProfileId).Distinct().Count() != data.Profiles.Count
                || data.Resume != null && !Valid(data.Resume) || data.Selected < 0 || data.Selected >= data.Profiles.Count || data.Theme is < 0 or > 2)
                throw new InvalidDataException("Invalid library structure.");
            if (!data.AutoApply) data.Resume = null;
            // Version 1.0 did not store whether a URL was entered or imported.
            // Preserve the links but require a decision before contacting a host.
            if (!root.TryGetProperty(nameof(Library.BlockedPreviews), out _))
                foreach (var profile in data.Profiles)
                    if (WebArtwork.Source(profile.Large) != null || WebArtwork.Source(profile.Small) != null)
                        data.BlockedPreviews.Add(profile.ProfileId);
            if (data.Resume is { } last && !data.Profiles.Any(p => p.ProfileId == last.ProfileId))
            {
                // Only an entirely pre-ID library can establish identity by name.
                var legacy = root.GetProperty(nameof(Library.Resume));
                var matches = data.Profiles.Where(p => p.Profile == last.Profile).ToArray();
                if (matches.Length == 1 && legacy.TryGetProperty(nameof(Presence.Profile), out _)
                    && !legacy.TryGetProperty(nameof(Presence.ProfileId), out _)
                    && root.GetProperty(nameof(Library.Profiles)).EnumerateArray().All(p =>
                        !p.TryGetProperty(nameof(Presence.ProfileId), out _) && p.TryGetProperty(nameof(Presence.Profile), out _)))
                    data.Resume = last with { ProfileId = matches[0].ProfileId };
                else
                {
                    data.Resume = null;
                    warning = "The saved activity didn’t match a profile. Choose a profile and set your presence again.";
                }
            }
            savedResume = data.Resume;
            return data;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            var backup = path + $".unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
            File.Move(path, backup);
            warning = $"Couldn’t load your library. The original is safe in {backup}.";
            return new();
        }
    }

    public void Save(Library data)
    {
        if (data.Profiles.Any(p => !Valid(p))) throw new InvalidDataException("Shorten the profile fields before saving.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Write(path, data);
        savedResume = data.AutoApply ? data.Resume : null;
    }

    private static void Write<T>(string target, T item)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(item, Options);
        if (bytes.Length > 4_000_000) throw new InvalidDataException("The library exceeds 4 MB. Export and remove a profile.");
        string staging = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(staging, target, true);
        }
        finally { File.Delete(staging); }
    }

    public static void Export(string file, Presence item) => Write(file, item);
    public static Presence Import(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > 256_000) throw new InvalidDataException("Choose a Presence Studio profile under 256 KB.");
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("Profile", out _))
            throw new InvalidDataException("Choose a JSON profile exported from Presence Studio.");
        var item = doc.RootElement.Deserialize<Presence>(Options);
        if (!Valid(item)) throw new InvalidDataException("Check the profile name, field lengths and activity type.");
        return item!;
    }
}
