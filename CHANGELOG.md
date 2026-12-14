# Changelog

All notable changes to BT Charge Indicator are documented here.

## 2.0.1 - 2026-12-14

- Read battery levels directly from UGREEN Studio Pro (HP206) over Bluetooth and record when the headphones respond. Windows remains the fallback when direct reading is unavailable.
- Keep available Windows battery levels in color while devices are connected, even when the percentage stays the same. Diagnostics, history and alerts still distinguish confirmed measurements from undated values.
- Show the last known percentage for disconnected devices in the expanded panel and flag failed reads even when no previous value exists.

## 2.0.0 - 2026-12-13

- Right-click a tray icon for up to three connected devices, battery details, History and the widget switch. Separate icons put their own device first.
- See individual battery rings and charging indicators for supported earbuds and cases.
- Click a device in the panel to open its settings. Check the latest charge, reading source and measurement time there.
- Pin a movable battery widget to the desktop, switch to a compact view and restore its position on startup.
- Review up to 90 days of local history, compare earbud discharge rates, filter rising and falling intervals and estimate time to full.
- Opt into a 30-minute runtime warning and a 15-point earbud imbalance alert. Schedule quiet hours and choose a Windows alert sound per device.
- Add Forest, Plum and Dawn themes alongside the existing choices.
- Add Simplified Chinese throughout the app, based on [kewell6688’s translation](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/pull/12).
- Keep existing device preferences, history and keyboard shortcuts.

### Bluetooth and performance improvements since 1.13.0

- Prefer the responsive framed CMF battery channel and leave time to try an alternate service after an earbud docks. Retry a failed reading once after eight seconds.
- Reuse tray icons while the visible charge, style and colors stay the same. Build hidden menu updates on demand.
- Recheck reading freshness and gaming mode when due. Cancel outstanding gaming requests on disconnect.
- Read BLE Battery Level Status when a Battery Service has no usable Battery Level. Ignore absent batteries and missing percentages.
- Apply exact Fast Pair matches to multiple headsets at once. Limit cached AirPods and Fast Pair broadcasts to 64 addresses per provider.

## 1.13.0 - 2026-12-12

- Set individual device polling intervals of 30 seconds, one minute or five minutes, or inherit the global interval.
- Enable Ctrl+Alt+B to toggle the panel and Ctrl+Alt+R to refresh all devices.
- Download verified stable updates from the tray. Automatic installation on exit is opt-in for standalone copies. Keep the previous EXE as a backup.
- Generate WinGet manifests from the published x64 executable.

- Choose the low, medium and high charge colors in Appearance. Restore the original colors with Reset.
- Enable full charge notifications for devices and individual earbuds or cases. Alerts require an observed transition to 100%.
- Recognize Bluetooth SIG left and right Battery Service descriptors when a BLE accessory omits text labels.
- Separate GATT reads and battery alert logic from the main scanner and tray controller.

## 1.11.0 - 2026-12-12

- Export the visible history to CSV without device identifiers or clear one device's entire timeline.
- Refresh Nothing/CMF charge on every scheduled poll and allow a one-minute scan to complete before readings expire.
- Restore preferred tray priority when the same device returns and show the reading source in the tooltip.
- Warn when settings cannot be saved and log storage errors.
- Add a Russian guide, device compatibility table and structured issue forms.

## 1.10.0 - 2026-12-12

- Added a light and dark device panel with component readings, gaming mode, refresh and collapsible disconnected devices.
- Redesigned settings with sidebar navigation, tray icon previews and a shared system, light or dark theme for the panel and menus.
- Added an opening animation that respects Windows animation preferences.
- Added seven days of local charge history with graphs for individual devices and earbud components.
- Added an estimated runtime based on recent discharge and per-component charging indicators for supported TWS reports.
- Added an option to ignore charging cases in the tray and a fallback for unavailable preferred devices.
- Excluded disconnected devices from the tray charge and matched the tooltip to the displayed reading.
- Added device icons, component readings and hover pause to connection cards, plus optional quiet mode and low battery sound control.
- Added optional gaming mode controls for supported Nothing/CMF and UGREEN Studio Pro headphones.

## 1.9.0 - 2026-12-04

- Choose a low-battery warning threshold for each device or let it inherit the global threshold.
- Show separate tray icons for up to three selected devices while they are connected.
- Identify a last-known charge by its gray percentage, dashed underline, and “Last known” tooltip.
- Copy an anonymized device report to the Windows clipboard.
- Restore paired Bluetooth Classic and BLE scans on systems where Windows rejected optional device properties.

## 1.8.0 - 2026-10-11

- Added English and Russian translations for tray menus, connection cards, dialogs, diagnostics, and Windows notifications, including snooze and dismiss actions.
- Added a saved language menu with automatic Windows language detection and immediate manual switching without restarting the app.
- Defaulted to Russian for Russian Windows UI languages and English for other languages; preserved existing settings and custom device names.
- Repainted active connection cards when switching languages without interrupting the notification queue.

## 1.7.1 - 2026-10-11

- Delayed low-battery notifications until the connection/disconnection card queue finishes, preventing a warning from covering a connection card from the same scan.
- Rechecked current device state, charge, threshold, and notification settings before showing a deferred warning.
- Prevented deferred warnings from appearing while the app exits.

## 1.7.0 - 2026-10-11

- Added animated connection/disconnection cards with device names and available battery levels in the LightShaper black, white, and purple palette.
- Cards slide and fade in without taking focus, close after four seconds, and respect the Windows animation setting.
- Added a saved on/off setting and a preview under the tray's connection menu.
- Kept startup silent, combined Classic/BLE endpoints, and suppressed notifications for hidden devices, unknown readings, and failed scans.

## 1.6.0 - 2026-10-11

- Added automatic refresh when paired Bluetooth devices connect, disconnect, appear, disappear, or report a battery change.
- Added a fresh GATT reading on connection and a follow-up scan after five seconds for delayed battery reports.
- Coalesced duplicate device notifications and retained pending refreshes while a scan is running.
- Reused tray style preview bitmaps across menu rebuilds and disposed them safely when settings change or the app exits.
- Added a quick guide to headset gaming mode and Windows Bluetooth LE Audio.
- Retained all ten tray styles and the black, white, and purple application logo without a corner signature.

## 1.5.1 - 2026-10-11

- Added a black, white, and purple application logo combining a battery and Bluetooth symbol, with no corner signature.
- Added the logo to the executable, Start menu shortcut, tray menu header, rename dialog, and README.
- Added editable SVG sources and a script to regenerate PNG assets and the Windows icon at ten sizes.

## 1.5.0 - 2026-10-05

- Added eight tray icon styles: ring, segmented ring, bars, vertical battery, minimal numbers, capsule, gradient, and gauge, bringing the total to ten.
- Added icon previews alongside style names in the tray menu.
- All styles follow the configured low-battery warning threshold and distinguish unavailable readings from an empty battery.
- Preserved saved style selections, including the original percentage and battery styles.

## 1.4.1 - 2026-10-05

- Fixed low-battery notification banners staying on screen until manually dismissed; they now use the standard Windows timeout while retaining snooze and action buttons.

## 1.4.0 - 2026-08-09

- Added separate left, right, and charging case levels for Nothing and CMF earbuds over their RFCOMM companion protocol.
- Added generic Google Fast Pair battery advertisement support for compatible TWS earbuds.
- Added support for labeled multiple-instance BLE GATT Battery Services.
- Component levels now appear in quick summaries, diagnostics, tooltips, and low-battery notifications.
- Added protocol parser tests for Fast Pair and current/legacy Nothing battery frames.

## 1.3.0 - 2026-08-09

- Fixed missing check marks for low-battery notifications and Windows startup settings.
- Added a configurable low-battery threshold that also controls the tray icon warning color.
- Added per-device renaming, visibility, tray icon, and notification settings.
- Added separate left, right, and charging case levels for supported AirPods readings.
- Added device diagnostics with connection, battery source, address, and container details.
- Added native Windows notifications with snooze and action buttons, with a tray balloon fallback.
- Added optional automatic and manual GitHub release checks.

## 1.2.0 - 2026-07-19

- Added AirPods battery detection from Apple Continuity Bluetooth LE advertisements.
- Enlarged percentage digits for better tray readability.
- Added a persistent tray icon style option: percentage or smartphone-style battery.

## 1.1.0 - 2026-07-19

- Added battery detection for Sony PlayStation DualSense and DualSense Edge controllers over Bluetooth HID.

## 1.0.2 - 2026-07-14

- Added HFP/PnP battery detection for Bluetooth headphones and earbuds.
- Added battery readings for devices such as CMF Buds Pro 2.
- Combined Windows device properties, PnP data, and BLE GATT Battery Service.
- Fixed paired Bluetooth devices being incorrectly filtered out on Win32.
- Fixed invalid property queries that could prevent device enumeration.
- Added timeouts for unresponsive BLE GATT devices.

## 1.0.0 - 2026-07-14

- Initial Windows system tray application.
- Bluetooth Classic and BLE device discovery.
- Dynamic battery percentage tray icon.
- Configurable refresh interval, low battery notifications, and Windows startup.
