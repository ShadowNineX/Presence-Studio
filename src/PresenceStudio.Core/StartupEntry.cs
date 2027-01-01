namespace PresenceStudio.Core;

public static class StartupEntry
{
    // Both releases write a single quoted executable without arguments. Never
    // redirect a custom command, another application, or a network location.
    public static string? PreviousCopy(string? command, string current, Func<string, bool> isStudio)
    {
        if (command is not ['"', .., '"']) return null;
        var path = command[1..^1];
        if (path.Equals(current, StringComparison.OrdinalIgnoreCase)) return path;
        if (path.Length < 7 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.Contains('"') || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        return isStudio(path) ? path : null;
    }
}
