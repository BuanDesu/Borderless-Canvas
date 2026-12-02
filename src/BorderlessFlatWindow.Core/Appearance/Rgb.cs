namespace BorderlessFlatWindow.Core.Appearance;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public double Value => Math.Max(R, Math.Max(G, B)) / 255d;
    public double Saturation => Value == 0 ? 0 : 1 - Math.Min(R, Math.Min(G, B)) / (255 * Value);
    public double Hue
    {
        get
        {
            var max = Math.Max(R, Math.Max(G, B)); var min = Math.Min(R, Math.Min(G, B)); var delta = max - min;
            if (delta == 0) return 0;
            var hue = max == R ? (G - B) / (double)delta : max == G ? (B - R) / (double)delta + 2 : (R - G) / (double)delta + 4;
            return (hue * 60 + 360) % 360;
        }
    }
    public double Luminance
    {
        get
        {
            static double Linear(byte c) => c / 255d <= .04045 ? c / 255d / 12.92 : Math.Pow((c / 255d + .055) / 1.055, 2.4);
            return .2126 * Linear(R) + .7152 * Linear(G) + .0722 * Linear(B);
        }
    }
    public double Contrast(Rgb other) => (Math.Max(Luminance, other.Luminance) + .05) / (Math.Min(Luminance, other.Luminance) + .05);
}
