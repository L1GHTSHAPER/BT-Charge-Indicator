<p align="center">
  <img src="Assets/logo.png" width="128" height="128" alt="BT Charge Indicator logo" />
</p>

# Bluetooth Battery Indicator for Windows

[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)](https://github.com/L1GHTSHAPER/BT-Charge-Indicator)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Release](https://img.shields.io/github/v/release/L1GHTSHAPER/BT-Charge-Indicator)](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases/latest)
[![License](https://img.shields.io/github/license/L1GHTSHAPER/BT-Charge-Indicator)](LICENSE)

**BT Charge Indicator** is a lightweight Windows system tray app that displays the battery percentage of connected Bluetooth devices: wireless headphones, earbuds, headsets, game controllers, keyboards, mice, speakers, and other accessories.

It works natively on Windows 10 and Windows 11 and reads battery levels through Windows device properties, Bluetooth HFP/PnP data, and the standard Bluetooth Low Energy GATT Battery Service.

## Download

Download the latest ready-to-run Windows executable from [GitHub Releases](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases/latest). The app is portable and does not require installation.

## Features

- large, readable battery percentage directly in the Windows notification area;
- ten tray icon styles: large numbers, battery, ring, segmented ring, bars, vertical battery, minimal numbers, capsule, gradient, and gauge;
- a scrollable battery panel with light, dark and system themes;
- an optional preferred device, case exclusion and separate tray icons;
- support for Bluetooth Classic and Bluetooth Low Energy (BLE) devices;
- HFP/PnP battery reading for wireless headphones and earbuds;
- BLE GATT Battery Service fallback;
- Apple AirPods battery reading from Continuity Bluetooth LE advertisements, including separate left, right, and case levels;
- separate left, right, and case levels for Nothing and CMF earbuds, including CMF Buds Pro 2;
- Google Fast Pair battery advertisements for compatible TWS earbuds from other manufacturers;
- multiple-instance BLE GATT Battery Service support when component labels are exposed;
- Sony PlayStation DualSense and DualSense Edge battery reading over Bluetooth HID;
- automatic refresh every 30 seconds, 1 minute, or 5 minutes;
- automatic refresh on device connection, disconnection, and reported battery changes, with a follow-up reading after connection;
- animated connection/disconnection cards with device names, quiet startup, and a saved on/off setting;
- configurable low battery threshold and native Windows notifications with snooze;
- English and Russian interface and notifications, automatic Windows language detection, and a saved language selector;
- per-device renaming, hiding, tray icon inclusion, and notification settings;
- device diagnostics with a local-only copy button, measurement time, source and hardware model when available;
- optional startup with Windows;
- optional automatic update checks through GitHub Releases;
- quick access to Windows Bluetooth settings;
- a quick guide to the headset gaming/low-latency mode and Windows Bluetooth LE Audio;
- a gaming / low-latency switch for compatible Nothing/CMF headphones and UGREEN Studio Pro (HP206), with verified state and optional automatic enable on connection;
- native C# WinForms app with no web browser or background server;
- no telemetry or accounts.

## Supported devices

BT Charge Indicator can display battery information for devices that report their charge to Windows, including many:

- Bluetooth headphones, headsets, and TWS earbuds;
- Xbox and other Bluetooth game controllers;
- Sony PlayStation DualSense and DualSense Edge controllers;
- wireless mice and keyboards;
- portable speakers;
- BLE accessories that implement the standard Battery Service.

Battery reporting depends on the device firmware and Windows driver. Separate TWS component levels are available through Apple Continuity, Nothing/CMF RFCOMM, Google Fast Pair, or labeled multiple-instance GATT services. Accessories that use another proprietary battery protocol may still expose only one combined percentage or appear with `—`.

## Usage

1. Download and run `BTChargeIndicator.exe`.
2. Find the colored percentage icon in the Windows system tray.
3. Left-click the icon to open the device panel. Use the gear for settings. Press Esc or click outside to dismiss it.
4. Right-click it for the full device list and settings.
5. Double-click it to open Windows Bluetooth settings.

By default the icon shows the lowest available charge among connected devices. Hover to see the source. A question mark indicates no eligible reading. **Settings → Devices** lets you prioritize a device. If it disconnects, the icon returns to the lowest available charge. **Appearance** controls the panel theme, case inclusion and optional individual device icons. Ignoring a case affects tray readings only.

The app theme follows Windows by default. Selecting Light or Dark under **Settings → Appearance** overrides it for the flyout, settings and context menus. The panel skips its opening animation when Windows client animations are disabled.

![Light settings window](docs/settings-light.png)

### Charging and runtime

When a compatible report includes charging flags, the panel shows the state separately for each earbud and the case. Missing flags stay unknown. Disconnected devices and last-known percentages do not indicate live charging. The flags come from [Google Fast Pair](https://developers.google.com/nearby/fast-pair/specifications/extensions/batterynotification), [Nothing/CMF companion packets](https://github.com/SoaOaoS/something-x/blob/main/nothing_app/protocol.py) and [AirPods proximity advertisements](https://github.com/f-fritz/ha-airpods-bridge). Availability varies by firmware and connection state.

![Example of charging indicators and estimated runtime using sample data](docs/charging-status.png)

Open the graph icon or **Settings → History** to see the last hour, day or week. Hover over a measurement to read its time and value. Each device has its own timeline. The app records new measurements locally and leaves gaps between sessions. Windows properties without timestamps may only produce a measurement when the value changes.

Runtime is an estimate at the recent discharge rate. It needs at least 15 minutes of measurements and two drops totaling three percentage points or more. For earbuds it uses the lower available earbud charge, excluding the case. Charging, rising levels, stale measurements and session changes interrupt the estimate.

![History screen with sample earbud and case measurements](docs/charge-history.png)

For compatible connected Nothing/CMF headphones and UGREEN Studio Pro (HP206), use **Gaming mode** in the device panel. The current mode is read on connection and refreshed in the background every 30 seconds; opening the menu does not start a blocking read. A click takes priority over a periodic read, performs a fresh check and verifies the mode after switching. A confirmation appears only after the headphones report the requested state. Device submenus also contain a direct switch, **Enable gaming mode on connection**, and **Refresh gaming mode status**. The automatic setting is saved per device and also applies when the app starts with headphones already connected; a manual toggle leaves it unchanged. When the current mode is unknown, the quick action reads it and attempts to enable low latency. Unsupported firmware or a busy companion connection may prevent control. This controls the headphones' firmware mode; latency still depends on the PC's audio path and Bluetooth connection. It does not select a Windows audio codec. Compare an immediate game action with its sound to evaluate delay; normal music playback is not a latency measurement.

Для совместимых подключённых Nothing/CMF и UGREEN Studio Pro (HP206) используйте переключатель **Игровой режим** на панели устройств. Состояние читается при подключении и обновляется в фоне каждые 30 секунд; при открытии меню ждать чтения не требуется. После переключения приложение проверяет ответ наушников и показывает подтверждение. В меню устройства также доступны прямой переключатель, **Включать игровой режим при подключении** и **Обновить статус игрового режима**. Автоматическое включение сохраняется отдельно для каждого устройства и по умолчанию выключено. Галочка подтверждает состояние прошивки, а не измеренную задержку; для сравнения задержки используйте действие в игре и сопровождающий его звук.

The app uses Russian when the Windows display language is Russian and English for other display languages. Select **Language / Язык → Automatic (Windows), Русский, or English** under **Settings → General** to choose a language. The selection is saved and applies immediately to menus, dialogs, new Windows notifications, and active connection cards. Device names stay as you entered them. Windows owns the generic buttons in its standard message boxes.

Choose a style from **Tray icon style / Вид значка в трее** under **Settings → Appearance**. The selection is saved automatically; every style indicates low charge in red, medium charge in amber, and unavailable readings with a question mark.

![Ten tray icon styles on dark and light backgrounds, at 32 and 16 pixels](docs/tray-icon-styles.png)

On first run, the app creates a Start menu shortcut for itself so Windows can display native notifications. Moving the portable executable is supported; the shortcut is refreshed on the next launch.

Connection cards appear in the lower-right screen corner, slide and fade in, and close automatically after four seconds. They preserve focus, respect Windows' animation setting, and combine Classic/BLE endpoints into one device notification. Hidden devices and failed scans do not produce cards. Hover to pause a card. **Settings → Notifications** includes card previews, battery warning sound and an optional quiet mode for fullscreen games and presentation mode as reported by Windows. Low battery warnings are re-evaluated on the next scan after quiet mode ends.

![Connection and disconnection animation preview](docs/connection-animation.gif)

When a connection also reports low battery, the Windows warning waits until the connection cards have closed. Device state, charge, and notification settings are checked again before showing the warning.

After unpairing a preferred device, select it again under **Settings → Devices** if you pair it again.

Freshness starts at receipt of the report. Nothing/CMF readings last 45 seconds, Fast Pair advertisements 2 minutes, AirPods advertisements 10 minutes, and uncached GATT and DualSense HID readings 5 minutes. Windows property, HFP and PnP snapshots have no measurement timestamp. A change within the current connection qualifies for 5 minutes. Repeated snapshots retain their original time. Disconnecting, sleep, Bluetooth off and restarting the app invalidate freshness. The device menu can still show the last known value and diagnostics retain its timestamp. Only current readings can trigger low battery warnings.

## Build from source

Requirements:

- Windows 10 or Windows 11;
- [.NET 10 SDK (global.json)](https://dotnet.microsoft.com/download/dotnet/10.0).

Create a self-contained single-file build:

```powershell
.\build.ps1
```

The executable will be created at `dist\BTChargeIndicator.exe`.

Create a smaller framework-dependent build:

```powershell
.\build.ps1 -Portable
```

## How battery detection works

The app combines several Windows APIs because different Bluetooth accessories expose their charge differently:

1. `System.Devices.BatteryLife` for standard Windows device battery data;
2. the Windows HFP/PnP battery property used by many Bluetooth headsets and earbuds;
3. the Bluetooth LE GATT Battery Service, including labeled multiple battery instances;
4. Apple Continuity Bluetooth LE advertisements for AirPods;
5. Google Fast Pair battery advertisements for compatible TWS earbuds;
6. the Nothing/CMF RFCOMM companion protocol for separate earbud and case levels;
7. Sony DualSense Bluetooth HID input reports for PlayStation controllers.

This approach supports more devices than relying on a single Bluetooth API.

The Fast Pair battery layout follows the official [Google Fast Pair Battery Notification specification](https://developers.google.com/nearby/fast-pair/specifications/extensions/batterynotification). The Nothing/CMF adapter is compatible with the reverse-engineered protocol documented by the open-source [Something X](https://github.com/SoaOaoS/something-x) project.

The UGREEN Studio Pro adapter implements the [documented HP206 companion protocol](https://github.com/nglmercer/ugreen-studio-cli/blob/main/docs/protocol.md). Gaming controls are limited to Studio Pro; other UGREEN models use different command mappings and are not treated as compatible.

## Русский

**BT Charge Indicator** — приложение для отображения заряда Bluetooth-устройств в системном трее Windows 10/11. Поддерживаются беспроводные наушники, TWS-гарнитуры, геймпады, мыши, клавиатуры, колонки и BLE-аксессуары.

Скачайте готовый файл на странице [последнего релиза](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases/latest), запустите его и откройте меню правым щелчком по значку в трее. Установка не требуется.

Левый щелчок открывает панель заряда, двойной — параметры Bluetooth Windows. Нажмите шестерёнку для настройки приложения. В разделе **Оформление** можно выбрать тему панели, исключить кейс из расчёта заряда в трее и включить отдельные значки устройств. В разделе **Устройства** можно выбрать приоритетное устройство. Если оно отключится, значок покажет минимальный заряд среди оставшихся подключённых устройств.

Уведомления, меню и диалоги поддерживают русский и английский. По умолчанию язык выбирается по языку интерфейса Windows: русский для русской Windows, английский для остальных языков. В разделе **Настройки → Общие → Язык / Language** можно выбрать **Автоматически (Windows)**, **Русский** или **English**. Выбор сохраняется и применяется сразу, без перезапуска; имена устройств остаются прежними.

Значок графика открывает раздел **История** с периодами за час, сутки и неделю. Для прогноза нужно от 15 минут наблюдений и хотя бы два снижения в сумме на три процентных пункта. Заряд кейса не влияет на прогноз работы наушников. Если устройство сообщает статус зарядки, панель показывает его отдельно для каждого компонента.

## Privacy

The app stores up to seven days of timestamped measurements and device keys in `%LOCALAPPDATA%\BT Charge Indicator\history.json`. To clear the graph history, exit the app and remove that file. Preferences and the last known reading are stored separately.

BT Charge Indicator processes Bluetooth device data locally and does not collect analytics or send device information. When automatic update checks are enabled, it contacts only the public GitHub Releases API for this repository; the option can be disabled in **Settings → General**.

## Contributing

Bug reports and pull requests are welcome. When reporting a device that does not show its battery, include the Windows version, device model, connection state, and whether Windows Settings displays a percentage.

## License

Distributed under the [MIT License](LICENSE).

<p>
  <img src="Assets/lightshaper-wordmark.png" width="240" height="60" alt="LightShaper" />
</p>

---

Keywords: Windows Bluetooth battery monitor, Bluetooth battery level, Bluetooth headphones battery, earbuds battery percentage, BLE battery indicator, Windows 11 system tray battery app, Bluetooth device charge monitor, C# WinForms Bluetooth.

### Tray settings and compatibility

The single tray icon prefers current readings. When only an old or undated value is available for a connected device, a gray percentage with a dashed underline and a **Last known** tooltip identifies it. A preferred device takes priority while it is connected and has a reading. An unchanged Windows/HFP value can remain last known throughout a connection.

Enable **Separate device icons** under **Settings → Appearance**. By default this shows up to three connected devices reporting a battery. To specify which devices to show, right-click the tray icon and open **Devices → Choose up to three devices**. Each connected selection gets an icon, including a neutral icon if it has no level. Disconnected selections retain their place in settings. With no connected selections one neutral menu icon remains. Turn off separate icons to return to the previous single-icon selection. Each device menu also lets you inherit the global warning threshold or override it.

### Windows smoke checklist (hardware verification pending)

Run the Release EXE on Windows with the indicated device paired. Record Windows build, adapter model and device firmware alongside each result.

| Check | CMF Buds Pro 2 | DualSense over Bluetooth |
|---|---|---|
| Cold start and restart | Inspect source and time. Compare reported left/right/case with the companion app when available. Missing components stay blank. | Confirm the controller is connected over Bluetooth. Check the single reported charge and source. |
| Sleep and resume, then radio off/on | Old charge must be marked last known until a new report. No low warning from cache. | Repeat with controller connected before sleep. Check that an old HID report never becomes current on resume. |
| Disconnect and reconnect | Prioritize the buds, disconnect them with the controller still connected, and confirm the icon and tooltip switch to the controller. Reconnect and inspect the next measurement. | Repeat with the controller prioritized and buds connected. |
| Separate icons | Select both devices, restart and disconnect each in turn. Verify icon count, names and menu access. | Check the same sequence and the neutral menu icon after both disconnect. |
| Alerts | Set a device threshold, compare with global inheritance, disable alerts and exercise snooze on a fresh low report when available. | Repeat with a different threshold. Record an untested case if a suitable level is unavailable. |

Availability of per-component reports depends on the device, firmware and transport. The controller exposes a single battery, while the buds may provide separate components. This checklist records expected behavior for a future hardware run.
