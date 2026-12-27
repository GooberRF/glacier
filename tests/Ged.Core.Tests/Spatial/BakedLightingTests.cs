using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Ged.Core.Analysis.Recreation;
using Ged.Core.Editing.Organic;
using Ged.Core.Model;
using Ged.Core.Spatial;
using Xunit;

namespace Ged.Core.Tests.Spatial;

public class BakedLightingTests
{
    // One 4 x 4 m face per class, each mapped onto its own 8 x 8 texel block of one 32 x 32 lightmap page, the block filled
    // with one grey level (a lower and an upper half for the wall).
    private static (Geometry Geo, List<Lightmap> Pages) Shell(byte floor, byte wallLow, byte wallHigh, byte ceiling)
    {
        var g = new Geometry();
        g.Rooms.Add(new Room { Aabb = new Aabb(new Vec3(0, 0, 0), new Vec3(4, 4, 4)) });
        var page = new Lightmap { Width = 32, Height = 32, Pixels = new byte[32 * 32 * 3] };
        void Fill(int bx, int by, int h, byte v)
        {
            for (int y = by; y < by + h; y++)
            {
                for (int x = bx; x < bx + 8; x++)
                {
                    int o = ((y * 32) + x) * 3;
                    page.Pixels[o] = page.Pixels[o + 1] = page.Pixels[o + 2] = v;
                }
            }
        }

        void Face(Vec3 n, Vec3[] corners, int bx, int by)
        {
            int first = g.Vertices.Count;
            g.Vertices.AddRange(corners);
            g.Surfaces.Add(new Surface { LightmapIndex = 0, X = (byte)bx, Y = (byte)by, W = 8, H = 8 });
            var f = new Face { Plane = new RfPlane(n, 0), Texture = 0, SurfaceIndex = g.Surfaces.Count - 1, RoomIndex = 0 };
            // corner k of a quad (0,0) (1,0) (1,1) (0,1) in the block's texel space
            (float U, float V)[] t = { (0, 0), (1, 0), (1, 1), (0, 1) };
            for (int k = 0; k < 4; k++)
            {
                f.Vertices.Add(new FaceVertex { Index = first + k, LightmapCoords = new Uv((bx + (8 * t[k].U)) / 32f, (by + (8 * t[k].V)) / 32f) });
            }

            g.Faces.Add(f);
        }

        g.Textures.Add("wall.tga");
        Fill(0, 0, 8, floor);
        Face(new Vec3(0, 1, 0), new[] { new Vec3(0, 0, 0), new Vec3(4, 0, 0), new Vec3(4, 0, 4), new Vec3(0, 0, 4) }, 0, 0);
        // the wall: V 0 at its top (y 4), so the block's top rows are its upper half
        Fill(8, 0, 4, wallHigh);
        Fill(8, 4, 4, wallLow);
        Face(new Vec3(0, 0, -1), new[] { new Vec3(0, 4, 4), new Vec3(4, 4, 4), new Vec3(4, 0, 4), new Vec3(0, 0, 4) }, 8, 0);
        Fill(16, 0, 8, ceiling);
        Face(new Vec3(0, -1, 0), new[] { new Vec3(0, 4, 0), new Vec3(4, 4, 0), new Vec3(4, 4, 4), new Vec3(0, 4, 4) }, 16, 0);
        return (g, new List<Lightmap> { page });
    }

    private static double D(JsonNode? n) => n!.GetValue<double>();

    [Fact]
    public void Floor_Wall_And_Ceiling_Read_Apart_With_Their_Ratios()
    {
        (Geometry g, List<Lightmap> pages) = Shell(200, 100, 100, 50);
        JsonObject r = BakedLighting.Measure(g, pages, null, 10, 0);
        Assert.Equal(200 / 255.0, D(r["floor"]!["mean"]), 2);
        Assert.Equal(0.5, D(r["wall_to_floor"]), 2);
        Assert.Equal(0.25, D(r["ceiling_to_floor"]), 2);
        Assert.Equal(0, D(r["floor"]!["cv"]), 3);
        Assert.True(D(r["cv"]) > 0.3, "three different levels vary");
        Assert.Single(r["rooms"]!.AsArray());
        Assert.Equal("stock lightmaps", r["source"]!.GetValue<string>());
    }

    [Fact]
    public void Upper_Walls_Read_Against_Lower_Walls()
    {
        (Geometry g, List<Lightmap> pages) = Shell(200, 160, 40, 50);
        JsonObject r = BakedLighting.Measure(g, pages, null, 10, 0);
        Assert.Equal(0.25, D(r["upper_to_lower_wall"]), 1);
    }

    [Fact]
    public void A_Region_Keeps_Only_The_Texels_Inside_It()
    {
        (Geometry g, List<Lightmap> pages) = Shell(200, 100, 100, 50);
        JsonObject r = BakedLighting.Measure(g, pages, SpatialRegion.Box(new Vec3d(-1, -0.5, -1), new Vec3d(5, 0.2, 5)), 10, 0);
        Assert.NotNull(r["floor"]);
        Assert.Null(r["wall"]);
        Assert.Null(r["ceiling"]);
    }

    [Fact]
    public void A_Level_Without_Lightmaps_Says_To_Bake()
    {
        (Geometry g, _) = Shell(200, 100, 100, 50);
        JsonObject r = BakedLighting.Measure(g, new List<Lightmap>(), null, 10, 0);
        Assert.Contains("bake", r["note"]!.GetValue<string>());
    }
}

public class ShotExposureTests
{
    [Fact]
    public void A_Darker_Build_Reads_Negative_Stops_Per_Band()
    {
        const int W = 4, H = 2;
        byte[] shot = new byte[W * H * 4], build = new byte[W * H * 4];
        for (int i = 0; i < W * H; i++)
        {
            // top row: walls, shot 128 / build 64 (one stop darker, about); bottom row: floor, equal
            byte s = 128, b = (byte)(i < W ? 64 : 128);
            shot[i * 4] = shot[(i * 4) + 1] = shot[(i * 4) + 2] = s;
            build[i * 4] = build[(i * 4) + 1] = build[(i * 4) + 2] = b;
            shot[(i * 4) + 3] = build[(i * 4) + 3] = 255;
        }

        ShotExposure.Result r = ShotExposure.Compare(shot, build, W, H, i => i < W ? 1 : 0);
        ShotExposure.Band wall = r.Bands.Single(x => x.Name == "wall"), floor = r.Bands.Single(x => x.Name == "floor");
        Assert.InRange(wall.Stops, -1.0, -0.8);
        Assert.Equal(0, floor.Stops, 2);
        Assert.InRange(r.Error, 0.4, 0.5);
        Assert.Contains("wall", r.Advice);
    }
}

public class StockSkiesTests
{
    [Fact]
    public void A_Near_Black_Sky_Picks_A_Night_Sky_And_A_Bright_Blue_One_The_Day_Sky()
    {
        // mean colours of the stock sky textures, roughly as the stock library holds them
        var means = new Dictionary<string, double[]>
        {
            ["Sky_Blu01_01.tga"] = new double[] { 120, 160, 220 },
            ["starfield_blues01.tga"] = new double[] { 12, 14, 26 },
            ["sky_towersky05.tga"] = new double[] { 180, 110, 60 },
        };
        List<StockSkies.Match> dark = StockSkies.Rank(new double[] { 10, 10, 20 }, t => means.TryGetValue(t, out double[]? m) ? m : null);
        Assert.Equal("night_city", dark[0].Sky.Name);
        List<StockSkies.Match> day = StockSkies.Rank(new double[] { 110, 150, 215 }, t => means.TryGetValue(t, out double[]? m) ? m : null);
        Assert.Equal("blue_day", day[0].Sky.Name);
        Assert.Equal(3, day.Count); // setups whose textures are not mounted are left out
    }
}
public class ShotLightingIntensityTests
{
    [Fact]
    public void A_Mid_Grey_Shot_Asks_For_Lights_Strong_Enough_For_The_Kits_Short_Lights()
    {
        // a flat mid grey (luminance about 0.35): about 4.5 x 0.35 x 0.85 = 1.3 (2.5 x would give 0.74, a stop under what the kit's short lights need)
        const int W = 16, H = 16;
        byte[] rgba = new byte[W * H * 4];
        for (int i = 0; i < W * H; i++)
        {
            rgba[i * 4] = rgba[(i * 4) + 1] = rgba[(i * 4) + 2] = 89;
            rgba[(i * 4) + 3] = 255;
        }

        ShotLighting.Result r = ShotLighting.Estimate(RefImage.FromRgba(W, H, rgba), null, null);
        Assert.InRange(r.Intensity, 1.2, 1.45);
    }
}