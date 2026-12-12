using System.Globalization;

namespace BTChargeIndicator.Services;

internal static class HistoryCsv
{
    // Only measurements go into shared files. Device keys can contain Bluetooth addresses.
    internal static void Write(TextWriter output, IEnumerable<ChargeSample> samples)
    {
        output.WriteLine("time_utc,level_percent,left_percent,right_percent,case_percent,left_charging,right_charging,case_charging,source,session_start");
        foreach (var sample in samples)
        {
            var p = sample.Parts;
            output.WriteLine(string.Join(",",
                sample.Time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                sample.Level.ToString(CultureInfo.InvariantCulture),
                p?.LeftPercent?.ToString(CultureInfo.InvariantCulture),
                p?.RightPercent?.ToString(CultureInfo.InvariantCulture),
                p?.CasePercent?.ToString(CultureInfo.InvariantCulture),
                p?.LeftCharging?.ToString(), p?.RightCharging?.ToString(), p?.CaseCharging?.ToString(),
                sample.Source.ToString(), sample.Start.ToString()));
        }
    }
}
