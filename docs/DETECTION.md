# How battery detection works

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

## BLE devices with two batteries

BT Charge Indicator reads [Battery Service presentation descriptors](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) through [Windows GATT](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.genericattributeprofile.gattcharacteristic). The Bluetooth SIG namespace assigns [0x010D and 0x010E](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Assigned_Numbers/out/en/index-en.html) to left and right. For other codes the app checks the characteristic label. It never assigns a side based on discovery order.

See also [reading freshness](GUIDE.md#reading-freshness) and [device reports](COMPATIBILITY.md).
