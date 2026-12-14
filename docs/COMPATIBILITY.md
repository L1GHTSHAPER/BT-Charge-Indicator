# Bluetooth device compatibility

[English guide](GUIDE.md) · [Русское руководство](../README.ru.md) · [Report a device](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/issues/new?template=device_support.yml)

The table describes what the app can read. A protocol implementation or a screenshot with sample data does not establish compatibility with a particular firmware. **Pending** means a Windows hardware check is still needed.

| Device | Battery source | Separate levels | Gaming mode | Windows verification |
| --- | --- | --- | --- | --- |
| CMF Buds Pro 2 | Nothing RFCOMM | Left, right, case | Supported by protocol | Pending |
| Other Nothing / CMF headphones | RFCOMM or Windows | Model dependent | Model dependent | Pending |
| Apple AirPods | Continuity advertisements | Left, right, case when broadcast | No | Pending |
| Sony DualSense / DualSense Edge | Bluetooth HID | Single level | No | Pending |
| UGREEN Studio Pro (HP206) | RFCOMM device info, Windows fallback | Single level | Supported by protocol | Battery verified on Windows |
| BLE accessories with SIG left/right descriptors | GATT Battery Service | Left and right | Device dependent | Pending |
| BLE accessories reporting Battery Level Status | GATT 0x2BED fallback | Where labeled | Device dependent | Pending |
| Multiple Google Fast Pair headsets | Advertisements with matching addresses | Where broadcast | Device dependent | Pending |
| A4Tech Bloody M320 | No reading reported on Windows 10 | Unknown | No | [Open report #3](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/issues/3) |

Other headphones, controllers, mice, keyboards and speakers can report a single percentage through Windows, HFP, PnP or BLE GATT. Some Google Fast Pair earbuds and devices with labeled GATT services also report their components. Availability varies across adapters and firmware.

## Add a verified result

1. Note the app version, Windows build, adapter model, device model and firmware if known.
2. Compare the result with Windows Bluetooth settings. Check reconnect, sleep and resume using the [hardware checklist](HARDWARE.md).
3. Right-click the tray icon, open the device menu and choose **Device diagnostics → Copy diagnostics**. Review the text before sharing. Omit names, serial numbers, Bluetooth addresses and raw log files.
4. [Submit a report](https://github.com/L1GHTSHAPER/BT-Charge-Indicator/issues/new?template=device_support.yml) with the working and missing features. Link the report when updating this table.
