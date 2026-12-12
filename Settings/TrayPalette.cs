namespace BTChargeIndicator.Settings;

internal sealed record TrayPalette
{
    public static readonly TrayPalette Default = new();

    public int Low { get; init; } = 0xDC3737;
    public int Medium { get; init; } = 0xEB9123;
    public int High { get; init; } = 0x209E5C;

    internal TrayPalette Normalize() => this with
    {
        Low = Low is >= 0 and <= 0xFFFFFF ? Low : Default.Low,
        Medium = Medium is >= 0 and <= 0xFFFFFF ? Medium : Default.Medium,
        High = High is >= 0 and <= 0xFFFFFF ? High : Default.High
    };

    internal static Color Opaque(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

    internal Color Accent(int? percent, int threshold) => percent switch
    {
        null => Color.FromArgb(105, 112, 122),
        int n when n <= threshold => Opaque(Low),
        int n when n <= threshold + 20 => Opaque(Medium),
        _ => Opaque(High)
    };
}
