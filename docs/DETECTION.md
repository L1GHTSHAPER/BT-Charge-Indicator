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

The UGREEN Studio Pro adapter implements the [documented HP206 companion protocol](https://github.com/nglmercer/ugreen-studio-cli/blob/main/docs/protocol.md). A read-only device-info request returns the battery percentage in byte 0 (1–100). The app records the response time and retains the Windows reading if the direct request yields no usable level. Gaming controls are limited to Studio Pro; other UGREEN models use different command mappings and are not treated as compatible.

## BLE devices with two batteries

BT Charge Indicator reads [Battery Service presentation descriptors](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) through [Windows GATT](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.genericattributeprofile.gattcharacteristic). The Bluetooth SIG namespace assigns [0x010D and 0x010E](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Assigned_Numbers/out/en/index-en.html) to left and right. For other codes the app checks the characteristic label. It never assigns a side based on discovery order.

## Battery Level Status

Each BLE Battery Service is checked for the ordinary Battery Level first. If no valid percentage is readable in that service, the app tries [Battery Level Status (0x2BED)](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/Assigned_Numbers/out/en/index-en.html). The [GATT Specification Supplement, section 3.31](https://btprodspecificationrefs.blob.core.windows.net/gatt-specification-supplement/GATT_Specification_Supplement.pdf#page=37) defines the optional identifier, level and power state fields.

The tray source is **GATT Status** if a fallback reading contributed. A packet without a battery or a valid percentage gives no measurement. Identifiable earbuds and cases retain their charging flags. When labels are missing or duplicated, the lowest known percentage is shown without assigning sides.

## Nearby advertisements

With several paired audio candidates the app uses only exact Fast Pair address matches. Each matching pair can update independently. With one candidate, a recent nearby report can still supply a reading when the device rotates its address. Fast Pair and AirPods each keep up to 64 recent addresses in memory. The oldest entry is evicted first.

See also [reading freshness](GUIDE.md#reading-freshness) and [device reports](COMPATIBILITY.md).
