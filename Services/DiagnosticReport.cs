using System.Text.RegularExpressions;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

internal static class DiagnosticReport
{
    // Only export hardware vendor/product codes, never the Windows instance suffix.
    public static string? ProductCode(IEnumerable<string> hardwareIds)
    {
        foreach (var id in hardwareIds)
        {
            var match = Regex.Match(id, @"(?:^|\\)VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(?:[&\\]|$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success)
                return $"{match.Groups[1].Value}:{match.Groups[2].Value}".ToUpperInvariant();
        }
        return null;
    }

    public static string Build(BluetoothBatteryDevice device, string? adapterCode, string status,
        string connection, string template, string unavailable)
    {
        var model = device.VendorId is ushort vendor && device.ProductId is ushort product
            ? $"{vendor:X4}:{product:X4}" : device.ProtocolModel ?? unavailable;
        return string.Format(template, typeof(DiagnosticReport).Assembly.GetName().Version,
            Environment.OSVersion.Version, model, adapterCode ?? unavailable, connection, status,
            device.BatteryPercent is int charge ? $"{charge}%" : unavailable,
            device.MeasuredAt?.ToString("u") ?? unavailable, device.BatterySource, device.Attempt);
    }
}
