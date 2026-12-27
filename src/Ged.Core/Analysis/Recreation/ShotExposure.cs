using System;
using System.Collections.Generic;
using System.Linq;

namespace Ged.Core.Analysis.Recreation;

/// <summary>
/// How a lit render of the build from a shot's pose is exposed against the shot (Lua <c>ref.shot_exposure</c>, and the
/// <c>exposure</c> of <c>ref.shot_compare</c>): the build's own geometry, cast from the pose, sorts the pixels of both
/// pictures into floor, wall, ceiling and open (a show-sky face or nothing hit), and each band's mean luminance (Rec. 709, 0-1) is
/// compared in stops (log2 of build over shot). <c>error</c> is the share-weighted mean of the bands' |stops|: the one
/// number to drive down while tuning lights, ambient and sky. A pose that does not line up shifts the bands, so locate
/// the pose first (shot_locate, a shot_compare score above about 0.35).
/// </summary>
public static class ShotExposure
{
    /// <summary>The bands, in output order.</summary>
    public static readonly string[] Bands = { "floor", "wall", "ceiling", "open" };

    /// <summary>One band: the share of the picture it covers and its mean luminance in the shot and in the build.</summary>
    public sealed record Band(string Name, double Share, double Shot, double Build, double Stops);

    /// <summary>The comparison.</summary>
    public sealed record Result(double ShotMean, double BuildMean, double Stops, double Error, double ShotContrast, double BuildContrast, IReadOnlyList<Band> Bands, string Advice);

    /// <summary>Below this share of the picture a band is reported but left out of <see cref="Result.Error"/>.</summary>
    public const double MinShare = 0.03;

    /// <summary>
    /// Compares <paramref name="shot"/> and <paramref name="build"/> (RGBA, both <paramref name="w"/> x <paramref name="h"/>);
    /// <paramref name="band"/> gives each pixel's band index into <see cref="Bands"/> (or -1 to skip it).
    /// </summary>
    public static Result Compare(byte[] shot, byte[] build, int w, int h, Func<int, int> band)
    {
        ArgumentNullException.ThrowIfNull(shot);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(band);
        int n = w * h;
        var sum = new double[Bands.Length, 2];
        var count = new int[Bands.Length];
        var ls = new List<double>(n);
        var lb = new List<double>(n);
        for (int i = 0; i < n; i++)
        {
            double a = Lum(shot, i), b = Lum(build, i);
            ls.Add(a);
            lb.Add(b);
            int k = band(i);
            if (k < 0 || k >= Bands.Length)
            {
                continue;
            }

            sum[k, 0] += a;
            sum[k, 1] += b;
            count[k]++;
        }

        int total = Math.Max(1, count.Sum());
        var bands = new List<Band>();
        double err = 0, errShare = 0;
        for (int k = 0; k < Bands.Length; k++)
        {
            if (count[k] == 0)
            {
                continue;
            }

            double share = (double)count[k] / total, s = sum[k, 0] / count[k], b = sum[k, 1] / count[k];
            double stops = Stops(b, s);
            bands.Add(new Band(Bands[k], Math.Round(share, 3), Math.Round(s, 3), Math.Round(b, 3), Math.Round(stops, 2)));
            if (share >= MinShare)
            {
                err += share * Math.Abs(stops);
                errShare += share;
            }
        }

        double sm = ls.Count > 0 ? ls.Average() : 0, bm = lb.Count > 0 ? lb.Average() : 0;
        double total2 = Stops(bm, sm), error = errShare > 0 ? err / errShare : Math.Abs(total2);
        return new Result(Math.Round(sm, 3), Math.Round(bm, 3), Math.Round(total2, 2), Math.Round(error, 2), Math.Round(Contrast(ls), 3), Math.Round(Contrast(lb), 3), bands, Advice(bands));
    }

    // log2(build / shot), with a small floor so black on black reads 0 rather than a huge number.
    private static double Stops(double build, double shot) => Math.Log2((build + 0.02) / (shot + 0.02));

    private static double Lum(byte[] rgba, int i) => ((0.2126 * rgba[i * 4]) + (0.7152 * rgba[(i * 4) + 1]) + (0.0722 * rgba[(i * 4) + 2])) / 255.0;

    private static double Contrast(List<double> v)
    {
        if (v.Count == 0)
        {
            return 0;
        }

        var s = v.OrderBy(x => x).ToList();
        return s[(int)(0.95 * (s.Count - 1))] - s[(int)(0.05 * (s.Count - 1))];
    }

    private static string Advice(List<Band> bands)
    {
        var tips = new List<string>();
        foreach (Band b in bands.Where(b => b.Share >= MinShare && Math.Abs(b.Stops) >= 0.5).OrderByDescending(b => b.Share * Math.Abs(b.Stops)))
        {
            string dir = b.Stops > 0 ? "brighter" : "darker";
            string fix = (b.Name, b.Stops > 0) switch
            {
                ("open", true) => "pick a darker sky (ref.match_sky) or lower the fog",
                ("open", false) => "pick a brighter sky (ref.match_sky)",
                ("ceiling", true) => "hang the lights lower or shine them down (spots), and keep long ranges off the ceiling",
                ("wall", true) => "shorten the wall lamps' range or move them off the wall",
                (_, true) => "dim the lights (on_intensity, range) or the ambient",
                ("floor", false) => "add or lengthen the lights over the floor",
                _ => "add lights or raise the ambient",
            };
            tips.Add($"{b.Name} {Math.Abs(b.Stops):0.0} stops {dir} than the shot: {fix}");
        }

        return tips.Count == 0 ? "Exposure matches the shot within half a stop in every band." : string.Join("; ", tips) + ".";
    }
}
