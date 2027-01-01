// Includes the single-use removal handshake adapted from Molly. See THIRD-PARTY-NOTICES.md.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;
using PresenceStudio.Core;

namespace PresenceStudio;

internal static class UserInstall
{
    private const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PresenceStudio";
    private const string Product = "Presence Studio";
    private static readonly string Root = App.Isolated ? App.DataPath :
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static readonly string Folder = Path.Combine(Root, "Programs", Product);
    private static readonly string Target = Path.Combine(Folder, "PresenceStudio.exe");
    private static readonly string Shortcut = Path.Combine(App.Isolated ? Path.Combine(Root, "Start Menu") :
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), Product + ".lnk");
    private static string Command => $"\"{Target}\" --uninstall";
    internal static bool Installed => WindowsRelease.Portable &&
        Target.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
    internal static bool RemovalRequested => Installed && Environment.GetCommandLineArgs() is [_, "--uninstall"];
    internal static bool Handoff => Installed && Environment.GetCommandLineArgs() is [_, "--installed", _, _];

    internal static async Task WaitForHandoffAsync()
    {
        if (!Handoff) return;
        var args = Environment.GetCommandLineArgs();
        if (!int.TryParse(args[2], out var pid) || !long.TryParse(args[3], out var ticks)) return;
        try
        {
            using var parent = Process.GetProcessById(pid);
            if (parent.StartTime.ToUniversalTime().Ticks != ticks) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await parent.WaitForExitStatusAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OperationCanceledException) { }
    }

    private static void CheckPath(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Choose a local installation folder.");
    }

    private static void ManageShortcut(bool remove, bool checkOnly = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Shortcut)!);
        if (File.Exists(Shortcut)) CheckPath(Shortcut);
        else if (remove) return;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic link = shell.CreateShortcut(Shortcut);
        string previous = link.TargetPath;
        if (File.Exists(Shortcut) && !Target.Equals(previous, StringComparison.OrdinalIgnoreCase))
        {
            if (remove) return;
            throw new IOException("A different shortcut already uses this name.");
        }
        if (remove) { File.Delete(Shortcut); return; }
        if (checkOnly || File.Exists(Shortcut)) return;
        link.TargetPath = Target;
        link.WorkingDirectory = Folder;
        link.Arguments = "";
        link.IconLocation = Target + ",0";
        link.Description = Product;
        link.Save();
    }

    internal static void Register()
    {
        if (App.Isolated) return;
        using var entry = Registry.CurrentUser.CreateSubKey(Entry);
        if (entry.GetValue("UninstallString") is string previous && !Command.Equals(previous, StringComparison.OrdinalIgnoreCase))
            throw new IOException("A different installation is already registered.");
        entry.SetValue("UninstallString", Command);
        entry.SetValue("DisplayName", Product);
        entry.SetValue("DisplayVersion", WindowsRelease.Version.ToString(3));
        entry.SetValue("DisplayIcon", $"\"{Target}\",0");
        entry.SetValue("InstallLocation", Folder);
        entry.SetValue("Publisher", "ShadowNineX");
        entry.SetValue("NoModify", 1, RegistryValueKind.DWord);
        entry.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static bool AlreadyRegistered()
    {
        if (App.Isolated) return false;
        using var entry = Registry.CurrentUser.OpenSubKey(Entry);
        if (entry == null) return false;
        if (!Command.Equals(entry.GetValue("UninstallString") as string, StringComparison.OrdinalIgnoreCase))
            throw new IOException("A different installation is already registered.");
        return true;
    }

    internal static async Task InstallAsync()
    {
        if (!WindowsRelease.Portable || Installed || Environment.ProcessPath is not { } source)
            throw new InvalidOperationException("Run the standalone release to install.");
        GitHubUpdates.ValidateExecutable(source, WindowsRelease.Version);
        bool registered = AlreadyRegistered();
        bool existingShortcut = File.Exists(Shortcut);
        ManageShortcut(false, checkOnly: true);
        Directory.CreateDirectory(Folder);
        CheckPath(Folder);
        var temporary = Path.Combine(Folder, $".install-{Guid.NewGuid():N}.tmp");
        var backup = temporary + ".previous";
        bool copied = false;
        string? previousStartup = null;
        try
        {
            await using (var input = File.OpenRead(source))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                await input.CopyToAsync(output);
            GitHubUpdates.ValidateExecutable(temporary, WindowsRelease.Version);
            if (File.Exists(Target))
            {
                CheckPath(Target);
                var version = Version.Parse(FileVersionInfo.GetVersionInfo(Target).FileVersion!);
                GitHubUpdates.ValidateExecutable(Target, version);
                if (version > WindowsRelease.Version) throw new InvalidOperationException("A newer version is already installed. Open it from Start.");
                File.Replace(temporary, Target, backup);
            }
            else File.Move(temporary, Target);
            copied = true;
            ManageShortcut(false);
            if (!registered) Register();
            previousStartup = WindowsRelease.MoveExistingStartup(source, Target);
            using var parent = Process.GetCurrentProcess();
            using var child = Process.Start(new ProcessStartInfo(Target,
                new[] { "--installed", parent.Id.ToString(), parent.StartTime.ToUniversalTime().Ticks.ToString() })
                { WorkingDirectory = Folder, InheritedHandles = [] });
            if (child == null) throw new IOException("Unable to start the installed app.");
        }
        catch
        {
            if (File.Exists(backup)) File.Move(backup, Target, overwrite: true);
            else if (copied) File.Delete(Target);
            if (previousStartup != null) WindowsRelease.MoveStartup(Target, previousStartup);
            if (!existingShortcut && copied) ManageShortcut(true);
            if (!App.Isolated && copied && !registered && AlreadyRegistered()) Registry.CurrentUser.DeleteSubKey(Entry, false);
            throw;
        }
        finally { File.Delete(temporary); }
        try { File.Delete(backup); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex); }
    }

    internal static void ExplainRunning() => MessageBoxW(0,
        "Quit Presence Studio from its tray menu before uninstalling, or choose Uninstall in Settings.", Product, 0x40);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint flags);

    internal static async Task RemoveAsync()
    {
        if (!Installed) throw new InvalidOperationException();
        CheckPath(Folder);
        CheckPath(Target);
        using var self = Process.GetCurrentProcess();
        await using var stream = File.OpenRead(Target);
        string hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", RemoveAfterExit })
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            WorkingDirectory = Root
        };
        info.Environment["STUDIO_PARENT"] = self.Id.ToString();
        info.Environment["STUDIO_COMMAND"] = Command;
        info.Environment["STUDIO_HASH"] = hash;
        info.Environment["STUDIO_ENTRY"] = App.Isolated ? "" : Entry;
        using var helper = Process.Start(info) ?? throw new IOException("Couldn’t start the uninstaller.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        if (await helper.StandardOutput.ReadLineAsync(timeout.Token) != "ready") throw new IOException("Uninstaller unavailable.");
        ManageShortcut(true);
        WindowsRelease.MoveStartup(Target, null);
        await helper.StandardInput.WriteLineAsync("remove");
    }

    // Only delete the matching executable once Windows releases its image lock.
    // The profile folder and any unrelated installation files are left alone.
    private const string RemoveAfterExit = """
        $ErrorActionPreference = 'Stop'
        $parent = [Diagnostics.Process]::GetProcessById([int]$env:STUDIO_PARENT)
        $null = $parent.Handle
        $exe = $parent.MainModule.FileName
        if (('"' + $exe + '" --uninstall') -ine $env:STUDIO_COMMAND) { exit 1 }
        [Console]::WriteLine('ready')
        if ([Console]::ReadLine() -ne 'remove' -or !$parent.WaitForExit(60000)) { exit 1 }
        if ([IO.File]::GetAttributes($exe) -band [IO.FileAttributes]::ReparsePoint) { exit 1 }
        $file = [IO.File]::Open($exe, 'Open', 'Read', 'Delete')
        try {
            $sha = [Security.Cryptography.SHA256]::Create()
            if ([BitConverter]::ToString($sha.ComputeHash($file)).Replace('-', '') -ne $env:STUDIO_HASH) { exit 1 }
            [IO.File]::Delete($exe)
        } finally { $file.Dispose() }
        if ($env:STUDIO_ENTRY) {
            $user = [Microsoft.Win32.Registry]::CurrentUser
            $entry = $user.OpenSubKey($env:STUDIO_ENTRY)
            if ($entry -and $entry.GetValue('UninstallString') -ieq $env:STUDIO_COMMAND) {
                $entry.Dispose()
                $user.DeleteSubKey($env:STUDIO_ENTRY, $false)
            }
        }
        $folder = [IO.Path]::GetDirectoryName($exe)
        if (![IO.Directory]::GetFileSystemEntries($folder).Length) { [IO.Directory]::Delete($folder) }
        """;
}
