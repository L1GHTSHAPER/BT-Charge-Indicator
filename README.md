# BT Charge Indicator

[Русский](README.ru.md) · [简体中文](README.zh-CN.md) · [Device compatibility](docs/COMPATIBILITY.md) · [User guide](docs/GUIDE.md)

[![Release](https://img.shields.io/github/v/release/L1GHTSHAPER/BT-Charge-Indicator)](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/L1GHTSHAPER/BT-Charge-Indicator/total)](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases)
[![Windows build](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/actions/workflows/windows.yml/badge.svg)](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/actions/workflows/windows.yml)
[![Stars](https://img.shields.io/github/stars/L1GHTSHAPER/BT-Charge-Indicator)](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/stargazers)
[![MIT](https://img.shields.io/badge/license-MIT-64748b)](LICENSE)

See your Bluetooth battery percentage in the Windows tray. Click once to check your headphones, mouse, keyboard and controller together.

[![Download for Windows x64](https://img.shields.io/badge/Download_for_Windows_x64-2563eb?style=for-the-badge&logo=windows)](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases/latest/download/BTChargeIndicator.exe)

Windows 10 and 11 · Portable EXE · .NET included · [Release notes and SHA-256](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases/latest)

## 2.0 preview

Click a device card to open its settings and check when its charge was last measured. The screenshots show sample readings in the development build. The download above points to the latest stable release.

<p align="center">
  <img src="docs/battery-panel-dark.png" width="44%" alt="Dark panel with separate earbud and case readings" />
  <img src="docs/battery-panel-light.png" width="44%" alt="Light panel with three connected devices" />
</p>

## Get started

1. Run **BTChargeIndicator.exe**. If upgrading, exit the previous copy from the tray first.
2. Look for the percentage in the notification area. Check the hidden icons if needed.
3. Click for the panel, right-click for device actions or double-click for Windows Bluetooth settings.

## Tray menu in the 2.0 preview

Right-click to see up to three connected devices and open History, refresh readings or toggle the widget. **All devices** includes offline devices, hidden entries and tray icon selection. **More** contains Windows Bluetooth settings, update checks and app information.

![Right-click menu with sample readings](docs/tray-menu.png)

## What you can do

- Pin a preferred device or show up to three tray icons. Exclude the charging case from the tray percentage.
- See individual earbud and case levels on compatible models. Check the [device table](docs/COMPATIBILITY.md) for limitations.
- Set low battery alerts per device, snooze them or silence them during fullscreen games.
- Keep the desktop widget visible, pin it above other windows or switch to compact mode.
- Enable runtime and earbud imbalance alerts, set quiet hours and choose a Windows sound per device.
- View up to 90 days of charge history, per-ear discharge rates and estimated runtime. Export the chart to CSV or clear a device’s history.
- [Customize the tray colors](docs/GUIDE.md#tray-colors-and-full-charge-alerts) and get notified when a device reaches 100%.
- Set a polling interval per device and optionally enable **Ctrl+Alt+B** for the panel and **Ctrl+Alt+R** to refresh.
- [Install verified updates on exit](docs/GUIDE.md#portable-updates) for the standalone EXE.
- Switch gaming mode on compatible Nothing/CMF headphones and UGREEN Studio Pro.

![Connection card preview](docs/connection-animation.gif)

The 2.0 interface supports English, Russian and Simplified Chinese. Thanks to [kewell6688](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/pull/12) for the original Chinese translation.

## Common questions

**Why do I see a question mark?** No eligible connected device has reported a usable charge. Check the percentage in Windows Settings and open **Device diagnostics** from the device menu.

**Why is the percentage gray?** The app only has a previous reading. Hover for the reading status and source. Old readings cannot trigger a low battery alert.

**Where is my data stored?** Settings, readings and logs stay in `%LOCALAPPDATA%\BT Charge Indicator`. There is no account or telemetry. You can disable GitHub update checks in **Settings → General**.

## Contributing

[Report a device](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/issues/new?template=device_support.yml) · [Report a bug](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/issues/new?template=bug_report.yml) · [Request a feature](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/issues/new?template=feature_request.yml)

[Build and test](CONTRIBUTING.md) · [How detection works](docs/DETECTION.md) · [Changelog](CHANGELOG.md) · [MIT license](LICENSE)

<p>
  <img src="Assets/lightshaper-wordmark.png" width="240" height="60" alt="LightShaper" />
</p>
