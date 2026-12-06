using System;
using System.Collections.Generic;
using System.Linq;

namespace Ged.Core.Analysis.Recreation;

/// <summary>
/// The stock levels' sky setups (Lua <c>ref.match_sky</c>): the textures on each stock sky room, the levels that use it and
/// their fog and ambient, read from the retail level packfiles (levelsm, levels1-3: every level with a Sky Room; the fog
/// and ambient are the first listed level's). A shot's sky region is matched against them by colour, so a traced level
/// gets the stock sky (and the fog that goes with it) closest to its reference instead of the kit's default day sky.
/// </summary>
public static class StockSkies
{
    /// <summary>One stock sky: its main texture and the others on the same sky room, the levels using it, their fog and ambient.</summary>
    public sealed record Sky(string Name, string Look, string Texture, string[] Others, string[] Levels, int[] Fog, double FogFar, int[] Ambient);

    /// <summary>The setups (texture names exactly as the stock levels reference them).</summary>
    public static IReadOnlyList<Sky> All { get; } = new[]
    {
        new Sky("blue_day", "bright blue day sky with clouds", "Sky_Blu01_01.tga", Array.Empty<string>(), new[] { "dm04", "dm06", "dm08", "dm16" }, new[] { 192, 192, 192 }, 250, new[] { 64, 64, 64 }),
        new Sky("pale_blue", "pale hazy blue", "sky_blue.tga", Array.Empty<string>(), new[] { "dm03" }, new[] { 255, 255, 255 }, 60, new[] { 80, 80, 80 }),
        new Sky("dusk_tower", "orange dusk", "sky_towersky05.tga", new[] { "sky_towersky06.tga", "sky_towersky07.tga", "sky_towersky04.tga" }, new[] { "ctf01", "dm20" }, new[] { 252, 176, 101 }, 0, new[] { 80, 80, 80 }),
        new Sky("sandstorm", "hazy tan sandstorm", "Sandstorm_side.tga", new[] { "Sandstorm_top.tga" }, new[] { "ctf02", "dm01", "dm02", "l3s1", "l14s1", "l20s2" }, new[] { 254, 207, 120 }, 100, new[] { 40, 40, 40 }),
        new Sky("night_city", "near-black night sky with stars over city silhouettes", "starfield_blues01.tga", new[] { "building02.tga" }, new[] { "ctf03", "dm09", "dm12", "dm19" }, new[] { 40, 40, 40 }, 120, new[] { 48, 48, 48 }),
        new Sky("night", "dark blue night sky", "sky_nightskybox1.tga", new[] { "bluemist.tga" }, new[] { "ctf04" }, new[] { 0, 0, 64 }, 80, new[] { 40, 40, 40 }),
        new Sky("space_haze", "dark grey space haze", "sky_space_fogged.tga", Array.Empty<string>(), new[] { "ctf06" }, new[] { 40, 40, 45 }, 100, new[] { 55, 55, 65 }),
        new Sky("starbox", "black starfield", "Starbox01_02.tga", new[] { "Starbox01_03.tga", "Starbox01_01.tga" }, new[] { "dm05", "l17s2", "l17s3" }, new[] { 128, 128, 128 }, 100, new[] { 80, 80, 80 }),
    };

    /// <summary>One ranked setup: its CIELAB distance to the shot's sky (smaller is closer) and its mean colour.</summary>
    public sealed record Match(Sky Sky, double Distance, double Score, double[] MeanRgb, double Brightness);

    /// <summary>
    /// Ranks the setups against a sky colour (sRGB 0-255) by the CIELAB distance of their textures' mean colours (the main
    /// texture weighs twice the others); <paramref name="meanRgb"/> gives a texture's mean colour, or null when it is not
    /// mounted (that setup is then left out).
    /// </summary>
    public static List<Match> Rank(double[] shotRgb, Func<string, double[]?> meanRgb)
    {
        ArgumentNullException.ThrowIfNull(shotRgb);
        ArgumentNullException.ThrowIfNull(meanRgb);
        (double l0, double a0, double b0) = Lab(shotRgb);
        var list = new List<Match>();
        foreach (Sky s in All)
        {
            double[]? main = meanRgb(s.Texture);
            if (main is null)
            {
                continue;
            }

            double r = 2 * main[0], g = 2 * main[1], b = 2 * main[2], w = 2;
            foreach (string o in s.Others)
            {
                if (meanRgb(o) is { } m)
                {
                    r += m[0];
                    g += m[1];
                    b += m[2];
                    w++;
                }
            }

            double[] mean = { r / w, g / w, b / w };
            (double l, double a, double bb) = Lab(mean);
            // Lightness weighs double: a near-black sky must not match a bright one of the same hue.
            double d = Math.Sqrt((4 * (l - l0) * (l - l0)) + ((a - a0) * (a - a0)) + ((bb - b0) * (bb - b0)));
            double y = ((0.2126 * mean[0]) + (0.7152 * mean[1]) + (0.0722 * mean[2])) / 255.0;
            list.Add(new Match(s, Math.Round(d, 2), Math.Round(1 / (1 + (d / 20)), 3), mean.Select(v => Math.Round(v, 1)).ToArray(), Math.Round(y, 3)));
        }

        return list.OrderBy(m => m.Distance).ThenBy(m => m.Sky.Name, StringComparer.Ordinal).ToList();
    }

    private static (double L, double A, double B) Lab(double[] rgb) => ShotMaterials.ToLab(Lin(rgb[0]), Lin(rgb[1]), Lin(rgb[2]));

    // sRGB (0-255) to linear, as ShotMaterials.Lin does for a byte.
    private static double Lin(double v)
    {
        double c = Math.Clamp(v, 0, 255) / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
