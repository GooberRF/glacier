using System;
using System.Collections.Generic;
using System.Threading;
using Ged.Core.Analysis;
using Ged.Core.Analysis.Recreation;

namespace Ged.Core.Spatial;

/// <summary>
/// The walkable floor players can reach: the one definition behind the heights reading (render --mode heights and the
/// heights overlay: which floor is drawn and labelled, the colour bar's range, the top view's floor under hanging detail)
/// and <c>ref.compare</c>'s footprint. It is the floor a breadth-first walk reaches from the multiplayer respawns and the
/// Player Start (<see cref="WalkGraph.PlayerReach"/>): steps up of at most 0.6 m (more only along a walkable slope), any
/// step or fall down, lifts, jump pads and teleports, never through walls, glass or other solid. Hanging and ceiling
/// detail, rock ledges and plinth or bracket tops out of reach and rooms sealed behind glass are not part of it. A level
/// without spawns keeps every standable floor piece of 16 m² or more.
/// </summary>
public static class PlayerFloor
{
    /// <summary>The measurement the reading runs: the whole level (no focus window), movement links, every floor piece a candidate.</summary>
    internal static SpatialOptions Options => new()
    {
        Focus = false,
        MovementLinks = true,
        PlayableAllFloor = true,
        MaxSamples = 1_500_000,
    };

    /// <summary>
    /// <paramref name="floor"/> (a footprint floor model of <paramref name="level"/>'s compiled geometry) cut to the floor
    /// players reach; null when the level has no spawn on floor or no floor to measure (the caller keeps every floor).
    /// </summary>
    internal static RecreationFloor? Footprint(SpatialLevel level, RecreationFloor floor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(floor);
        SpatialAnalysis a;
        try
        {
            a = SpatialAnalysis.Run(level, Options, ct);
        }
        catch (SpatialException)
        {
            return null;
        }

        if (a.ReachedFloor() is not bool[] reached)
        {
            return null;
        }

        // The reached samples by lattice cell; a footprint sample is kept when a reached sample stands in its column at
        // its height (the same sample when both lattices share the pitch).
        IReadOnlyList<SpaceSampler.Sample> s = a.Sampler.Samples;
        double g = a.Pitch;
        var cells = new Dictionary<(int, int), List<double>>();
        for (int i = 0; i < s.Count; i++)
        {
            if (reached[i] && a.Walk.Play[i])
            {
                (int, int) key = (s[i].I, s[i].K);
                if (!cells.TryGetValue(key, out List<double>? l))
                {
                    cells[key] = l = new List<double>();
                }

                l.Add(s[i].P.Y);
            }
        }

        double tol = Math.Abs(g - floor.Pitch) < 1e-9 ? 0.05 : 0.3 + g;
        return floor.Where((x, z, y) =>
        {
            if (!cells.TryGetValue(((int)Math.Floor(x / g), (int)Math.Floor(z / g)), out List<double>? ys))
            {
                return false;
            }

            foreach (double h in ys)
            {
                if (Math.Abs(h - y) <= tol)
                {
                    return true;
                }
            }

            return false;
        });
    }
}
