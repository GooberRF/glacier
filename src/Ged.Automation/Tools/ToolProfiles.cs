using System;
using System.Collections.Generic;

namespace Ged.Automation.Tools;

/// <summary>
/// The named tool sets a server can be started with, so a client that needs less carries a shorter tool list. Each is a
/// rule over the catalog's own tags (<see cref="ToolSpec.Group"/>, <see cref="ToolSpec.Safety"/>), never a list of names.
/// </summary>
public static class ToolProfiles
{
    /// <summary>Every tool (the default).</summary>
    public const string Full = "full";

    /// <summary>The tools that build, check and hand back a level: no reference matching, norms or module library.</summary>
    public const string Build = "build";

    /// <summary>The tools that never change the level or write files.</summary>
    public const string Inspect = "inspect";

    /// <summary>The profile names.</summary>
    public static readonly IReadOnlyList<string> Names = new[] { Full, Build, Inspect };

    /// <summary>True when <paramref name="profile"/> offers <paramref name="tool"/>.</summary>
    public static bool Includes(string profile, ToolSpec tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return profile switch
        {
            Full => true,
            Build => tool.Group == ToolGroup.Core,
            Inspect => tool.Safety == ToolSafety.Read,
            _ => throw new ArgumentException($"Unknown tool profile '{profile}'.", nameof(profile)),
        };
    }
}
