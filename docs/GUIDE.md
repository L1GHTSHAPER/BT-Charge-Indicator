# User guide

[Quick start](../README.md) · [Device compatibility](COMPATIBILITY.md)

## Tray and appearance

By default the icon shows the lowest available charge among connected devices. Hover to see the source. A question mark indicates no eligible reading. **Settings → Devices** lets you prioritize a device. If it disconnects, the icon falls back to other devices. Priority resumes when the same device key returns. **Appearance** controls the panel theme, case inclusion and optional individual device icons. Ignoring a case affects tray readings only.

The app theme follows Windows by default. Selecting Light, Dark, Forest, Plum or Dawn under **Settings → Appearance** overrides it for the flyout, settings and context menus. The panel skips its opening animation when Windows client animations are disabled.

In the 2.0 preview, click the device card to jump to **Settings → Devices** with that device selected. The reading below its name includes the source and local measurement time when available. The gaming switch remains a separate control.

![Theme selection and tray appearance in the 2.0 preview](settings-light.png)

### Desktop widget

Use **Desktop widget** from the tray menu or settings. Drag its header to move it, click the pin to keep it above other windows and use the close button to hide it. The widget remembers its position and supports a compact view. Click a device to open its settings. A gray value prefixed with ~ is a previous reading. The widget uses the same device scans as the panel.

### Charging and runtime

When a compatible report includes charging flags, the panel shows the state separately for each earbud and the case. Missing flags stay unknown. Disconnected devices and last-known percentages do not indicate live charging. The flags come from [Google Fast Pair](https://developers.google.com/nearby/fast-pair/specifications/extensions/batterynotification), [Nothing/CMF companion packets](https://github.com/SoaOaoS/something-x/blob/main/nothing_app/protocol.py) and [AirPods proximity advertisements](https://github.com/f-fritz/ha-airpods-bridge). Availability varies by firmware and connection state.

![Component charging indicators in the 2.0 panel](battery-panel-dark.png)

Open the graph icon or **Settings → History** to see the last hour, day, 7 days, 30 days or 90 days. Hover over a measurement to read its time and value. Each device has its own timeline. The app records new measurements locally and leaves gaps between sessions. Windows properties without timestamps may only produce a measurement when the value changes.

Runtime is an estimate at the recent discharge rate. It needs at least 15 minutes of measurements and two drops totaling three percentage points or more. For earbuds it uses the lower available earbud charge, excluding the case. Charging, rising levels, stale measurements and session changes interrupt the estimate.

The summary covers the selected period. Average drain uses percentage points lost per observed hour and excludes charging and gaps. Last run is the most recent continuous discharge segment, possibly only part of a cycle. The graph can show all levels or just rising or falling intervals. The summary and CSV still use the entire selected period.

Time to full uses a recent rise of at least three percentage points over at least five minutes and two increases. It uses the lower available earbud level and excludes the case. This estimate may change as charging slows down. Measurements are stored locally for up to 90 days. Older versions cannot recover measurements already pruned.

![History screen with sample earbud and case measurements](charge-history.png)

### Export or clear history (1.11)

In **Settings → History**, select a device and time range. Scroll below the chart for **Export CSV**. The file includes all samples in the selected period with UTC timestamps, charge levels, charging flags, source and session boundaries. Empty fields indicate unknown values. Device names and addresses are omitted.

**Clear device history** asks for confirmation and clears all periods for the selected device. Preferences and the last known reading are stored separately. Recording resumes with the next new measurement.

### Gaming mode

For compatible connected Nothing/CMF headphones and UGREEN Studio Pro (HP206), use **Gaming mode** in the device panel. The current mode is read on connection and refreshed in the background every 30 seconds; opening the menu does not start a blocking read. A click takes priority over a periodic read, performs a fresh check and verifies the mode after switching. A confirmation appears only after the headphones report the requested state. Device submenus also contain a direct switch, **Enable gaming mode on connection**, and **Refresh gaming mode status**. The automatic setting is saved per device and also applies when the app starts with headphones already connected; a manual toggle leaves it unchanged. When the current mode is unknown, the quick action reads it and attempts to enable low latency. Unsupported firmware or a busy companion connection may prevent control. This controls the headphones' firmware mode; latency still depends on the PC's audio path and Bluetooth connection. It does not select a Windows audio codec. Compare an immediate game action with its sound to evaluate delay; normal music playback is not a latency measurement.

### Language and notifications

Automatic mode follows Russian or Chinese Windows display languages and defaults to English otherwise. Select **Language → Automatic (Windows), Русский, English or 简体中文** under **Settings → General** to choose a language. The selection is saved and applies immediately to menus, dialogs, new Windows notifications, and active connection cards. Device names stay as you entered them. Windows owns the generic buttons in its standard message boxes.

Choose a style from **Tray icon style / Вид значка в трее** under **Settings → Appearance**. The selection is saved automatically. A question mark indicates an unavailable reading.

![Ten tray icon styles on dark and light backgrounds, at 32 and 16 pixels](tray-icon-styles.png)

### Smart alerts

Under **Notifications**, enable either a warning at 30 minutes of estimated runtime or a 15-percentage-point difference between earbuds. Both require a current reading. The imbalance check skips charging and missing earbuds. A warning can repeat after the estimate exceeds 35 minutes or the gap drops below 10 points. Quiet hours use the local clock and can cross midnight. Equal start and end hours pause alerts all day.

Under **Devices**, choose a Windows notification sound for each device or silence it. Turning off the global battery sound overrides these choices. Actual sounds depend on Windows settings.

### Tray colors and full charge alerts

Choose **Settings → Appearance** and click **Low**, **Medium** or **High** to pick a color. Click **Reset** to restore red, amber and green. Each icon uses the device’s warning threshold. Medium covers the next 20 percentage points. For a 20% threshold the bands are 0–20%, 21–40% and 41–100%. Last-known readings keep their gray tile and dashed underline.

![Three tray color buttons and reset](tray-colors.png)

Under **Settings → Notifications**, enable **Notify when charge reaches 100%**. The app looks for a rise from below 100% within a single connection to a visible device. It tracks each reported component separately. A device already at 100% on startup or reconnect stays quiet. The notification follows the same sound and fullscreen preferences as low charge alerts.

### Connection cards

On first run, the app creates a Start menu shortcut for itself so Windows can display native notifications. Moving the portable executable is supported; the shortcut is refreshed on the next launch.

Connection cards appear in the lower-right screen corner, slide and fade in, and close automatically after four seconds. They preserve focus, respect Windows' animation setting, and combine Classic/BLE endpoints into one device notification. Hidden devices and failed scans do not produce cards. Hover to pause a card. **Settings → Notifications** includes card previews, battery warning sound and an optional quiet mode for fullscreen games and presentation mode as reported by Windows. Low battery warnings are re-evaluated on the next scan after quiet mode ends.

![Connection and disconnection animation preview](connection-animation.gif)

When a connection also reports low battery, the Windows warning waits until the connection cards have closed. Device state, charge, and notification settings are checked again before showing the warning.

If Windows assigns a new identifier after re-pairing, select the device again under **Settings → Devices**.

### Tray settings and compatibility

The single tray icon prefers current readings. When only an old or undated value is available for a connected device, a gray percentage with a dashed underline and a **Last known** tooltip identifies it. A preferred device takes priority while it is connected and has a reading. An unchanged Windows/HFP value can remain last known throughout a connection.

Enable **Separate device icons** under **Settings → Appearance**. By default this shows up to three connected devices reporting a battery. To specify which devices to show, right-click the tray icon and open **All devices → Choose up to three devices**. Each connected selection gets an icon, including a neutral icon if it has no level. Disconnected selections retain their place in settings. With no connected selections one neutral menu icon remains. Turn off separate icons to return to the previous single-icon selection. Each device menu also lets you inherit the global warning threshold or override it.

## Right-click menu

The first three connected, visible devices appear at the top. The preferred device comes first in single-icon mode. In separate-icon mode the clicked device takes priority. The badge uses the tray's case setting, and the component line still shows any reported case level. Hover over a shortened name to see the complete label.

Open a device submenu for **Device settings**, **Rename** or **Device diagnostics**. **All devices** includes disconnected devices, the hidden-device list and tray icon options. **History**, **Refresh battery levels** and the widget switch are on the first level. Under **More**, open Windows Bluetooth settings, check for updates or view app information. Available and pending updates appear on the first level.

## Polling and shortcuts

In **Settings → Devices**, select a device and set **Refresh interval** to 30 seconds, one minute, five minutes or the global interval. Windows device discovery and passive advertisement listeners remain shared. The app skips scheduled reads for devices whose interval has not elapsed. A manual refresh or connection change can update readings sooner.

In **Settings → General**, enable **Ctrl+Alt+B** to toggle the panel and **Ctrl+Alt+R** to refresh devices. If another program has claimed either shortcut, both remain off.

## Portable updates

On startup and about once a day the app checks GitHub for a stable release. In **Settings → General**, you can disable checks or opt into automatic downloads and installation on exit. You can also request an update from the tray menu. Keep the standalone file named BTChargeIndicator.exe in a writable folder. WinGet-managed copies should be updated through WinGet.

The app checks the executable against the release asset size, SHA-256 digest and version. A missing digest leaves manual download available. Cancel any pending replacement from the tray menu before exiting. On normal exit the app rechecks the file and keeps the original as BTChargeIndicator.exe.VERSION.bak in the same folder. Start the EXE again to run the new version. To roll back, close the app, move the new EXE aside and restore the backup under its original name.

## Reading freshness

Freshness starts at receipt of the report. Nothing/CMF readings last 75 seconds, Fast Pair advertisements 2 minutes, AirPods advertisements 10 minutes, and uncached GATT and DualSense HID readings 5 minutes. Windows property, HFP and PnP snapshots have no measurement timestamp. A change within the current connection qualifies for 5 minutes. Repeated snapshots retain their original time. Disconnecting, sleep, Bluetooth off and restarting the app invalidate freshness. The device menu can still show the last known value and diagnostics retain its timestamp. Only current readings can trigger low battery warnings.

The 75-second limit allows the default one-minute refresh to finish. Scheduled and manual scans bypass the 45-second Nothing/CMF cache used for bursts of device events. With a five-minute interval the icon can go gray between scans.

## Privacy

BT Charge Indicator processes Bluetooth device data locally and does not collect analytics or send device information. When update checks are enabled, the app contacts the GitHub Releases API. Requested updates download from GitHub release assets. Disable automatic checks in **Settings → General**.
