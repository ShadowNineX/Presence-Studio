# Presence Studio

Compose Discord Rich Presence from a native Windows desktop app. The preview changes as you type. Only **Set presence** or **Update presence** sends a new draft to Discord.

**[Download for Windows x64](https://github.com/ShadowNineX/Presence-Studio/releases/latest/download/PresenceStudio-win-x64.exe)** · [Release notes](https://github.com/ShadowNineX/Presence-Studio/releases/latest)

![Presence Studio editor](docs/editor.png)

## First launch

Use Windows 10 version 2004 or later or Windows 11 on x64. Open `PresenceStudio-win-x64.exe` from a folder you can write to. The single executable includes .NET 11 and the Windows App SDK. Windows may show an unknown publisher warning because the executable is unsigned.

1. Open Discord desktop and enable activity sharing under Activity Privacy.
2. In the [Developer Portal](https://discord.com/developers/applications), select an application or create one. Copy the **Application ID** from General Information. No bot, token or OAuth secret is needed.
3. Paste the number in **Discord Application ID**. Try the editable After hours profile or use **+** to create your own. Choose the type and the field to show in the member list.
4. Choose **Set presence** and wait for **Presence active**. Edit and use **Update presence** when ready. **Clear** stops sharing and cancels automatic restoration.

Click the tray icon or launch the EXE again to reopen a hidden editor. Right-click the icon for Open, Clear and Quit. Closing the editor keeps it in the tray by default. You can also quit from Settings.

### Customize

- **Activity** supports Playing, Listening, Watching and Competing. Enter an optional name, details and state. Expand Text links to make either text line clickable.
- **Images** accepts Discord asset keys and direct public image links. Upload artwork to the application's Rich Presence assets in the portal to use keys. Each image can have hover text and a link. The illustrated banner and local preview icons stay in the editor. It never requests remote artwork.
- **Buttons** accepts up to two label and HTTP(S) URL pairs. [Discord may only show them to other people](https://docs.discord.com/developers/discord-social-sdk/development-guides/setting-rich-presence). Visibility, app names and rendering depend on Discord.
- **Time & party** offers elapsed time, countdown in minutes, or local start and end dates such as `2027-01-03 15:30`. A countdown starts on apply. Clear and reapply to restart it. Competing has no timer. Playing supports a party size and capacity.
- Use the profile menu **…** to duplicate, rename, delete, export or import a Presence Studio JSON profile. Imported drafts stay local. The app leaves CustomRP settings untouched.

### Settings

| Setting | Effect |
| --- | --- |
| Appearance | Follows Windows by default. Choose Light or Dark to override the mode. Accent colors always follow Windows Settings → Personalization → Colors. |
| UI sounds | Toggles Windows control feedback and activity sounds. |
| Start with Windows | Launch at sign-in for this Windows user. Turn it off before moving the folder. Toggle it on again after moving. |
| Start in tray | Launch hidden on any start. The editor remains accessible when tray registration fails. |
| Minimize to tray | Hide the taskbar window when minimized. |
| Close to tray | Keep the process running when you close the editor. |
| Resume last presence | Opt in to restoring the last acknowledged activity on launch. Later private edits stay local. Startup waits up to 45 seconds for Discord. |
| Check for updates automatically | Checks GitHub for a stable release 20 seconds after opening and every six hours while running. On by default. |

For a background start, enable **Start with Windows** and **Start in tray**. To share automatically too, enable **Resume last presence** and set a presence. Use Quit to end the process. Use Clear before quitting if you want to start idle next time.

### GitHub updates

The portable EXE checks [ShadowNineX/Presence-Studio releases](https://github.com/ShadowNineX/Presence-Studio/releases) only. Until the first public release is available, a check can report that no public release was found. To check immediately, open **Settings → Check for updates**. When an update is available, an arrow appears next to Settings. Choose **Update to … and restart** to download and install it. An automatic check never interrupts your presence.

The app makes anonymous HTTPS requests to the GitHub Releases API and GitHub’s download hosts. It sends no profile data or Discord ID. It accepts a single `PresenceStudio-win-x64.exe` asset on a newer stable release, verifies the exact repository URL, download size, GitHub SHA-256 digest, product, version and x64 architecture, and checks the hash again before replacement. The repository and release permissions are the trust boundary. The digest does not protect against a compromised publisher account. No custom update feeds or signing credentials are used.

On restart a temporary helper beside the EXE replaces it and keeps a backup until the new version starts. If startup fails the helper tries to restore the previous version. The app preserves its original path, so your startup entry keeps working. Restarting ends the current Discord connection. Turn on **Resume last presence** if you want to restore the last shared activity.

## Data and troubleshooting

Profiles, selection, optional resume snapshot and preferences are plain JSON under `%LOCALAPPDATA%\Presence Studio\profiles.json`. Exports include the application ID, image references, text and URLs. Keep private information out of public activity fields. Data for publishing goes to the local Discord desktop client through [DiscordPresenceSharp](https://www.nuget.org/packages/DiscordPresenceSharp/0.2.2). There is no app account or analytics.

- If Discord is unavailable, check your desktop client, activity visibility and Application ID. Stop other presence managers if they compete with this one. Retry with **Set presence**. The client automatically reconnects after an unexpected disconnect.
- If a local file cannot be parsed, the app keeps it beside the new library with an `.unreadable-` suffix. After a failed save, export before quitting. Close the app before replacing the library from a backup.
- To uninstall, turn off Start with Windows, clear your activity and quit. Keep any exports you want before deleting the portable EXE and its per-user data.

## Build and test

On Windows x64 with the .NET 11 SDK, run the following PowerShell commands from this checkout. NuGet restores the pinned Windows SDK build tools, Windows App SDK and DiscordPresenceSharp. The project was created with Microsoft's WinApp CLI using the WinUI template.

```powershell
dotnet build PresenceStudio.slnx -c Release
dotnet run --project tests/Studio.Checks -c Release --no-build
pwsh -File .github/scripts/Build-Release.ps1 -Tag v1.0.0
.\dist\PresenceStudio-win-x64.exe
```

The check runner uses temporary files, a private named pipe and HTTP fixtures. It exercises profile recovery, validation, the real library's IPC protocol and GitHub update rejection without contacting Discord or GitHub. For a separate, explicitly authorized live test only, set the process environment variable `STUDIO_TEST_ID` and run the test project with `-- --live`. This briefly publishes a test activity, updates it and clears it. Never commit your ID.

For a native smoke test, quit the app after publishing and run `pwsh -File tests/Smoke.ps1` with WinApp CLI installed. It exercises the published window, tray behavior and persistence using isolated data and silent mode. If an assertion fails, quit the test instance before trying again.

For manual UI tests, exit any running copy first. Set `PRESENCE_STUDIO_DATA` to an isolated absolute directory and `PRESENCE_STUDIO_SILENT` to `1` in the test process. Leave Start with Windows alone because it changes the Windows user's Run entry. Use `winapp ui inspect -a PresenceStudio --interactive` for controls and `winapp ui screenshot -a PresenceStudio -o editor.png` for a native capture.

## Publishing a GitHub release

The [release workflow](.github/workflows/release.yml) follows the portable release pattern in [Molly](https://github.com/ShadowNineX/Molly). A manual workflow run builds and checks the single EXE without publishing. Pushing a new stable tag such as `v1.0.1` to `ShadowNineX/Presence-Studio` runs the offline checks, builds the EXE, confirms its version and source commit, and verifies its SHA-256 digest and size on GitHub before making the release public. An upload mismatch leaves the release in draft. No certificate, private key or separate release token is needed.

Use three decimal components without leading zeroes, each no higher than 65535, with a positive major version. The version must exceed the most recent stable release. Protect release tags and limit who can publish. Only the exact repository above can publish through the workflow. The app also pins it in `src/PresenceStudio.Core/GitHubUpdates.cs`. If this repository is renamed, change both pins before distributing a new executable.

The updater runs only in builds produced with `StudioPortableRelease=true`. Ordinary development builds leave the release EXE alone. The Windows SDK’s single-file tooling embeds the WinUI resources. The portable app needs no installer or machine-wide registration. See [third-party notices](THIRD-PARTY-NOTICES.md) for the adapted update helper.
