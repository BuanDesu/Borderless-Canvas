using System.Drawing;
using MaterialColorUtilities.ColorAppearance;
using MaterialColorUtilities.Quantize;

namespace BorderlessFlatWindow.Core.Appearance;

public sealed record MonetPalette(Color Surface, Color Panel, Color Layer, Color Text, Color Muted,
    Color Outline, Color Primary, Color OnPrimary, Color Container, Color OnContainer)
{
    // Single-seed Score and standard-contrast Tonal Spot roles from MCU 0.3.0.
    public static uint? SelectSeed(uint[] pixels)
    {
        if (pixels.Length == 0) return null;
        var colors = QuantizerCelebi.Quantize(pixels, 128);
        var candidates = colors.Select(pair => (Color: pair.Key, Hct: Hct.FromInt(pair.Key), Count: pair.Value)).ToArray();
        var total = candidates.Sum(c => (double)c.Count);
        var excited = new double[360];
        foreach (var c in candidates)
        {
            var hue = (int)c.Hct.Hue;
            for (var offset = -14; offset <= 15; offset++)
                excited[(hue + offset + 360) % 360] += c.Count / total;
        }
        double best = double.NegativeInfinity;
        uint? seed = null;
        foreach (var c in candidates)
        {
            var chroma = c.Hct.Chroma;
            var share = excited[(int)Math.Floor(c.Hct.Hue + .5) % 360];
            if (chroma < 5 || share <= .01) continue;
            var score = 70 * share + (chroma - 48) * (chroma < 48 ? .1 : .3);
            if (score <= best) continue;
            best = score;
            seed = c.Color;
        }
        return seed;
    }

    public static MonetPalette FromSeed(uint seed, bool dark)
    {
        var hue = Hct.FromInt(seed).Hue;
        Color Tone(int value) => Color.FromArgb(unchecked((int)Hct.From(hue, 36, value).ToInt()));
        Color Neutral(int light, int night) => Color.FromArgb(unchecked((int)0xff000000) | (dark ? night : light));
        return new(Neutral(0xf0f1ed, 0x212523), Neutral(0xfafaf7, 0x292e2b), Neutral(0xe6e8e3, 0x363c38),
            Neutral(0x202823, 0xe5eae5), Neutral(0x536158, 0xb0bab3), Neutral(0xbcc4bd, 0x626d66),
            Tone(dark ? 80 : 40), Tone(dark ? 20 : 100), Tone(dark ? 30 : 90), Tone(dark ? 90 : 30));
    }
}
