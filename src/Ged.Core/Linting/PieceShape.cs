using System;
using System.Collections.Generic;
using System.Linq;
using Ged.Core.Editing.Organic;
using Ged.Core.Model;

namespace Ged.Core.Linting;

/// <summary>
/// A convex detail brush's world shape for the craft audit's prop readings: its world vertices, outward face planes,
/// the three principal axes of its vertices (its own length, width and height, sloped or diagonal ones included), and
/// the minimum-area rectangle of its plan footprint (<see cref="U"/> along its length, <see cref="V"/> across).
/// </summary>
internal sealed class PieceShape
{
    /// <summary>One face: outward unit normal, plane offset (n·p), centroid and corners (world).</summary>
    public sealed record FacePlane(Vec3d N, double D, Vec3d C, Vec3d[] Corners);

    private PieceShape(Vec3d[] vertices, List<FacePlane> faces, Vec3d mid, Vec3d[] axes)
    {
        Vertices = vertices;
        Faces = faces;
        Mid = mid;
        Axes = axes;
    }

    /// <summary>The world vertices.</summary>
    public Vec3d[] Vertices { get; }

    /// <summary>The faces with a usable plane (area over a few cm²).</summary>
    public List<FacePlane> Faces { get; }

    /// <summary>The vertex centroid.</summary>
    public Vec3d Mid { get; }

    /// <summary>The principal axes of the vertices (unit vectors, longest spread first).</summary>
    public Vec3d[] Axes { get; }

    /// <summary>The plan footprint's long direction (unit, y = 0) and its perpendicular.</summary>
    public Vec3d U { get; private set; } = new(1, 0, 0);

    /// <inheritdoc cref="U"/>
    public Vec3d V { get; private set; } = new(0, 0, 1);

    /// <summary>The footprint's extent along <see cref="U"/> and <see cref="V"/> (plan coordinates u = x·U, v = x·V).</summary>
    public double U0 { get; private set; }

    /// <inheritdoc cref="U0"/>
    public double U1 { get; private set; }

    /// <inheritdoc cref="U0"/>
    public double V0 { get; private set; }

    /// <inheritdoc cref="U0"/>
    public double V1 { get; private set; }

    /// <summary>The shape of a brush in world space, or null when it has no closed faces.</summary>
    public static PieceShape? Of(Brush b)
    {
        Geometry g = b.Geometry;
        if (g.Vertices.Count < 4)
        {
            return null;
        }

        Mat3 r = b.Rotation;
        Vec3d pos = new(b.Position.X, b.Position.Y, b.Position.Z), right = new(r.Right.X, r.Right.Y, r.Right.Z), up = new(r.Up.X, r.Up.Y, r.Up.Z), fwd = new(r.Forward.X, r.Forward.Y, r.Forward.Z);
        var w = new Vec3d[g.Vertices.Count];
        Vec3d mid = new(0, 0, 0);
        for (int i = 0; i < w.Length; i++)
        {
            Vec3 v = g.Vertices[i];
            w[i] = pos.Add(right.Scale(v.X)).Add(up.Scale(v.Y)).Add(fwd.Scale(v.Z));
            mid = mid.Add(w[i]);
        }

        mid = mid.Scale(1.0 / w.Length);
        var faces = new List<FacePlane>();
        foreach (Face f in g.Faces)
        {
            if (f.Vertices.Count < 3 || f.Vertices.Any(fv => fv.Index < 0 || fv.Index >= w.Length))
            {
                continue;
            }

            Vec3d n = new(0, 0, 0), c = new(0, 0, 0);
            var corners = new Vec3d[f.Vertices.Count];
            for (int k = 0; k < f.Vertices.Count; k++)
            {
                Vec3d a = w[f.Vertices[k].Index], bb = w[f.Vertices[(k + 1) % f.Vertices.Count].Index];
                n = n.Add(new Vec3d((a.Y - bb.Y) * (a.Z + bb.Z), (a.Z - bb.Z) * (a.X + bb.X), (a.X - bb.X) * (a.Y + bb.Y)));
                c = c.Add(a);
                corners[k] = a;
            }

            double len = n.Length;
            if (len / 2 < 0.0005)
            {
                continue;
            }

            n = n.Scale(1 / len);
            c = c.Scale(1.0 / f.Vertices.Count);
            if (n.Dot(c.Sub(mid)) < 0)
            {
                n = n.Scale(-1); // outward, whichever way the brush is wound
            }

            faces.Add(new FacePlane(n, n.Dot(c), c, corners));
        }

        if (faces.Count < 4)
        {
            return null;
        }

        var shape = new PieceShape(w, faces, mid, PrincipalAxes(w, mid));
        shape.FitFootprint();
        return shape;
    }

    /// <summary>The extent of the vertices along unit axis <paramref name="a"/>.</summary>
    public (double Lo, double Hi) Extent(Vec3d a)
    {
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (Vec3d p in Vertices)
        {
            double d = p.Dot(a);
            lo = Math.Min(lo, d);
            hi = Math.Max(hi, d);
        }

        return (lo, hi);
    }

    /// <summary>World (x, z) of plan coordinates (u, v).</summary>
    public (double X, double Z) Plan(double u, double v) => ((U.X * u) + (V.X * v), (U.Z * u) + (V.Z * v));

    /// <summary>
    /// The piece's bottom and top on the vertical line through plan point (u, v), or null when the line misses it. The
    /// brush is convex: the line enters through the highest down-facing plane and leaves through the lowest up-facing one.
    /// </summary>
    public (double Bottom, double Top)? Span(double u, double v)
    {
        (double x, double z) = Plan(u, v);
        double lo = double.NegativeInfinity, hi = double.PositiveInfinity;
        foreach (FacePlane f in Faces)
        {
            double rest = f.D - (f.N.X * x) - (f.N.Z * z);
            if (f.N.Y > 1e-6)
            {
                hi = Math.Min(hi, rest / f.N.Y);
            }
            else if (f.N.Y < -1e-6)
            {
                lo = Math.Max(lo, rest / f.N.Y);
            }
            else if (rest < -1e-4)
            {
                return null; // outside a vertical side
            }
        }

        return double.IsFinite(lo) && double.IsFinite(hi) && hi > lo + 1e-4 ? (lo, hi) : null;
    }

    /// <summary>True when the bottom's height changes by more than <paramref name="by"/> m along the footprint's length.</summary>
    public bool BottomVaries(double by)
    {
        double vc = (V0 + V1) / 2, inset = Math.Min(0.1, (U1 - U0) / 4);
        return Span(U0 + inset, vc) is (double a, _) && Span(U1 - inset, vc) is (double b, _) && Math.Abs(a - b) > by;
    }

    /// <summary>The minimum-area rectangle of the plan footprint (the convex hull of the vertices' x, z), long side along U.</summary>
    private void FitFootprint()
    {
        List<(double X, double Z)> hull = Hull(Vertices.Select(p => (p.X, p.Z)).ToList());
        double best = double.MaxValue;
        (double ux, double uz) = (1, 0);
        for (int i = 0; i < hull.Count; i++)
        {
            (double ax, double az) = hull[i];
            (double bx, double bz) = hull[(i + 1) % hull.Count];
            double ex = bx - ax, ez = bz - az, el = Math.Sqrt((ex * ex) + (ez * ez));
            if (el < 1e-6)
            {
                continue;
            }

            (ex, ez) = (ex / el, ez / el);
            (double lo, double hi, double lo2, double hi2) = Spread(hull, ex, ez);
            double area = (hi - lo) * (hi2 - lo2);
            if (area < best - 1e-9)
            {
                best = area;
                (ux, uz) = hi - lo >= hi2 - lo2 ? (ex, ez) : (-ez, ex);
            }
        }

        U = new Vec3d(ux, 0, uz);
        V = new Vec3d(-uz, 0, ux);
        (U0, U1, V0, V1) = Spread(hull, ux, uz);
    }

    private static (double Lo, double Hi, double Lo2, double Hi2) Spread(List<(double X, double Z)> pts, double ux, double uz)
    {
        double lo = double.MaxValue, hi = double.MinValue, lo2 = double.MaxValue, hi2 = double.MinValue;
        foreach ((double x, double z) in pts)
        {
            double u = (x * ux) + (z * uz), v = (-x * uz) + (z * ux);
            lo = Math.Min(lo, u);
            hi = Math.Max(hi, u);
            lo2 = Math.Min(lo2, v);
            hi2 = Math.Max(hi2, v);
        }

        return (lo, hi, lo2, hi2);
    }

    /// <summary>The convex hull (monotone chain, counter-clockwise, no collinear points).</summary>
    private static List<(double X, double Z)> Hull(List<(double X, double Z)> pts)
    {
        var p = pts.Distinct().OrderBy(q => q.X).ThenBy(q => q.Z).ToList();
        if (p.Count < 3)
        {
            return p;
        }

        static double Cross((double X, double Z) o, (double X, double Z) a, (double X, double Z) b) => ((a.X - o.X) * (b.Z - o.Z)) - ((a.Z - o.Z) * (b.X - o.X));
        var h = new List<(double X, double Z)>();
        foreach (var q in p)
        {
            while (h.Count >= 2 && Cross(h[^2], h[^1], q) <= 1e-12)
            {
                h.RemoveAt(h.Count - 1);
            }

            h.Add(q);
        }

        int lower = h.Count + 1;
        for (int i = p.Count - 2; i >= 0; i--)
        {
            while (h.Count >= lower && Cross(h[^2], h[^1], p[i]) <= 1e-12)
            {
                h.RemoveAt(h.Count - 1);
            }

            h.Add(p[i]);
        }

        h.RemoveAt(h.Count - 1);
        return h;
    }

    /// <summary>The eigenvectors of the vertices' covariance (Jacobi rotations), largest spread first.</summary>
    private static Vec3d[] PrincipalAxes(Vec3d[] pts, Vec3d mid)
    {
        var m = new double[3, 3];
        foreach (Vec3d p in pts)
        {
            double[] d = { p.X - mid.X, p.Y - mid.Y, p.Z - mid.Z };
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    m[i, j] += d[i] * d[j];
                }
            }
        }

        var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (int sweep = 0; sweep < 50; sweep++)
        {
            int p = 0, q = 1;
            double big = Math.Abs(m[0, 1]);
            if (Math.Abs(m[0, 2]) > big)
            {
                (p, q, big) = (0, 2, Math.Abs(m[0, 2]));
            }

            if (Math.Abs(m[1, 2]) > big)
            {
                (p, q, big) = (1, 2, Math.Abs(m[1, 2]));
            }

            if (big < 1e-12)
            {
                break;
            }

            double theta = (m[q, q] - m[p, p]) / (2 * m[p, q]);
            double t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt((theta * theta) + 1));
            double c = 1 / Math.Sqrt((t * t) + 1), s = t * c;
            var j = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            j[p, p] = c;
            j[q, q] = c;
            j[p, q] = s;
            j[q, p] = -s;
            m = Mul(Mul(Transpose(j), m), j);
            v = Mul(v, j);
        }

        return Enumerable.Range(0, 3).OrderByDescending(i => m[i, i]).Select(i => new Vec3d(v[0, i], v[1, i], v[2, i]).Normalized()).ToArray();
    }

    private static double[,] Mul(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                r[i, j] = (a[i, 0] * b[0, j]) + (a[i, 1] * b[1, j]) + (a[i, 2] * b[2, j]);
            }
        }

        return r;
    }

    private static double[,] Transpose(double[,] a)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                r[i, j] = a[j, i];
            }
        }

        return r;
    }
}
