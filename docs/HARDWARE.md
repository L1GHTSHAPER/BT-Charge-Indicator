# Windows smoke checklist (hardware verification pending)

Run the Release EXE on Windows with the indicated device paired. Record Windows build, adapter model and device firmware alongside each result.

| Check | CMF Buds Pro 2 | DualSense over Bluetooth |
|---|---|---|
| Cold start and restart | Inspect source and time. Compare reported left/right/case with the companion app when available. Missing components stay blank. | Confirm the controller is connected over Bluetooth. Check the single reported charge and source. |
| Sleep and resume, then radio off/on | Old charge must be marked last known until a new report. No low warning from cache. | Repeat with controller connected before sleep. Check that an old HID report never becomes current on resume. |
| Disconnect and reconnect | Prioritize the buds, disconnect them with the controller still connected, and confirm the icon and tooltip switch to the controller. Reconnect and inspect the next measurement. | Repeat with the controller prioritized and buds connected. |
| Separate icons | Select both devices, restart and disconnect each in turn. Verify icon count, names and menu access. | Check the same sequence and the neutral menu icon after both disconnect. |
| Alerts | Set a device threshold, compare with global inheritance, disable alerts and exercise snooze on a fresh low report when available. | Repeat with a different threshold. Record an untested case if a suitable level is unavailable. |

Availability of per-component reports depends on the device, firmware and transport. The controller exposes a single battery, while the buds may provide separate components. This checklist records expected behavior for a future hardware run.

## UGREEN Studio Pro (HP206) verification for 2.0.1

On Windows build 26300, the read-only device info query returned the same battery percentage as Windows PnP. A second scan confirmed the UgreenRfcomm source. The running app recorded the response time. Adapter model and headset firmware were unavailable. Automated tests cover Windows fallback and invalid replies.

## Additional checks for 1.11

- Leave CMF buds connected through three one-minute refreshes. Watch for a gray icon between successful polls and verify the source in the tooltip.
- Disconnect and reconnect the preferred device while a second device has a lower charge. Confirm priority returns with the same identifier.
- Use a disposable test profile with two devices. Export the last hour and compare the UTC rows to the chart. Cancel clearing once, then confirm and restart. Check that only the selected history was cleared.

## Additional checks for 1.13

- Choose three colors. Verify the preview, a single icon and two separate icons, then restart and try Reset. Check that a last-known reading looks gray.
- With full charge notifications enabled, connect a device at 100%. Expect silence. On a later rise to 100%, expect one alert per completed component. Repeat with a fullscreen app in quiet mode.
- On a BLE device with separate Battery Service instances and SIG left/right descriptors, compare each side against the companion app. Record the model, firmware and Windows build.
- Enable hotkeys. Check panel visibility and manual refresh, then disable them and verify the shortcuts are released.
- Configure a mouse for five minutes and headphones for 30 seconds. Confirm a headphone poll leaves the mouse timestamp unchanged. Reconnect the mouse before its deadline.
- In a disposable portable folder test cancellation, a normal update and backup restoration with two consecutive releases.

## Additional checks for 1.14

- Leave the tray idle with one and three icons. Let a reading expire, then refresh with the same percentage. Check the gray underline and tooltip in both directions.
- Rename a device without changing its level. The tooltip and the first right-click menu should show the new name. Repeat after changing the language and palette.
- Reconnect a headset during a gaming mode read. The new connection should only show its own result.
- With two Fast Pair headsets, compare both component readings with their companion apps and check that unmatched reports stay unassigned.
- On an accessory with Battery Level Status and no readable ordinary level, look for GATT Status in the tooltip. Compare the percentage to the device. Record unsupported hardware as untested.

## Additional checks for 2.0

- From a card, open the device page with settings closed and already open. Verify the selected device, source, timestamp and remembered overrides.
- Dock either CMF earbud and inspect the separate charge rings. An unavailable part shows a dash. A previous reading should have no live charging symbol.
- Use the gaming switch without opening device settings. Check the History shortcut, keyboard focus, scrolling and Esc in both languages.
- Check the three appearance previews at 100%, 125% and 150% display scaling. Reopen the panel after changing themes.

- Drag and pin the widget, restart, remove a secondary monitor, hide the widget and restore it from the tray.
- Verify the long-range chart on a profile with older samples and compare filtered views with the full CSV for that period.
- Try quiet hours across midnight, per-device Windows sounds and both smart alerts with current readings. Confirm silence for stale data.
- Exercise all six themes and switch between Russian, English and Simplified Chinese with the widget open.
- Right-click the second and third tray icons and check the first device in each menu. Open a submenu through a refresh and change a toggle. Try a long device name, a missing reading, keyboard navigation and Windows high contrast.
