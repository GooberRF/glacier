using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using Ged.Core.Editing.Organic;
using Ged.Core.IO.Rfl.Sections;
using Ged.Core.Lighting.Alpine;
using Ged.Core.Model;

namespace Ged.Core.Spatial;

/// <summary>
/// How a level's baked lighting reads, from its stored lightmaps (Lua <c>spatial.lighting</c>, the <c>lighting</c>
/// spatial operation): every lightmap texel of the room shells (structural faces with a lightmap; sky, full-bright,
/// invisible, liquid, portal and detail faces left out) is mapped back onto its face, classed floor / wall / ceiling by
/// the face normal, and weighted by the world area it covers. Per compiled room and for the whole selection it gives
/// each class's mean luminance (0-1, Rec. 709 of the lightmap texel), its spread (coefficient of variation, p10, p90),
/// the wall-to-floor and ceiling-to-floor ratios, the upper-to-lower wall ratio and the shell's overall variation:
/// the figures that tell pools of light, lamp scallops and dark ceilings from an even fill. Stock and Glacier bakes
/// write the same stock lightmap pages, so the numbers compare directly between a kit build and a stock level.
/// </summary>
public static class BakedLighting
{
    /// <summary>One texel's reading.</summary>
    private readonly record struct Texel(double Lum, double Weight, int Class, double Height);

    private const int Floor = 0, Wall = 1, Ceiling = 2;

    /// <summary>Faces that are not part of a lit room shell.</summary>
    private const FaceFlags Skipped = FaceFlags.ShowSky | FaceFlags.FullBright | FaceFlags.IsInvisible | FaceFlags.LiquidSurface | FaceFlags.IsDetail;

    /// <summary>
    /// Reads the lighting of <paramref name="geo"/> from <paramref name="pages"/>. <paramref name="region"/> limits it
    /// to the texels inside; <paramref name="maxRooms"/> caps the room list (largest floor first); rooms with less than
    /// <paramref name="minFloor"/> m² of lit floor are left out of the list (they still count in the totals).
    /// </summary>
    public static JsonObject Measure(Geometry geo, IReadOnlyList<Lightmap> pages, SpatialRegion? region, int maxRooms, double minFloor, CancellationToken ct = default) =>
        Measure(geo, pages, null, region, maxRooms, minFloor, ct);

    /// <summary>
    /// As <see cref="Measure(Geometry, IReadOnlyList{Lightmap}, SpatialRegion?, int, double, CancellationToken)"/>, reading
    /// a surface from its Alpine chart in <paramref name="alpine"/> when it has one (what Alpine Faction draws on
    /// Direct3D 11) and from its stock lightmap page otherwise.
    /// </summary>
    public static JsonObject Measure(Geometry geo, IReadOnlyList<Lightmap> pages, AlpineLightmapAtlas? alpine, SpatialRegion? region, int maxRooms, double minFloor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(geo);
        ArgumentNullException.ThrowIfNull(pages);
        if (alpine is not null && !ReferenceEquals(alpine.Geometry, geo))
        {
            alpine = null;
        }

        int charted = 0;
        var perRoom = new Dictionary<int, List<Texel>>();
        int faces = 0;
        for (int fi = 0; fi < geo.Faces.Count; fi++)
        {
            if ((fi & 1023) == 0)
            {
                ct.ThrowIfCancellationRequested();
            }

            Face f = geo.Faces[fi];
            if (f.IsPortalFace || (((FaceFlags)f.Flags) & Skipped) != 0 || f.SurfaceIndex < 0 || f.SurfaceIndex >= geo.Surfaces.Count
                || f.Vertices.Count < 3 || f.RoomIndex < 0 || f.RoomIndex >= geo.Rooms.Count || geo.Rooms[f.RoomIndex].IsSkyroom != 0)
            {
                continue;
            }

            if (f.Vertices.Any(v => v.LightmapCoords is null || v.Index < 0 || v.Index >= geo.Vertices.Count))
            {
                continue;
            }

            Surface su = geo.Surfaces[f.SurfaceIndex];
            Image? img = null;
            if (alpine is not null && f.SurfaceIndex < alpine.Charts.Length && !alpine.Charts[f.SurfaceIndex].Geometry.IsEmpty
                && alpine.ChartImage(f.SurfaceIndex) is { } chart)
            {
                // The chart texel of a stock lightmap UV, as Alpine's shader maps it (AlpineLightmapLayout.ChartTexelFromPageUv).
                AlpineSurfaceChart c = alpine.Charts[f.SurfaceIndex];
                int stock = alpine.StockPage;
                img = new Image(chart, c.Geometry.Cw, c.Geometry.Ch, uv =>
                {
                    (float cu, float cv) = AlpineLightmapLayout.ChartTexelFromPageUv(uv.U, uv.V, stock, stock, su.X, su.Y, c.KU, c.KV);
                    return (cu - 0.5, cv - 0.5);
                });
                charted++;
            }
            else if (su.LightmapIndex >= 0 && su.LightmapIndex < pages.Count && pages[su.LightmapIndex] is { Width: > 0, Height: > 0 } lm && lm.Pixels.Length >= lm.Width * lm.Height * 3)
            {
                int w = lm.Width, h = lm.Height;
                img = new Image(lm.Pixels, w, h, uv => ((uv.U * w) - 0.5, (uv.V * h) - 0.5));
            }

            if (img is null)
            {
                continue;
            }

            double ny = f.Plane.Normal.Y;
            int cls = ny >= 0.7 ? Floor : ny <= -0.7 ? Ceiling : Wall;
            if (!perRoom.TryGetValue(f.RoomIndex, out List<Texel>? list))
            {
                perRoom[f.RoomIndex] = list = new List<Texel>();
            }

            faces++;
            Sample(geo, f, img, cls, region, list);
        }

        var all = new List<Texel>();
        var rooms = new List<(int Room, JsonObject Json, double FloorArea)>();
        foreach (int room in perRoom.Keys.OrderBy(k => k))
        {
            List<Texel> t = perRoom[room];
            if (t.Count == 0)
            {
                continue;
            }

            Room rm = geo.Rooms[room];
            Vec3 mn = new(Math.Min(rm.Aabb.P1.X, rm.Aabb.P2.X), Math.Min(rm.Aabb.P1.Y, rm.Aabb.P2.Y), Math.Min(rm.Aabb.P1.Z, rm.Aabb.P2.Z));
            Vec3 mx = new(Math.Max(rm.Aabb.P1.X, rm.Aabb.P2.X), Math.Max(rm.Aabb.P1.Y, rm.Aabb.P2.Y), Math.Max(rm.Aabb.P1.Z, rm.Aabb.P2.Z));
            // The height span of the room's measured texels decides upper and lower wall: the room's own span, or the
            // part of it inside the selection (a level compiled as one room is measured region by region).
            double y0 = t.Min(x => x.Height), y1 = t.Max(x => x.Height);
            List<Texel> rel = t.Select(x => x with { Height = y1 - y0 > 1e-3 ? (x.Height - y0) / (y1 - y0) : 0.5 }).ToList();
            all.AddRange(rel);
            JsonObject j = Reading(rel);
            double floorArea = rel.Where(x => x.Class == Floor).Sum(x => x.Weight);
            j["room"] = room;
            j["pos"] = new JsonArray(R((mn.X + mx.X) / 2), R((mn.Y + mx.Y) / 2), R((mn.Z + mx.Z) / 2));
            j["size"] = new JsonArray(R(mx.X - mn.X), R(mx.Y - mn.Y), R(mx.Z - mn.Z));
            j["floor_area"] = R(floorArea);
            j["outside"] = rm.IsOutside != 0;
            rooms.Add((room, j, floorArea));
        }

        JsonObject result = all.Count > 0 ? Reading(all) : new JsonObject();
        result["faces"] = faces;
        result["lightmap_pages"] = pages.Count;
        result["source"] = charted > 0 ? "alpine charts" : "stock lightmaps";
        result["source"] = charted > 0 ? "alpine charts" : "stock lightmaps";
        result["rooms"] = new JsonArray(rooms.Where(r => r.FloorArea >= minFloor).OrderByDescending(r => r.FloorArea).ThenBy(r => r.Room)
            .Take(Math.Max(0, maxRooms)).Select(r => (JsonNode)r.Json).ToArray());
        result["read"] = "Luminance 0-1 of the baked lightmaps on the room shells (structural faces). Stock rooms: wall_to_floor about 0.6-1.0, "
            + "ceiling_to_floor under the walls', variation (cv) 0.35 or more; an even fill reads cv under 0.25 with walls and ceilings as bright as the floor.";
        if (all.Count == 0)
        {
            result["note"] = pages.Count == 0
                ? "The level has no baked lightmaps: bake it (ops.light(), glacier-cli light) and measure again."
                : "No lit room-shell texel lies in the selection.";
        }

        return result;
    }

    /// <summary>The stock lightmap pages stored in <paramref name="rfl"/> (the first lightmaps section, as the renderer reads them).</summary>
    public static IReadOnlyList<Lightmap> Pages(IO.Rfl.RflFile rfl)
    {
        ArgumentNullException.ThrowIfNull(rfl);
        foreach (IO.Rfl.RflSection s in rfl.Sections)
        {
            if (s.Content is LightmapsSection lm)
            {
                return lm.Lightmaps;
            }
        }

        return Array.Empty<Lightmap>();
    }

    // Every texel whose centre falls inside the face (a fan of triangles in lightmap pixel space), weighted by the
    // world area it stands for; a triangle too small to hold a texel centre reads the texel under its centroid.
    /// <summary>A lightmap image (RGB8) and the map from a face vertex's stock lightmap UV to its texel coordinate (0 = the first texel's centre).</summary>
    private sealed record Image(byte[] Pixels, int Width, int Height, Func<Uv, (double X, double Y)> Texel);

    /// <summary>At most about this many texels are read per triangle (a coarser stride over larger ones).</summary>
    private const int MaxTexelsPerTriangle = 2048;

    private static void Sample(Geometry geo, Face f, Image lm, int cls, SpatialRegion? region, List<Texel> into)
    {
        int w = lm.Width, h = lm.Height;
        Vec3d P(int i)
        {
            Vec3 v = geo.Vertices[f.Vertices[i].Index];
            return new Vec3d(v.X, v.Y, v.Z);
        }

        (double X, double Y) T(int i) => lm.Texel(f.Vertices[i].LightmapCoords!.Value);

        Vec3d p0 = P(0);
        (double X, double Y) t0 = T(0);
        for (int k = 1; k + 1 < f.Vertices.Count; k++)
        {
            Vec3d p1 = P(k), p2 = P(k + 1);
            (double X, double Y) t1 = T(k), t2 = T(k + 1);
            double area = p1.Sub(p0).Cross(p2.Sub(p0)).Length / 2;
            double den = ((t1.Y - t2.Y) * (t0.X - t2.X)) + ((t2.X - t1.X) * (t0.Y - t2.Y));
            if (area < 1e-6)
            {
                continue;
            }

            var hits = new List<(double Lum, Vec3d Pos)>();
            if (Math.Abs(den) > 1e-9)
            {
                int xa = Math.Max(0, (int)Math.Floor(Math.Min(t0.X, Math.Min(t1.X, t2.X)))), xb = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(t0.X, Math.Max(t1.X, t2.X))));
                int ya = Math.Max(0, (int)Math.Floor(Math.Min(t0.Y, Math.Min(t1.Y, t2.Y)))), yb = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(t0.Y, Math.Max(t1.Y, t2.Y))));
                int stride = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Abs(den) / 2 / MaxTexelsPerTriangle)));
                for (int y = ya; y <= yb; y += stride)
                {
                    for (int x = xa; x <= xb; x += stride)
                    {
                        double a = (((t1.Y - t2.Y) * (x - t2.X)) + ((t2.X - t1.X) * (y - t2.Y))) / den;
                        double b = (((t2.Y - t0.Y) * (x - t2.X)) + ((t0.X - t2.X) * (y - t2.Y))) / den;
                        double c = 1 - a - b;
                        if (a < -1e-9 || b < -1e-9 || c < -1e-9)
                        {
                            continue;
                        }

                        hits.Add((Lum(lm, x, y), p0.Scale(a).Add(p1.Scale(b)).Add(p2.Scale(c))));
                    }
                }
            }

            if (hits.Count == 0)
            {
                int cx = Math.Clamp((int)Math.Round((t0.X + t1.X + t2.X) / 3), 0, w - 1), cy = Math.Clamp((int)Math.Round((t0.Y + t1.Y + t2.Y) / 3), 0, h - 1);
                hits.Add((Lum(lm, cx, cy), p0.Add(p1).Add(p2).Scale(1.0 / 3)));
            }

            double weight = area / hits.Count;
            foreach ((double lum, Vec3d pos) in hits)
            {
                if (region is null || region.Contains(pos))
                {
                    into.Add(new Texel(lum, weight, cls, pos.Y));
                }
            }
        }
    }

    private static double Lum(Image lm, int x, int y)
    {
        int o = ((y * lm.Width) + x) * 3;
        return ((0.2126 * lm.Pixels[o]) + (0.7152 * lm.Pixels[o + 1]) + (0.0722 * lm.Pixels[o + 2])) / 255.0;
    }

    // The figures of one set of texels (heights already relative to their room: 0 = its floor, 1 = its top).
    private static JsonObject Reading(List<Texel> t)
    {
        JsonObject? floor = Band(t.Where(x => x.Class == Floor).ToList());
        JsonObject? wall = Band(t.Where(x => x.Class == Wall).ToList());
        JsonObject? ceiling = Band(t.Where(x => x.Class == Ceiling).ToList());
        double? fm = Mean(t, Floor), wm = Mean(t, Wall), cm = Mean(t, Ceiling);
        List<Texel> upper = t.Where(x => x.Class == Wall && x.Height >= 0.5).ToList(), lower = t.Where(x => x.Class == Wall && x.Height < 0.5).ToList();
        double? um = upper.Count > 0 ? WeightedMean(upper) : null, lm = lower.Count > 0 ? WeightedMean(lower) : null;
        return new JsonObject
        {
            ["mean"] = R(WeightedMean(t)),
            ["cv"] = R(Cv(t)),
            ["floor"] = floor,
            ["wall"] = wall,
            ["ceiling"] = ceiling,
            ["wall_to_floor"] = fm is > 1e-4 && wm is double a ? R(a / fm.Value) : null,
            ["ceiling_to_floor"] = fm is > 1e-4 && cm is double c ? R(c / fm.Value) : null,
            ["upper_to_lower_wall"] = lm is > 1e-4 && um is double u ? R(u / lm.Value) : null,
            ["area"] = R(t.Sum(x => x.Weight)),
        };
    }

    private static JsonObject? Band(List<Texel> t)
    {
        if (t.Count == 0)
        {
            return null;
        }

        return new JsonObject
        {
            ["mean"] = R(WeightedMean(t)),
            ["cv"] = R(Cv(t)),
            ["p10"] = R(Percentile(t, 0.10)),
            ["p90"] = R(Percentile(t, 0.90)),
            ["area"] = R(t.Sum(x => x.Weight)),
        };
    }

    private static double? Mean(List<Texel> t, int cls)
    {
        double w = 0, s = 0;
        foreach (Texel x in t)
        {
            if (x.Class == cls)
            {
                w += x.Weight;
                s += x.Weight * x.Lum;
            }
        }

        return w > 0 ? s / w : null;
    }

    private static double WeightedMean(List<Texel> t)
    {
        double w = 0, s = 0;
        foreach (Texel x in t)
        {
            w += x.Weight;
            s += x.Weight * x.Lum;
        }

        return w > 0 ? s / w : 0;
    }

    private static double Cv(List<Texel> t)
    {
        double m = WeightedMean(t);
        if (m < 1e-6)
        {
            return 0;
        }

        double w = 0, v = 0;
        foreach (Texel x in t)
        {
            w += x.Weight;
            v += x.Weight * (x.Lum - m) * (x.Lum - m);
        }

        return w > 0 ? Math.Sqrt(v / w) / m : 0;
    }

    private static double Percentile(List<Texel> t, double q)
    {
        List<Texel> s = t.OrderBy(x => x.Lum).ToList();
        double total = s.Sum(x => x.Weight), acc = 0;
        foreach (Texel x in s)
        {
            acc += x.Weight;
            if (acc >= q * total)
            {
                return x.Lum;
            }
        }

        return s[^1].Lum;
    }

    private static double R(double v) => Math.Round(v, 3);
}
