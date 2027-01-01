# Presence Studio

Compose Discord Rich Presence from a native Windows desktop app. The preview changes as you type. Only **Set presence** or **Update presence** sends a new draft to Discord.

![Presence Studio editor](docs/editor.png)

## First launch

Use Windows 10 version 2004 or later or Windows 11 on x64. Both builds include .NET 11 and the Windows App SDK.

- **MSIX with automatic updates** · Install the signed `PresenceStudio-win-x64.msix` from GitHub Releases. Open Presence Studio from Start.
- **Portable ZIP** · Extract the entire folder and open `PresenceStudio.exe`. Keep the EXE with its accompanying files. To update, quit the app and extract a new release into a new folder.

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
| Automatic updates | In the MSIX edition, check GitHub for stable releases 20 seconds after opening and every six hours while running. On by default. |

For a background start, enable **Start with Windows** and **Start in tray**. To share automatically too, enable **Resume last presence** and set a presence. Use Quit to end the process. Use Clear before quitting if you want to start idle next time.

### MSIX updates

Open Settings and scroll to **Check for updates** to check immediately, even with automatic checks off. Both checks download and stage a newer release. You can keep editing and sharing while it downloads. When the update is ready, use **Quit app** or the tray’s **Quit**, then reopen from Start. Closing to the tray leaves the app running. Turning off automatic checks won’t undo an update already staged by Windows.

The MSIX edition makes anonymous HTTPS requests to the configured public GitHub repository and GitHub’s release asset host. The request contains no profile data or Discord ID. Presence Studio checks the asset name, size, SHA-256 digest, publisher, package name, architecture and version before handing it to Windows for signature verification and [deferred registration](https://learn.microsoft.com/en-us/uwp/api/windows.management.deployment.addpackageoptions.deferregistrationwhenpackagesareinuse). If the check fails, the current app keeps running. The portable edition makes no update requests.

When switching editions, turn off startup and quit the old copy first. Export any profiles you want to keep. Windows can give the installed edition its own app data folder. Import your exports into the new edition and re-enable startup there.

## Data and troubleshooting

Profiles, selection, optional resume snapshot and preferences are plain JSON under `%LOCALAPPDATA%\Presence Studio\profiles.json`. Exports include the application ID, image references, text and URLs. Keep private information out of public activity fields. Data for publishing goes to the local Discord desktop client through [DiscordPresenceSharp](https://www.nuget.org/packages/DiscordPresenceSharp/0.2.2). There is no app account or analytics.

- If Discord is unavailable, check your desktop client, activity visibility and Application ID. Stop other presence managers if they compete with this one. Retry with **Set presence**. The client automatically reconnects after an unexpected disconnect.
- If a local file cannot be parsed, the app keeps it beside the new library with an `.unreadable-` suffix. After a failed save, export before quitting. Close the app before replacing the library from a backup.
- To uninstall, turn off Start with Windows, clear your activity and quit. Keep any exports you want before removing the installed app in Windows Settings or deleting the extracted portable folder and its per-user data.

## Build and test

On Windows x64 with the .NET 11 SDK, run the following PowerShell commands from this checkout. NuGet restores the pinned Windows SDK build tools, Windows App SDK and DiscordPresenceSharp. The project was created with Microsoft's WinApp CLI using the WinUI template.

```powershell
dotnet build PresenceStudio.slnx -c Release
dotnet run --project tests/Studio.Checks -c Release --no-build
dotnet publish src/PresenceStudio -c Release -r win-x64 --self-contained true -o dist/PresenceStudio
.\dist\PresenceStudio\PresenceStudio.exe
```

The check runner uses temporary files, a private named pipe and HTTP fixtures. It exercises profile recovery, validation, the real library's IPC protocol and MSIX update rejection without contacting Discord or GitHub. For a separate, explicitly authorized live test only, set the process environment variable `STUDIO_TEST_ID` and run the test project with `-- --live`. This briefly publishes a test activity, updates it and clears it. Never commit your ID.

For a native smoke test, quit the app after publishing and run `pwsh -File tests/Smoke.ps1` with WinApp CLI installed. It exercises the published window, tray behavior and persistence using isolated data and silent mode. If an assertion fails, quit the test instance before trying again.

For manual UI tests, exit any running copy first. Set `PRESENCE_STUDIO_DATA` to an isolated absolute directory and `PRESENCE_STUDIO_SILENT` to `1` in the test process. Leave Start with Windows alone because it changes the Windows user's Run entry. Use `winapp ui inspect -a PresenceStudio --interactive` for controls and `winapp ui screenshot -a PresenceStudio -o editor.png` for a native capture.

## Building and publishing MSIX

The local packaging command uses PowerShell 7, .NET 11 and the Windows SDK tools restored by the project. Run it from the repository root with a new output path ending in `PresenceStudio-win-x64.msix`.

```powershell
pwsh -File .github/scripts/Build-Release.ps1 -Tag v1.0.0 -Repository ShadowNineX/Presence-Studio
```

This creates an **unsigned** test package under `dist`. It verifies package identity, version, runtime files, compiled views and resources. Use the signing workflow for a trusted signature before distribution. The local repository name is an example. CI embeds the actual owner and repository from GitHub Actions. Keep the public release repository, identity and publisher stable across versions.

The [release workflow](.github/workflows/release.yml) has two modes. A manual dispatch builds an unsigned artifact without publishing. Pushing a new stable tag such as `v1.0.1` runs the offline checks, builds the MSIX, signs it and checks the package and release digest before making the GitHub release public. The tag must be newer than the existing latest stable release. Use exactly three decimal components without leading zeroes, each at most 65535, with a positive major version. The fourth MSIX component is zero.

Configure the repository before publishing a tag.

| GitHub Actions setting | Value |
| --- | --- |
| Variable `PRESENCE_STUDIO_PUBLISHER` | Exact subject of the trusted RSA code-signing certificate |
| Secret `PRESENCE_STUDIO_SIGNING_PFX_BASE64` | Base64-encoded code-signing PFX including its private key |
| Secret `PRESENCE_STUDIO_SIGNING_PFX_PASSWORD` | Password for the PFX |

Use a Windows runner with PowerShell 7.5 or later. Protect release tags and keep credentials in GitHub Actions secrets. This workflow signs without a timestamp. Renew the signing certificate and publish a new build before expiry so new installations remain possible. Missing credentials or failed signing stop publication. If the uploaded package differs from the signed build, the workflow leaves a draft for inspection. Client checks use the public GitHub Releases API and require a single matching uploaded asset named `PresenceStudio-win-x64.msix`.

To qualify an upgrade, install a trusted signed build on a test PC, save a profile and opt out of automatic checks. Publish a higher signed version to the same test repository and use **Check for updates**. Verify that quitting and reopening from Start shows the new version and the profile. Repeat with automatic checks enabled and the app in the tray. Check the Windows startup toggle separately. The offline checks do not install packages or verify a real certificate.
