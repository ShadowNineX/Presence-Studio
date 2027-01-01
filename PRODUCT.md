# Presence Studio

## Platform
A Windows desktop utility built with .NET 11, WinUI 3 and DiscordPresenceSharp.

## Users and purpose
Discord users edit what friends see while working, listening, watching or playing. They switch between saved activities throughout the day. The editor should be useful before Discord is open, including on a laptop with the window snapped to one side.

## Operating context
A draft and what others see can differ. Keep that distinction visible. Let the user publish deliberately, get back to their other work, and stop from the system tray. Local saves should survive an offline client and later app upgrades.

## Constraints
The Discord desktop client and a public Application ID are needed for publishing. No sign-in, tokens, remote storage or analytics. Follow Windows keyboard, contrast, text scaling and sound preferences. All feedback has a visual equivalent.

## Evidence
The feature reference is Discord-CustomRP. DiscordPresenceSharp provides the activity fields and acknowledged connection lifecycle. These define the product's boundaries.
