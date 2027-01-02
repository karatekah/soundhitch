# SoundHitch

Make each app’s audio follow its window across displays on Windows 11.

The desktop app runs in the Windows notification area. Click the SoundHitch icon to open its control window. Assign an output to each display, then start automatic routing for apps whose audio sessions and windows can be matched.

## Install and run on Windows

Download **SoundHitch-win-x64.exe** from [GitHub Releases](https://github.com/karatekah/soundhitch/releases/latest) and run it on Windows 11 x64. The portable build includes the .NET runtime. Click the SoundHitch icon in the notification area to open the control window.

### Updates

Starting with v1.0.10, the Windows portable can update itself. If you have an earlier version, choose **Exit** in the tray and replace the executable manually once. Keep the same name and location to preserve your shortcuts and startup registration.

1. Open **Settings → Updates** or right-click the tray icon and choose **Updates**. Select **Check for updates** to check manually.
2. Review the new version, download size and release notes. Choose **Update and restart** and confirm when you are ready. You can cancel during the download.
3. SoundHitch verifies the file size, SHA-256 digest and version, then exits normally and restarts in the tray. It keeps your profiles, shortcuts and startup preferences. The usual **Remember routing state** setting applies. If the new version fails to start, SoundHitch attempts to restore and reopen the previous executable.

The portable checks the latest stable GitHub release once at startup by default. It only downloads an update after you confirm. Clear **Automatically check for updates at startup** to use manual checks only. The setting and the last successful check time are saved in `%LOCALAPPDATA%\SoundHitch\updates.json`. An offline check does not interrupt audio routing.

Keep the portable in a writable folder with enough room for the download and a temporary copy of the current app. If Windows blocks the replacement, close any other copies and check the folder permissions. If recovery cannot finish, keep the `previous.exe` backup at the path shown in the warning.

### Start with Windows

In **Settings**, select **Start SoundHitch with Windows** to launch it in the notification area when you sign in. This is off by default and applies only to your Windows account. Clear the checkbox to disable it. Changes are saved immediately.

If you move or rename the portable executable, clear the checkbox and select it again from the new location. If Windows has disabled SoundHitch under **Startup apps**, re-enable it there too.

### Remember routing state

**Settings → Remember routing state** is on by default. The first launch after installation or an upgrade from v1.0.4 starts paused. After you choose **Start routing** or **Pause routing**, SoundHitch saves your choice immediately in `%LOCALAPPDATA%\SoundHitch\routing.json`. It applies on the next launch, whether you open SoundHitch yourself or start it with Windows.

Clear the checkbox to always start paused. Changing this option leaves the current session alone. **Exit** restores temporary output changes and keeps your startup preference. Removing the last rule clears automatic resume. If the saved state or rules cannot be read, SoundHitch starts paused.

If Windows is still detecting audio devices, SoundHitch waits for a usable output and retries automatically. A missing device uses the Windows default when available. SoundHitch keeps the saved assignment and switches back when the device returns.

After sleep, SoundHitch reconnects to Windows audio and window notifications. It checks the display twice again before applying a display rule. Paused routing stays paused. If a device disappears during an output switch, SoundHitch checks both Windows audio preferences on the next attempt. Manual changes in the volume mixer take priority.

### Global keyboard shortcuts

Open **Settings → Configure shortcuts**, select **Enable global shortcuts**, then choose **Save**. Shortcuts are off by default. They work while SoundHitch is running, even when another app has focus or the main window is closed to the tray.

| Action | Suggested shortcut |
| --- | --- |
| Open or restore SoundHitch | Ctrl + Alt + S |
| Start or pause routing | Ctrl + Alt + R |
| Next profile | Ctrl + Alt + Right Arrow |
| Previous profile | Ctrl + Alt + Left Arrow |

Profiles cycle in the order shown in **Profiles**, wrapping at either end. Create a second profile to use these actions. Profile changes follow the same rules as the tray menu, including the prompt for unsaved display edits. Shortcuts are suspended while a SoundHitch dialog is open.

Choose two or three modifiers from Ctrl, Alt and Shift, then a letter, number, arrow or F1 through F11. Choose **Off** for an individual action. **Reset keys** restores the suggested combinations. Clearing **Enable global shortcuts** releases all combinations on save and keeps your choices.

SoundHitch checks for duplicates and shortcuts Windows cannot register. If saving fails, the previous shortcuts stay in effect. At startup, available shortcuts still work if another app has claimed one. Open **Settings** to see which combination failed, change it or save again to retry. Windows may allow global shortcuts that override local app commands or AltGr characters, so choose combinations you do not use for typing.

The shortcuts apply to all profiles and are saved in `%LOCALAPPDATA%\SoundHitch\shortcuts.json`. **Exit** releases them.

### Routing profiles

Open **Profiles** to keep separate routing rules for different activities. The title bar identifies the active profile. The list shows how many displays and apps have saved outputs in each profile.

- Select **New** to start with empty rules or **Duplicate** to copy the selected profile. Pick a suggested name such as Work, Gaming or Multimedia, or type your own. The new profile becomes active.
- Select a row and choose **Use profile**, double-click the row, or right-click the tray icon and choose **Profiles**. The check mark identifies the current profile. SoundHitch remembers the selection after you exit.
- Edit the active profile in **Displays**, **Apps** or **Overview**. For example, duplicate your usual setup as **Work** and give your meeting app a fixed headset output. Changes to Work leave the original profile intact.
- **Rename** keeps the rules. **Delete** asks for confirmation and keeps at least one profile. Deleting the active profile selects the first remaining profile.

While routing is paused, switching profiles leaves audio alone until you start routing. Selecting an empty profile pauses routing. A followed window is temporary and clears on a profile switch. **Start SoundHitch with Windows** and **Remember routing state** apply to all profiles.

On upgrade, **Default** uses your existing display assignments and fixed app outputs. The first profile or rule change saves the profiles and active selection together in `%LOCALAPPDATA%\SoundHitch\profiles.json`. The previous `outputs.json` and `exceptions.json` files stay intact. If SoundHitch cannot load the profiles, it starts paused and protects the file from edits. Check the file or restore a backup and restart SoundHitch.

### Quick routing

In **Overview**, select **Route…** on an app or press **Enter** on its row. The check mark shows the current rule. Changes affect all audio sessions from that executable. While paused, changes take effect when you start routing.

- Choose a device or **Windows default output** to save a fixed output and stop following a window.
- Choose **Follow a window…** to resolve a conflict between displays. Select a window from that app to replace its fixed output. When the window closes, automatic routing resumes.
- Choose **Automatic by display** to clear both overrides. Set up display outputs in **Displays** first. If the windows still span conflicting displays, the app keeps its current output.

If Windows cannot identify the executable, the route action is unavailable.

### Build from source

From the repository root with the .NET 10 SDK installed, run:

```powershell
.\scripts\Install-Desktop.ps1
```

The script runs the routing checks, builds the Windows x64 executable, and updates the **SoundHitch** desktop shortcut to the installed build. Use that shortcut for everyday use. If an older instance is running, select **Exit** in its notification area menu before opening the shortcut. This restores its audio output changes.

Upgrading from DinamicScreenSound? SoundHitch imports your saved display outputs and app exceptions on first use. Existing SoundHitch settings take precedence.

## Test a development build

From a Windows 11 desktop session, run a development build from the checkout:

```powershell
dotnet run --project src/SoundHitch -- tray
```

Open the SoundHitch window by clicking its notification area icon or choosing **Open SoundHitch** from its menu. If Windows hides the icon, open the notification area overflow. The window has six tabs:

- **Overview** shows live audio routes by app. Select **Start routing** or **Pause routing** to control it.
- **Displays** lets you choose an output for each display. Select **Save display outputs** to save the changes to the active profile.
- **Apps** lets you choose a window to follow or give an application a fixed output.
- **Sessions** compares each active audio session's configured output with the device Windows reports, even while routing is paused.
- **Profiles** lets you create and switch between sets of display and app rules.
- **Settings** controls launch at sign-in, whether SoundHitch remembers the routing state, global keyboard shortcuts and updates. Development builds can check for releases. Installation requires the single-file desktop build.

In **Displays**, select **Identify displays** or press **Alt+I** to show a large number on each screen for four seconds. Match that number to the display's output selector. Select **Identify displays** again after connecting or repositioning a monitor to refresh the rows and keep your pending choices.

Look for the blue monitor icon. A waveform indicates active routing, and pause bars indicate paused routing. The tooltip gives the status in text.

An app keeps its current output while its windows span different displays. When that prevents a switch, **Overview** explains why and offers **Choose a window to follow**. You can also move the app's windows onto the same display to resume automatic routing. If an assigned device is unavailable, routing uses the Windows default output. **Pause routing** keeps the current outputs. Closing the window returns you to the notification area. **Exit** in the tray menu restores changes for apps that are still running and preserves any manual output changes made in Windows.

## Check an app’s audio route

Open **Overview** while an app is playing audio. Each row shows the app’s icon and name, its display number, the output Windows reports and a status. In a narrow window, display numbers appear below the app name. The panel uses the executable name and a generic icon when it cannot load app details.

**Display rule**, **Fixed output** and **Followed window** identify the rule that matches the current output. While paused, you can compare routes without changing them. **Different output** means the actual device differs from the rule. Check **Sessions** to see both devices.

Some players keep using the previous device after Windows accepts a new preference. If **Different output** persists, check the app’s own output selector and restart the app if needed. SoundHitch reports the device Windows observes for the session.

SoundHitch groups processes from the same executable. If the app has several active outputs, the row lists each device once. A **Display conflict** takes priority over **Multiple outputs** so you can see when choosing a window would resolve the conflict.

## Monitor audio sessions

Open **Sessions** and play audio in an app. Each row shows the executable, audio process ID, display number, configured output, actual output and status. An app with multiple active streams can appear more than once. A browser's audio process can differ from the process that owns its window.

When connected outputs have the same name, **Sessions** and the device selectors use the same numbered labels, such as **HDMI #1** and **HDMI #2**. These numbers distinguish audio devices. The **Display** column uses the screen numbers shown by **Identify displays**.

Both live views share the router’s session data. While routing is paused, you can still inspect sessions in **Overview** and **Sessions**. Switching to another tab, minimizing the window or closing it to the tray stops these checks and releases the audio and window subscriptions.

| Status | Meaning |
| --- | --- |
| Matches | The session is on the configured device. A Windows default rule uses the current default device for comparison. |
| Different output | Windows still reports another device. This can happen during a switch or while routing is paused. |
| Display conflict | The app spans displays and has no single target. Choose a window to follow in **Apps** or assign a fixed output. |
| Using default | The saved device is unavailable and Windows reports the session on the default device. |
| No assignment / No window / Waiting for window | The app has no applicable rule, no visible window or no stable display yet. |

An unavailable saved device is labeled **Unavailable device**. If Windows cannot identify a process, the session still shows its process ID and observed output. A dash means there is no single display or configured output to report.

### Background activity

SoundHitch reacts to Windows notifications when playback starts or stops, audio devices change, or a window moves between screens. It groups bursts of events and checks a new display twice before routing audio. Editing a rule, switching profiles or resuming routing also requests a fresh reading.

To recover from missed notifications, SoundHitch checks every 2.5 seconds in the background and every second with a live view open. If it cannot subscribe to notifications, it checks every 250 ms until notifications are available. These intervals apply to the tray app. The console diagnostics use their own sampling intervals.

## Follow a specific window

In **Apps**, select **Choose a window to follow**, select a window, and choose **Follow window**. While routing is active, all audio from that app follows the selected window even if its other windows are on different displays. The audio stays on its current output while the selected window is minimized or being moved.

The choice expires when the window closes or SoundHitch exits. To clear it sooner, select a window from the same app and choose **Use automatic routing**. Fixed app outputs take priority.

## Set a fixed output for an app

In **Apps**, select **Set a fixed output**. Pick an application from the list or use **Browse** to select its `.exe`. Choose a fixed audio output and select **Save**. While routing is active, the fixed output takes priority over display routing, including for apps playing in the background. If the fixed device disconnects, the app uses the Windows default output and returns to the fixed device when it reconnects.

A fixed output applies to the whole application. For example, a rule for `brave.exe` applies to its calls, tabs, and windows. Choose **No fixed output** to let the app use window and display routing again. Rules are saved in the active profile.

Use **Ctrl+Tab** to switch tabs and **Tab** to reach the controls. Use the **Arrow** keys to change a selection and **Alt+S** to save. In the app dialogs, press **Esc** to cancel. Use the Windows notification area to reach the tray menu with a keyboard or screen reader.

To produce a portable desktop executable for Windows x64:

```powershell
dotnet publish src/SoundHitch -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DesktopBuild=true -o src/SoundHitch/bin/desktop/win-x64
```

## Console diagnostics

```powershell
dotnet run --project src/SoundHitch -- list
```

The read-only inventory shows the primary display, display coordinates, and the default Windows audio output.

## Test an output switch

Play audio in an app, find its audio session PID with `sessions`, and choose the exact name of another output from `list`.

```powershell
dotnet run --project src/SoundHitch -- sessions
$audioPid = 12345 # Replace with the PID of the active audio session.
dotnet run --project src/SoundHitch -- probe $audioPid 'Exact output name'
```

Keep the app open during the test. The command attempts to move its active session, measures the time until it detects audio on the target output, and restores the original preference before measuring the switch back. Press `Ctrl+C` to cancel.

Per-app routing uses an internal Windows interface. The measurement depends on the app opening its stream on the new output and continuing to play audio. [Core Audio](https://learn.microsoft.com/en-us/windows/win32/coreaudio/core-audio-interfaces) · [Application audio policy reference](https://github.com/File-New-Project/EarTrumpet/blob/master/EarTrumpet/Interop/MMDeviceAPI/IAudioPolicyConfigFactoryVariantFor21H2.cs)

## Follow a window from the console

To test with Brave, keep a single browser window open and play a video. Find the PID of the window and the PID of its audio session. Brave can use separate processes for each.

```powershell
Get-Process brave | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object Id
dotnet run --project src/SoundHitch -- sessions

$windowPid = 12345 # Replace with the window PID.
$audioPid = 67890 # Replace with the audio session PID.
dotnet run --project src/SoundHitch -- follow $windowPid $audioPid 'Primary display output' 'Secondary display output'
```

Replace the output names with those shown by `list`. Move the window to the other display and back while the video plays. In the console, press `Enter` or `Ctrl+C` to restore the previous output before closing Brave.

In the initial Windows 11 test, Brave kept playing while its audio switched from Realtek to the external display and back in under a second per switch. A second session stayed on Realtek. Exiting with the window on the second display restored Brave’s original output.

## Contributing

Use English for code, documentation, and commit messages. Use the `type(scope): summary` format for commits.

Run the routing checks with `dotnet run --project tests`.

Update tests use local HTTP fixtures and temporary files to cover version ordering, invalid assets, cancellation, integrity checks and rollback. For a stable release, publish the Windows x64 single-file desktop build as **SoundHitch-win-x64.exe** under a tag matching the three-part project version, such as `v1.0.10`. The updater requires the GitHub release asset's SHA-256 digest. Keep the restart acknowledgement in future builds so the previous version can detect a successful startup.

### Verify recovery and live routing

The test suite uses temporary settings and an in-memory mixer for disconnects, interrupted writes, manual overrides and profile changes. It simulates suspend and resume notifications without putting Windows to sleep. Native shortcut checks use test-owned windows and release the shortcuts on exit.

To verify a real output switch, connect two displays and two audio outputs. Exit any running tray instance. Run `dotnet run --project src/SoundHitch -- list`, then pass the exact name of a unique non-default output.

```powershell
.\scripts\Measure-Routing.ps1 -VerifyOutput 'Name of the second audio output'
```

This optional check moves a silent WASAPI player to the second display. Only the test player receives a temporary output preference. The check verifies the actual session device, restores both Windows audio roles and checks playback on the original device. The player follows the default endpoint Windows reports for its process. Other players can respond differently.

### Measure routing performance

Use a Windows desktop with an active audio output, the .NET 10 SDK and the Git tags below. Run the tests in sequence with the same applications open. A second display enables the window movement test.

```powershell
foreach ($revision in 'v1.0.0', 'v1.0.7', 'v1.0.8', 'current') {
    .\scripts\Measure-Routing.ps1 -Revision $revision -Seconds 25
}
```

The script builds each revision with private settings and replaces the output change with a timing marker. A separate process plays silence. After a warm-up, the script counts routing samples, CPU time for the tray process and managed allocations during steady playback. It then measures ten programmatic window moves and ten playback transitions. Movement timing ends when the router decides which display to use. It excludes Windows switching devices and the time until sound becomes audible. Finally, the script pauses routing, checks that scans stop and resumes it.

One Windows 11 run with two displays and three audio outputs produced the following results. The first three measurements cover 25 seconds of steady playback. The last two are medians. Background activity, drivers and other audio sessions can affect the results.

| Measurement | v1.0.0 | v1.0.7 | v1.0.8 |
| --- | ---: | ---: | ---: |
| Routing samples | 146 | 145 | 12 |
| Process CPU time | 3,625 ms | 2,281 ms | 531 ms |
| Managed allocation rate | 203,580 B/s | 206,097 B/s | 8,157 B/s |
| Window move to routing decision | 291 ms | 290 ms | 162 ms |
| Playback change to session detection | 113 ms | 121 ms | 61 ms |

## License

[MIT](LICENSE)
