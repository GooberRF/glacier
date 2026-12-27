using System;
using System.Globalization;
using System.Text;
using Ged.Core.Model;

namespace Ged.Core.Linting;

/// <summary>
/// The stable keys of lint findings, for tools that match findings by key instead of by message text. A code is
/// <c>level.</c> plus the <see cref="LintCategory"/> name in snake case, so renaming a category breaks every reader of
/// its code (a test pins the full list).
/// </summary>
public static class LintKeys
{
    /// <summary>The code of findings a script contributes with <c>lint.add</c>.</summary>
    public const string ScriptCode = "level.script";

    /// <summary>The code of <paramref name="category"/>, e.g. <c>level.broken_link</c>.</summary>
    public static string Code(LintCategory category)
    {
        var sb = new StringBuilder("level.");
        string name = category.ToString();
        for (int i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
            {
                sb.Append('_');
            }

            sb.Append(char.ToLowerInvariant(name[i]));
        }

        return sb.ToString();
    }

    /// <summary>
    /// The id of one finding: <paramref name="code"/> with <c>:&lt;uid&gt;</c>, else <c>@&lt;x&gt;,&lt;y&gt;,&lt;z&gt;</c>
    /// (metres, at most 3 decimals), else the code alone for a level-wide finding.
    /// </summary>
    public static string Id(string code, int? uid, Vec3? location) =>
        uid is int u ? code + ":" + u.ToString(CultureInfo.InvariantCulture)
        : location is Vec3 p ? $"{code}@{Number(p.X)},{Number(p.Y)},{Number(p.Z)}"
        : code;

    private static string Number(float v)
    {
        double r = Math.Round(v, 3, MidpointRounding.AwayFromZero);
        return (r == 0 ? 0 : r).ToString("0.###", CultureInfo.InvariantCulture);
    }
}
