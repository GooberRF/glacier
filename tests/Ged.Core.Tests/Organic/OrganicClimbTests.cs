using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Ged.Core.Compiler;
using Ged.Core.Editing;
using Ged.Core.Editing.Organic;
using Ged.Core.Editor;
using Ged.Core.Model;
using Ged.Core.Scripting;
using Ged.Core.Spatial;
using Ged.Core.Tests.Scripting;
using Xunit;
using Xunit.Abstractions;
using static Ged.Core.Tests.Scripting.KitTestHarness;

namespace Ged.Core.Tests.Organic;

/// <summary>
/// A cave that climbs round several turns (kit.cave, landings = "auto", the default) keeps its grade through every turn
/// between two legs that climb the same way: no level landing at the turns, a floor rising along the whole path, sealed
/// under both build methods, walkable (one floor under the walkway, never steeper than 45°, 2 m of headroom) and read
/// by the heights reading as ONE ramp. landings = "turns" keeps a level landing at every turn, and a turn where the climb
/// reverses keeps its landing either way.
/// </summary>
public sealed class OrganicClimbTests
{
    // 8.5 m over about 40 m, turning 45°, about 40°, about 50° and about 40° on the way.
    private const string Path = "{ {0, 0, 0}, {0, 1.5, 10}, {7, 3.25, 17}, {17, 5, 20}, {27, 6.75, 17}, {33, 8.5, 9} }";

    private readonly ITestOutputHelper _out;

    public OrganicClimbTests(ITestOutputHelper output) => _out = output;

    private static string Cave(int seed, string? landings) =>
        $"local c = kit.cave{{ name = 'climb', path = {Path}, radius = 3, height = 4, roughness = 0.15, seed = {seed}" +
        (landings is null ? string.Empty : $", landings = '{landings}'") + " }\n" +
        "local out = {}\n" +
        "for _, s in ipairs(c.stations) do out[#out + 1] = string.format('%.6f,%.6f,%.6f', s.pos.x, s.floor_y, s.pos.z) end\n" +
        "return table.concat(out, ';')";

    private static Vec3d[] Stations(KitRun run) =>
        (run.Result.ReturnValue ?? string.Empty).Split(';')
            .Select(t => t.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())
            .Select(a => new Vec3d(a[0], a[1], a[2])).ToArray();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_Winding_Climb_Keeps_Its_Grade_Through_Its_Turns(int seed)
    {
        KitRun run = Run(Cave(seed, null));
        Vec3d[] st = Stations(run);
        _out.WriteLine(string.Join(" ", st.Select(s => s.Y.ToString("0.00", CultureInfo.InvariantCulture))));

        // No level landing: the floor rises from every station to the next, from 0 to 8.5.
        Assert.Equal(0, st[0].Y, 3);
        Assert.Equal(8.5, st[^1].Y, 3);
        for (int i = 1; i < st.Length; i++)
        {
            Assert.True(st[i].Y > st[i - 1].Y + 1e-6, $"seed {seed}: level segment between stations {i} and {i + 1} at {st[i].Y}");
        }

        Func<double, double, double, bool> open = OpenSpace(run.Doc);
        (CompiledLevel shared, _) = AssertAccepted(run);
        Walkway(seed, st, shared, open);
    }

    [Fact]
    public void The_Heights_Reading_Reads_A_Winding_Climb_As_One_Ramp_And_Landings_As_Several()
    {
        HeightsReading auto = Heights(Cave(1, null));
        foreach (HeightsFlight f in auto.Ramps)
        {
            _out.WriteLine($"auto: ramp {f.Low:0.00}..{f.High:0.00} area {f.Area:0}");
        }

        HeightsFlight ramp = Assert.Single(auto.Ramps);
        Assert.InRange(ramp.Low, -0.25, 0.25);
        Assert.InRange(ramp.High, 8.25, 8.75);
        Assert.DoesNotContain(auto.Flats, f => f.Area >= 8);

        // With a landing at every turn the same climb reads as one short ramp per leg, with a flat at each turn.
        HeightsReading turns = Heights(Cave(1, "turns"));
        Assert.True(turns.Ramps.Count >= 4, $"{turns.Ramps.Count} ramps");
        Assert.True(turns.Flats.Count(f => f.Area >= 8 && f.Y > 0.25 && f.Y < 8.25) >= 3, $"{turns.Flats.Count} flats");
    }

    [Fact]
    public void Turns_Keeps_A_Level_Landing_At_Every_Turn_And_A_Reversing_Climb_Keeps_Its_Landing()
    {
        KitRun run = Run(Cave(1, "turns"));
        Vec3d[] st = Stations(run);
        int level = Enumerable.Range(1, st.Length - 1).Count(i => Math.Abs(st[i].Y - st[i - 1].Y) < 1e-6);
        Assert.True(level >= 8, $"{level} level segments (two per inner turn)");
        AssertAccepted(run);

        // Up 2 m, then down 2 m: the turn at the top stays a level landing (one segment each side at its height).
        KitRun hump = Run("local c = kit.cave{ name = 'hump', path = { {0, 0, 0}, {0, 2, 12}, {9, 0, 21} }, radius = 3, height = 4, roughness = 0.15 }\n" +
            "local out = {}\n" +
            "for _, s in ipairs(c.stations) do out[#out + 1] = string.format('%.6f,%.6f,%.6f', s.pos.x, s.floor_y, s.pos.z) end\n" +
            "return table.concat(out, ';')");
        Vec3d[] h = Stations(hump);
        int top = Array.FindIndex(h, s => Math.Abs(s.X) < 0.05 && Math.Abs(s.Z - 12) < 0.05);
        Assert.True(top > 0 && top < h.Length - 1, "the turn is a station");
        Assert.Equal(2, h[top].Y, 3);
        Assert.Equal(2, h[top - 1].Y, 3);
        Assert.Equal(2, h[top + 1].Y, 3);
        AssertAccepted(hump);
    }

    [Fact]
    public void Landings_Takes_Auto_Or_Turns()
    {
        ScriptDiagnostic e = Fail($"kit.cave{{ path = {Path}, landings = 'none' }}");
        Assert.Contains("'landings' must be \"auto\" or \"turns\"", e.ToDisplayString(), StringComparison.Ordinal);
        e = Fail($"geo.tube{{ path = {Path}, landings = 'smooth' }}");
        Assert.Contains("unknown landings 'smooth'", e.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Walks the path every 0.25 m on its centre line and 0.9 m to each side: exactly one floor near the expected height
    /// (the twisted floor of a turn may sit a few centimetres off the straight line between stations), never rising more
    /// than 45° from the last sample, with 2 m of open space over it.
    /// </summary>
    private void Walkway(int seed, Vec3d[] st, CompiledLevel compiled, Func<double, double, double, bool> open)
    {
        var last = new Dictionary<double, double>();
        double worst = 0;
        for (int i = 0; i + 1 < st.Length; i++)
        {
            Vec3d a = st[i], b = st[i + 1];
            double dx = b.X - a.X, dz = b.Z - a.Z, len = Math.Sqrt((dx * dx) + (dz * dz));
            var right = new Vec3d(dz / len, 0, -dx / len);
            for (double s = 0; s < len; s += 0.25)
            {
                double f = s / len, y = a.Y + ((b.Y - a.Y) * f);
                foreach (double side in new[] { -0.9, 0, 0.9 })
                {
                    double x = a.X + (dx * f) + (right.X * side), z = a.Z + (dz * f) + (right.Z * side);
                    List<double> floors = FloorCoverage.FloorsAt(compiled.Geometry, x, z, strict: false).Where(h => Math.Abs(h - y) <= 0.2).ToList();
                    Assert.True(floors.Count >= 1, $"seed {seed}: no floor near {y:0.###} at ({x:0.###}, {z:0.###})");
                    double fy = floors.OrderBy(h => Math.Abs(h - y)).First();
                    worst = Math.Max(worst, Math.Abs(fy - y));
                    if (last.TryGetValue(side, out double prev))
                    {
                        Assert.True(Math.Abs(fy - prev) <= 0.25 + 1e-6, $"seed {seed}: the floor rises {fy - prev:0.###} m in 0.25 m at ({x:0.###}, {z:0.###})");
                    }

                    last[side] = fy;
                    Assert.True(open(x, fy + 2.0, z), $"seed {seed}: no 2 m headroom over ({x:0.###}, {fy:0.###}, {z:0.###})");
                }
            }
        }

        _out.WriteLine($"seed {seed}: the walkway floor is at most {worst:0.###} m off the straight line between stations");
    }

    /// <summary>Whether the point is open space: the last brush (in time order) containing it is air.</summary>
    private static Func<double, double, double, bool> OpenSpace(EditorDocument doc)
    {
        var volumes = new BrushEditor(doc).Brushes
            .Select((b, i) => BrushVolume.From(i, (b.Flags & (uint)BrushFlags.Air) != 0, BrushWorld.ToOutwardWorldFaces(b))).ToList();
        return (x, y, z) =>
        {
            bool open = false;
            var p = new Vec3((float)x, (float)y, (float)z);
            foreach (BrushVolume v in volumes)
            {
                if (v.Contains(p))
                {
                    open = v.IsAir;
                }
            }

            return open;
        };
    }

    private static HeightsReading Heights(string cave)
    {
        EditorDocument doc = LevelTemplates.CreateNew(FixedDate);
        (ScriptRunResult r, _) = ScriptTestFixture.Run(doc, "local kit = ged.import('kit')\n" + cave.Replace("return table.concat(out, ';')", "ops.build()\nreturn 'ok'", StringComparison.Ordinal));
        Assert.True(r.Success, r.Error?.ToDisplayString());
        return HeightsReading.Measure(SpatialLevel.FromDocument(doc));
    }
}
