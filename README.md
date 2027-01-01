# Presence Studio

Compose Discord Rich Presence from a native Windows desktop app. The preview changes as you type. Only **Set presence** or **Update presence** sends a new draft to Discord.

![Presence Studio editor](docs/editor.png)

## First launch

Use Windows 10 version 2004 or later or Windows 11 on x64. Extract the entire portable ZIP and open `PresenceStudio.exe`. Keep the EXE with its accompanying files. The portable build includes .NET 11 and the Windows App SDK.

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

For a background start, enable **Start with Windows** and **Start in tray**. To share automatically too, enable **Resume last presence** and set a presence. Use Quit to end the process. Use Clear before quitting if you want to start idle next time.

## Data and troubleshooting

Profiles, selection, optional resume snapshot and preferences are plain JSON under `%LOCALAPPDATA%\Presence Studio\profiles.json`. Exports include the application ID, image references, text and URLs. Keep private information out of public activity fields. Data for publishing goes to the local Discord desktop client through [DiscordPresenceSharp](https://www.nuget.org/packages/DiscordPresenceSharp/0.2.2). There is no app account or analytics.

- If Discord is unavailable, check your desktop client, activity visibility and Application ID. Stop other presence managers if they compete with this one. Retry with **Set presence**. The client automatically reconnects after an unexpected disconnect.
- If a local file cannot be parsed, the app keeps it beside the new library with an `.unreadable-` suffix. After a failed save, export before quitting. Close the app before replacing the library from a backup.
- To uninstall, turn off Start with Windows, clear your activity and quit. Keep any exports you want before removing the extracted folder and per-user folder above.

## Build and test

On Windows x64 with the .NET 11 SDK, run the following PowerShell commands from this checkout. NuGet restores the pinned Windows SDK build tools, Windows App SDK and DiscordPresenceSharp. The project was created with Microsoft's WinApp CLI using the WinUI template.

```powershell
dotnet build PresenceStudio.slnx -c Release
dotnet run --project tests/Studio.Checks -c Release --no-build
dotnet publish src/PresenceStudio -c Release -r win-x64 --self-contained true -o dist/PresenceStudio
.\dist\PresenceStudio\PresenceStudio.exe
```

The check runner uses temporary files and a private named pipe. It exercises profile recovery, validation and the real library's IPC protocol without touching Discord. For a separate, explicitly authorized live test only, set the process environment variable `STUDIO_TEST_ID` and run the test project with `-- --live`. This briefly publishes a test activity, updates it and clears it. Never commit your ID.

For a native smoke test, quit the app after publishing and run `pwsh -File tests/Smoke.ps1` with WinApp CLI installed. It exercises the published window, tray behavior and persistence using isolated data and silent mode. If an assertion fails, quit the test instance before trying again.

For manual UI tests, exit any running copy first. Set `PRESENCE_STUDIO_DATA` to an isolated absolute directory and `PRESENCE_STUDIO_SILENT` to `1` in the test process. Leave Start with Windows alone because it changes the Windows user's Run entry. Use `winapp ui inspect -a PresenceStudio --interactive` for controls and `winapp ui screenshot -a PresenceStudio -o editor.png` for a native capture.
