using System;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Ged.Core.Tests.Scripting;

/// <summary>
/// The kit's level-wide surface budgets: the detail budget on round and repeated detail (pipes, railings, cylinders),
/// the organic budget fitted to its share (predictable, coarse rock still organic, a per-region override),
/// kit.rock_mass's band on a tall mass, and wall skins standing on the floor actually under them.
/// </summary>
public sealed class KitSurfaceBudgetTests
{
    private readonly ITestOutputHelper _out;

    public KitSurfaceBudgetTests(ITestOutputHelper output) => _out = output;

    private string Run(string body)
    {
        KitTestHarness.KitRun run = KitTestHarness.Run(body);
        string ret = run.Result.ReturnValue ?? string.Empty;
        _out.WriteLine(ret);
        return ret;
    }

    private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    // ---- The detail budget -------------------------------------------------------------------------------------------

    /// <summary>A 12 m hall: pipes along the floor and under the ceiling, a railing, a row of round columns.</summary>
    private const string DetailHall = """
        local out = {}
        for _, B in ipairs({ false, 24000, 10 }) do
          kit.defaults.detail_budget = B
          kit.room{ name = "hall" .. tostring(B), pos = { 0, 0, 0 }, size = { 30, 12, 30 } }
          local function faces(list) local n = 0 for _, b in ipairs(list) do n = n + b.face_count end return n end
          local low = kit.pipe_run{ name = "low", points = { { -12, 1, -10 }, { 12, 1, -10 } }, diameter = 0.3, count = 2 }
          local high = kit.pipe_run{ name = "high", points = { { -12, 10.5, 10 }, { 12, 10.5, 10 } }, diameter = 0.3, count = 2 }
          local rail = kit.railing{ name = "rail", from = { -12, 0, 5 }, to = { 12, 0, 5 }, side = "-z" }
          local cols = kit.pillar_row{ name = "cols", from = { -10, 0, 0 }, to = { 10, 0, 0 }, count = 5, height = 6, size = 1, shape = "cylinder", detail = true }
          out[#out + 1] = string.format("%d %d %d %d %d %d %d %d", faces(low.brushes), low.coarse, faces(high.brushes), high.coarse,
            faces(rail.brushes), rail.coarse, #rail.brushes, faces(cols.brushes))
          level.all_brushes():each(function(b) b:delete() end)
        end
        return table.concat(out, "|")
        """;

    [Fact]
    public void Detail_Budget_Keeps_Near_Floor_Detail_And_Coarsens_High_And_Pressed_Detail()
    {
        string[] rows = Run(DetailHall).Split('|');
        int[] off = rows[0].Split(' ').Select(I).ToArray(), dflt = rows[1].Split(' ').Select(I).ToArray(), press = rows[2].Split(' ').Select(I).ToArray();

        // Off and the default budget agree on everything near the floor (a level well under budget is unchanged).
        Assert.Equal(off[0], dflt[0]);
        Assert.Equal(1, dflt[1]);
        Assert.Equal(off[4], dflt[4]);
        Assert.Equal(off[6], dflt[6]);
        Assert.Equal(off[7], dflt[7]);

        // The pipes 10.5 m up are cut coarser (fewer sides, flanges and brackets).
        Assert.Equal(2, dflt[3]);
        Assert.True(dflt[2] < off[2], $"high pipes {dflt[2]} vs {off[2]}");

        // A level past its detail budget coarsens all of it: pipe sides, railing posts, column sides.
        Assert.Equal(3, press[1]);
        Assert.Equal(3, press[5]);
        Assert.True(press[0] < off[0], $"low pipes {press[0]} vs {off[0]}");
        Assert.True(press[2] < dflt[2], $"high pipes {press[2]} vs {dflt[2]}");
        Assert.True(press[4] < off[4] && press[6] < off[6], $"railing {press[4]} faces / {press[6]} pieces vs {off[4]} / {off[6]}");
        Assert.True(press[7] < off[7], $"columns {press[7]} vs {off[7]}");
    }

    // ---- kit.rock_mass band ------------------------------------------------------------------------------------------

    [Fact]
    public void Rock_Mass_Band_Sets_The_Strata_Of_A_Tall_Mass()
    {
        string got = Run("""
            local poly = { {0, 0}, {24, -3}, {30, 10}, {22, 24}, {4, 22}, {-4, 10} }
            local out = {}
            for _, band in ipairs({ 4, 6, 8 }) do
              local r = kit.rock_mass{ name = "mesa" .. band, poly = poly, y0 = 0, y1 = 21, band = band, seed = 4 }
              out[#out + 1] = r.count .. " " .. r.strata
              for _, b in ipairs(r.brushes) do b:delete() end
            end
            return table.concat(out, "|")
            """);
        int[][] v = got.Split('|').Select(s => s.Split(' ').Select(I).ToArray()).ToArray();
        // band 4 > 6 > 8: more, thinner strata give more pieces (above the view band too).
        Assert.True(v[0][1] > v[1][1] && v[1][1] > v[2][1], "strata " + got);
        Assert.True(v[0][0] > v[1][0] && v[1][0] > v[2][0], "pieces " + got);
    }

    // ---- The organic budget ------------------------------------------------------------------------------------------

    /// <summary>A 24 m canyon opening into a 9 m cave with two pillars (NAME: a unique suffix; OWN: the canyon's organic_budget).</summary>
    private const string Canyon = """
        local tr = kit.trace{ name = "tc" .. NAME, seed = 3, lights = false, regions = {
          { name = "canyon", kind = "canyon", floor = 0, height = 24, poly = {{-20, -16}, {10, -20}, {22, -6}, {20, 14}, {2, 20}, {-18, 10}}, organic_budget = OWN },
          { name = "cave", kind = "cave", floor = 0, height = 9, poly = {{23.5, -10}, {44, -10}, {46, 8}, {23.5, 10}}, pillars = 2 } },
          openings = { { a = "canyon", b = "cave", at = {22.7, 0}, width = 3 } } }
        local faces = 0
        level.brushes_tagged("kit", "trace_rock"):each(function(b) faces = faces + b.face_count end)
        """;

    [Fact]
    public void Organic_Budget_Fits_The_Rock_To_Its_Share_And_Keeps_It_Organic()
    {
        string got = Run("""
            local out = {}
            for i, B in ipairs({ 9000, 5500, 4500 }) do
              kit.defaults.organic_budget = B
            """ + "\n" + Canyon.Replace("NAME", "i", StringComparison.Ordinal).Replace("OWN", "nil", StringComparison.Ordinal) + "\n" + """
              local rb = tr.rock_budget
              local finds = 0
              if i == 3 then
                local a = level.audit{ build = "sealed", checks = "rock" }
                finds = #(a.findings or {})
              end
              out[#out + 1] = string.format("%.1f %d %d %.3f %d", faces * 0.45, rb.seen_estimate, rb.allowance, rb.fit, finds)
              level.all_brushes():each(function(b) b:delete() end)
            end
            return table.concat(out, "|")
            """);
        double[][] v = got.Split('|').Select(s => s.Split(' ').Select(D).ToArray()).ToArray();
        for (int i = 0; i < v.Length; i++)
        {
            // The fit measures what it builds: the seen facets it reports are the level's (within 5 %).
            Assert.True(Math.Abs(v[i][0] - v[i][1]) <= 0.05 * v[i][0] + 2, $"budget {i}: built {v[i][0]} vs estimate {v[i][1]}");
        }

        // The loose budget leaves the rock alone; binding budgets leave it at their share (5 % over to 15 % under), so the
        // rock follows the budget nearly in proportion.
        Assert.Equal(1.0, v[0][3], 3);
        for (int i = 1; i < v.Length; i++)
        {
            Assert.True(v[i][3] > 1, $"budget {i} fit {v[i][3]}");
            Assert.True(v[i][0] <= 1.05 * v[i][2] && v[i][0] >= 0.85 * v[i][2], $"budget {i}: seen {v[i][0]} vs share {v[i][2]}");
        }

        Assert.True(v[2][0] < v[1][0] && v[1][0] < v[0][0], got);

        // Coarse rock keeps its tilt and variety: no flat-sided (prism) findings.
        Assert.Equal(0, (int)v[2][4]);
    }

    [Fact]
    public void A_Region_Organic_Budget_Overrides_The_Level_Share()
    {
        string got = Run("""
            local out = {}
            for i = 1, 3 do
              local ov = ({ "none", 1200, false })[i]
              if ov == "none" then ov = nil end
              kit.defaults.organic_budget = (i == 3) and 1500 or 14000
            """ + "\n" + Canyon.Replace("NAME", "i", StringComparison.Ordinal).Replace("OWN", "ov", StringComparison.Ordinal) + "\n" + """
              local rg = tr.rock_budget and tr.rock_budget.regions and tr.rock_budget.regions.canyon
              local cn = 0
              level.brushes_tagged("kit.zone", "canyon"):each(function(b) if b:tags()["kit"] == "trace_rock" then cn = cn + 1 end end)
              out[#out + 1] = string.format("%d %.1f %.3f %d", cn, faces * 0.45, rg and rg.scale or 1, rg and rg.seen or -1)
              level.all_brushes():each(function(b) b:delete() end)
            end
            kit.defaults.organic_budget = false
            """ + "\n" + Canyon.Replace("NAME", "4", StringComparison.Ordinal).Replace("OWN", "nil", StringComparison.Ordinal) + "\n" + """
            local cn = 0
            level.brushes_tagged("kit.zone", "canyon"):each(function(b) if b:tags()["kit"] == "trace_rock" then cn = cn + 1 end end)
            out[#out + 1] = string.format("%d %.1f", cn, faces * 0.45)
            return table.concat(out, "|")
            """);
        string[] v = got.Split('|');
        string[] plain = v[0].Split(' '), own = v[1].Split(' ');
        // A canyon budget of 1,200 seen facets fits the canyon to it under the level's 14,000; the rest keeps its share.
        Assert.True(D(own[2]) > 1, got);
        Assert.True(I(own[3]) <= 1.05 * 1200 && I(own[3]) >= 0.85 * 1200, got);
        Assert.True(D(own[1]) < D(plain[1]), got);
        // organic_budget = false on the canyon under a tight level budget: the canyon keeps full facets, chunk for chunk
        // what it builds with the budget off (the cave still takes the tight share).
        string[] full = v[2].Split(' '), off = v[3].Split(' ');
        Assert.Equal(off[0], full[0]);
        Assert.True(D(full[1]) < D(off[1]), got);
    }
    // ---- Rock skins on the floor under them --------------------------------------------------------------------------

    [Fact]
    public void Rock_Skins_Stand_On_A_Sloped_Sky_Ramp_And_An_Organic_Yard()
    {
        string got = Run("""
            kit.defaults.rock_texture = "mtl_grey02_drt.tga" -- not a rock name: the audit reads the skin pieces as detail, not rock
            local tr = kit.trace{ name = "st", seed = 5, lights = false, regions = {
              { name = "yard", kind = "yard", floor = 0, ceiling = 14, ground = "organic", relief = 0.6, rock_edges = { 1, 4 },
                poly = { {0, 0}, {30, 0}, {30, 20}, {0, 20} } },
              { name = "ramp", kind = "ramp", floor = { 0, 4 }, climb = { 1, 0 }, sky = true, ceiling = 18, rock_edges = { 1, 3 },
                poly = { {30, 4}, {54, 4}, {54, 12}, {30, 12} } },
              { name = "top", kind = "yard", floor = 4, ceiling = 18, rock_edges = { 1, 2, 3 }, poly = { {54, 0}, {66, 0}, {66, 16}, {54, 16} } } } }
            -- the ramp rises 4 m over 24 m along x: no skin piece may lie under its floor, and its foot follows it
            local function fl(x) return 4 * math.max(0, math.min(24, x - 30)) / 24 end
            local pieces = {}
            level.brushes_tagged("kit.part", "ramp.skin"):each(function(b) local bb = b.bounds pieces[#pieces + 1] = { bb.min.x, bb.max.x, bb.min.y, bb.max.y, bb.min.z } end)
            local buried, bare = 0, 0
            for _, p in ipairs(pieces) do if p[2] > 30.5 and p[1] < 53.5 and p[4] < fl(p[1]) - 0.05 then buried = buried + 1 end end
            for _, side in ipairs({ 4, 12 }) do
              for x = 31, 53 do
                local ok = false
                for _, p in ipairs(pieces) do
                  if math.abs(p[5] - side) < 2.5 and p[1] <= x and p[2] >= x and p[3] <= fl(x) + 0.1 and p[4] >= fl(x) + 0.5 then ok = true break end
                end
                if not ok then bare = bare + 1 end
              end
            end
            local a = level.audit{ build = "sealed", checks = "props", max = 500 }
            local n = 0
            for _, f in ipairs(a.findings or {}) do
              local b = f.uid and level.find_brush(f.uid)
              if (f.kind == "floating" or f.kind == "sunk") and b and (b:tags()["kit.part"] or ""):find("%.skin$") then n = n + 1 end
            end
            return string.format("%d %d %d %d", n, buried, bare, #pieces)
            """);
        int[] v = got.Split(' ').Select(I).ToArray();
        Assert.True(v[3] > 20, got);
        Assert.Equal(0, v[1]); // nothing buried under the ramp
        Assert.Equal(0, v[2]); // the foot reaches the ramp's floor all along it
        Assert.Equal(0, v[0]); // no floating or sunk skin findings
    }
}
