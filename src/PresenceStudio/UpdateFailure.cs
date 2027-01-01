namespace PresenceStudio;

// Keep failures independent of the profile library. A new release or explicit
// retry may proceed, but a broken build must not be reinstalled on every Quit.
internal static class UpdateFailure
{
    private static string PathName => Path.Combine(App.DataPath, "update-failure.txt");

    internal static void Record(string digest, string message)
    {
        try
        {
            Directory.CreateDirectory(App.DataPath);
            File.WriteAllLines(PathName, new[] { WindowsRelease.Version.ToString(), digest, message });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static (string Digest, string Message)? Read()
    {
        try
        {
            if (new FileInfo(PathName) is { Exists: true, Length: < 1024 } &&
                File.ReadAllLines(PathName) is [var version, var digest, var message] &&
                version == WindowsRelease.Version.ToString() && digest.Length == 64 && digest.All(char.IsAsciiHexDigit))
                return (digest, message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
