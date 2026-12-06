using System.Collections.Generic;

namespace Ged.Automation.Rendering;

// The JSON schema of the render command's result (camelCase, nulls omitted — AutomationJson). Positions
// are world metres [x, y, z] (left-handed: +X right, +Y up, +Z forward). Pixel coordinates are image
// pixels with (0, 0) at the TOP-LEFT corner of the image; a pixel's centre is at (+0.5, +0.5).

/// <summary><c>render</c>: the written image and everything needed to map its pixels to world coordinates.</summary>
public sealed class RenderResult
{
    /// <summary>The written PNG.</summary>
    public string Path { get; init; } = string.Empty;

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>plan | top | bottom | front | back | left | right | iso | camera.</summary>
    public string View { get; init; } = string.Empty;

    /// <summary>orthographic | perspective.</summary>
    public string Projection { get; init; } = string.Empty;

    /// <summary>The requested mode (lit, textured, lightmaps, rooms, wireframe, seethrough).</summary>
    public string Mode { get; init; } = string.Empty;

    /// <summary>The mode actually drawn (differs from <see cref="Mode"/> when lit falls back).</summary>
    public string ModeUsed { get; init; } = string.Empty;

    /// <summary>Why the drawn mode differs from the requested one, or a texture caveat.</summary>
    public string? ModeNote { get; init; }

    /// <summary>True when game textures were mounted (otherwise surfaces are untextured).</summary>
    public bool Textures { get; init; }

    public RenderCameraDto Camera { get; init; } = new();

    /// <summary>
    /// World metres per pixel: exact everywhere in an orthographic view; at the look-at point in a
    /// perspective view.
    /// </summary>
    public double WorldPerPixel { get; init; }

    /// <summary>Orthographic only: the world point at the image's top-left corner (pixel edge, not centre).</summary>
    public double[]? Origin { get; init; }

    /// <summary>
    /// Orthographic only: the world offset of one pixel step right (<c>x</c>) and one step down (<c>y</c>).
    /// <c>world = origin + px * pixelAxes.x + py * pixelAxes.y</c>, with pixel centres at px + 0.5, py + 0.5.
    /// </summary>
    public RenderPixelAxesDto? PixelAxes { get; init; }

    /// <summary>A one-line statement of the pixel ↔ world mapping for this image.</summary>
    public string Mapping { get; init; } = string.Empty;

    /// <summary>
    /// The world-to-clip matrix, 16 numbers row-major (row-vector convention): <c>[cx, cy, cz, cw] =
    /// [x, y, z, 1] · M</c>; then <c>px = (cx/cw · 0.5 + 0.5) · width</c>, <c>py = (0.5 − cy/cw · 0.5) · height</c>.
    /// Works for every view (the general projection, needed for perspective).
    /// </summary>
    public double[] ViewProjection { get; init; } = System.Array.Empty<double>();

    /// <summary>Plan only: the slice.</summary>
    public RenderPlanDto? Plan { get; init; }

    /// <summary>The world box the view was framed on.</summary>
    public RenderBoxDto Framing { get; init; } = new();

    /// <summary>What was framed: "level", "region", "room N", "uid N", or "camera".</summary>
    public string FramedOn { get; init; } = string.Empty;

    /// <summary>Orthographic only: the margin added round <see cref="Framing"/> on each side, as a fraction of its size (0 for a region unless asked).</summary>
    public double? Margin { get; init; }

    /// <summary>
    /// Orthographic only: the world box the whole image covers (edge to edge; the view axis holds the camera's or the
    /// plan's height). It contains <see cref="Framing"/> plus the margin; an image whose proportions differ from the
    /// framing's shows more along one axis.
    /// </summary>
    public RenderBoxDto? ImageWorld { get; init; }

    /// <summary>The overlay layers drawn.</summary>
    public List<string> Overlays { get; init; } = new();

    /// <summary>
    /// True when the editor's 3-D object icons (lights, spawns, events, triggers, keyframes, facing arrows) were drawn into
    /// a non-plan view; false for a clean view (objects with a game mesh still show as their mesh). Null on a plan.
    /// </summary>
    public bool? Icons { get; init; }

    /// <summary>
    /// What show-sky faces show in a camera view: "sky room N" (the level's sky room drawn from its centre, as the game
    /// draws it), "fill" (no sky room: a flat sky colour), or null (no show-sky face in view, or not a camera view).
    /// </summary>
    public string? Sky { get; init; }

    /// <summary>The legend: what each glyph / colour in the image means.</summary>
    public List<RenderLegendDto> Legend { get; init; } = new();

    /// <summary>Overlay layout diagnostics for tests (not serialized): the legend panel and every grid label.</summary>
    internal ((int X, int Y, int W, int H)? Legend, List<(string Text, (int X, int Y, int W, int H) Rect, bool Drawn)> GridLabels)? Layout { get; init; }

    /// <summary>Every object glyph drawn, with its pixel position (capped; see <see cref="ObjectsTruncated"/>).</summary>
    public List<RenderObjectDto>? Objects { get; init; }

    /// <summary>True when more glyphs were drawn than <see cref="Objects"/> lists.</summary>
    public bool? ObjectsTruncated { get; init; }

    /// <summary>The hole overlay: count of leak markers found by the sealed check (null when not requested).</summary>
    public int? Holes { get; init; }

    /// <summary>The floor-heights layer (heights overlay or mode): its colour range and what it marked (null when not drawn).</summary>
    public RenderHeightsDto? Heights { get; init; }

    public RenderGeometryDto Geometry { get; init; } = new();

    /// <summary>The GPU device that drew the image (e.g. "Direct3D11 (hardware)").</summary>
    public string Device { get; init; } = string.Empty;

    /// <summary>Notes worth telling the user (e.g. that the geometry was rebuilt for this render).</summary>
    public List<string>? Notes { get; set; }

    /// <summary>The objects-listed cap.</summary>
    public const int ObjectsLimit = 1000;
}

/// <summary>The camera of a render.</summary>
public sealed class RenderCameraDto
{
    /// <summary>Perspective: the eye. Orthographic: the view centre.</summary>
    public double[] Position { get; init; } = System.Array.Empty<double>();

    /// <summary>The view direction (unit).</summary>
    public double[] Forward { get; init; } = System.Array.Empty<double>();

    /// <summary>The world direction of image-right (unit).</summary>
    public double[] Right { get; init; } = System.Array.Empty<double>();

    /// <summary>The world direction of image-up (unit).</summary>
    public double[] Up { get; init; } = System.Array.Empty<double>();

    /// <summary>Perspective: the look-at point.</summary>
    public double[]? Look { get; init; }

    /// <summary>Perspective: vertical field of view, degrees.</summary>
    public double? FovDegrees { get; init; }

    /// <summary>Perspective: horizontal field of view, degrees (from the vertical one and the image's aspect).</summary>
    public double? HFovDegrees { get; init; }

    /// <summary>Camera view with eyeHeight: the floor height the camera was placed above.</summary>
    public double? Floor { get; init; }

    /// <summary>Orthographic: half the visible world height, metres.</summary>
    public double? OrthoHalfHeight { get; init; }
}

/// <summary>Orthographic pixel step vectors.</summary>
public sealed class RenderPixelAxesDto
{
    /// <summary>World offset of one pixel to the right.</summary>
    public double[] X { get; init; } = System.Array.Empty<double>();

    /// <summary>World offset of one pixel down.</summary>
    public double[] Y { get; init; } = System.Array.Empty<double>();
}

/// <summary>A plan slice.</summary>
public sealed class RenderPlanDto
{
    /// <summary>The storey's floor height.</summary>
    public double Y { get; init; }

    /// <summary>Where <see cref="Y"/> came from ("--y", "floor under the player start", …).</summary>
    public string YSource { get; init; } = string.Empty;

    /// <summary>The cut plane: geometry above it is removed (y + thickness).</summary>
    public double Cut { get; init; }

    /// <summary>The lowest height drawn (y − below).</summary>
    public double Bottom { get; init; }

    /// <summary>Wall cut segments drawn (static geometry crossing the cut plane).</summary>
    public int WallSegments { get; init; }
}

/// <summary>An axis-aligned world box.</summary>
public sealed class RenderBoxDto
{
    public double[] Min { get; init; } = System.Array.Empty<double>();

    public double[] Max { get; init; } = System.Array.Empty<double>();
}

/// <summary>One legend entry.</summary>
public sealed class RenderLegendDto
{
    /// <summary>The glyph shape (disc, diamond, square, triangle, star, cross, ring, dot, line, hatch, arrow).</summary>
    public string Glyph { get; init; } = string.Empty;

    /// <summary>The colour, #RRGGBB.</summary>
    public string Color { get; init; } = string.Empty;

    /// <summary>What it marks.</summary>
    public string Meaning { get; init; } = string.Empty;

    /// <summary>How many were drawn (object kinds only).</summary>
    public int? Count { get; init; }
}

/// <summary>One drawn object glyph.</summary>
public sealed class RenderObjectDto
{
    public int Uid { get; init; }

    public string Kind { get; init; } = string.Empty;

    /// <summary>The glyph centre, image pixels (top-left origin).</summary>
    public double[] Pixel { get; init; } = System.Array.Empty<double>();

    /// <summary>The object's world position.</summary>
    public double[] Pos { get; init; } = System.Array.Empty<double>();

    /// <summary>The label drawn next to it (null when it did not fit or labels are off).</summary>
    public string? Label { get; init; }
}

/// <summary>
/// The floor-heights layer of a plan or top render: the colour map's range (a height y is t = (y − min) / (max − min),
/// drawn at hue 240 · (1 − t)), the contour interval and the features the image marks — ramps and slopes, stairs, drop
/// edges and flat floors (each listed only when the image shows it). Heights are world metres.
/// </summary>
public sealed class RenderHeightsDto
{
    /// <summary>The longest list kept per kind.</summary>
    public const int ListLimit = 200;

    /// <summary>[min, max] of the colour map (m).</summary>
    public double[] Range { get; init; } = System.Array.Empty<double>();

    /// <summary>Where <see cref="Range"/> came from: "range" (fixed by the request) or "floor" (the reachable floor near the stand points).</summary>
    public string RangeSource { get; init; } = "floor";

    /// <summary>The floor read: "reachable" (the walkable floor players reach from the spawns) or "all" (a level without spawns).</summary>
    public string Floor { get; init; } = "reachable";

    /// <summary>How heights map to colours.</summary>
    public string Colormap { get; init; } = string.Empty;

    /// <summary>The contour interval on sloped floor (m).</summary>
    public double ContourStep { get; init; }

    /// <summary>World [x, y, z] of the level's lowest and highest walkable floor (the colour range rounds them out to half metres).</summary>
    public double[] Lowest { get; init; } = System.Array.Empty<double>();

    public double[] Highest { get; init; } = System.Array.Empty<double>();

    /// <summary>Ramps and slopes (chevrons point uphill).</summary>
    public List<RenderHeightsFlightDto> Ramps { get; init; } = new();

    /// <summary>Flights of stairs (an arrow points uphill).</summary>
    public List<RenderHeightsFlightDto> Stairs { get; init; } = new();

    /// <summary>Drop edges (ticks on the low side).</summary>
    public List<RenderHeightsDropDto> Drops { get; init; } = new();

    /// <summary>Flat floor regions (largest first) with their spot height label when one was drawn.</summary>
    public List<RenderHeightsFlatDto> Flats { get; init; } = new();

    /// <summary>How many of each were drawn.</summary>
    public RenderHeightsCountsDto Drawn { get; set; } = new();
}

/// <summary>A ramp, slope or flight of stairs.</summary>
public sealed class RenderHeightsFlightDto
{
    /// <summary>Its low and high floor (m).</summary>
    public double Low { get; init; }

    public double High { get; init; }

    public double Rise { get; init; }

    /// <summary>World [x, y, z] of its foot and top.</summary>
    public double[] Foot { get; init; } = System.Array.Empty<double>();

    public double[] Top { get; init; } = System.Array.Empty<double>();

    /// <summary>The uphill direction [dx, dz] (unit).</summary>
    public double[] Climb { get; init; } = System.Array.Empty<double>();

    /// <summary>Its length along the climb and width across it (m).</summary>
    public double Run { get; init; }

    public double Width { get; init; }

    /// <summary>Plan area (m²).</summary>
    public double Area { get; init; }

    /// <summary>World [x, z] of its label point.</summary>
    public double[] At { get; init; } = System.Array.Empty<double>();

    /// <summary>The label drawn ("y0 → y1 m"), or null when it did not fit.</summary>
    public string? Label { get; init; }
}

/// <summary>A drop edge.</summary>
public sealed class RenderHeightsDropDto
{
    /// <summary>The edge as world [x, z] points.</summary>
    public List<double[]> Points { get; init; } = new();

    /// <summary>The floor above the edge (m).</summary>
    public double High { get; init; }

    /// <summary>The floor below it (m; null when there is none within 60 m).</summary>
    public double? Low { get; init; }

    /// <summary>High − low (m).</summary>
    public double? Drop { get; init; }

    /// <summary>The edge's length (m).</summary>
    public double Length { get; init; }

    /// <summary>The label drawn ("↓ 3.5 m"), or null.</summary>
    public string? Label { get; init; }
}

/// <summary>A flat floor region.</summary>
public sealed class RenderHeightsFlatDto
{
    public double Y { get; init; }

    /// <summary>Area (m²).</summary>
    public double Area { get; init; }

    /// <summary>World [x, z] of its label point.</summary>
    public double[] At { get; init; } = System.Array.Empty<double>();

    /// <summary>The spot height drawn ("+2.5"), or null.</summary>
    public string? Label { get; init; }
}

/// <summary>Counts of the heights symbols drawn.</summary>
public sealed class RenderHeightsCountsDto
{
    public int Ramps { get; init; }

    public int Stairs { get; init; }

    public int Drops { get; init; }

    public int Spots { get; init; }
}

/// <summary>The compiled geometry the image shows.</summary>
public sealed class RenderGeometryDto
{
    /// <summary>The level's compiled-geometry state before the render: none | preview | stale | built.</summary>
    public string Before { get; init; } = string.Empty;

    /// <summary>The build the render ran on its private copy: none | preview | sealed.</summary>
    public string BuiltForRender { get; init; } = "none";

    /// <summary>What the image shows: none | preview | stale | built | sealed.</summary>
    public string Rendered { get; init; } = string.Empty;
}
