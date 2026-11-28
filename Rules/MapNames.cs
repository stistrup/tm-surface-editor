using System.Text.RegularExpressions;

namespace TmSurfaceEditor;

public static partial class MapNames
{
    // without the game's $ codes (colours, styles, links)
    public static string Plain(string name) => FormatCodes().Replace(name, "");

    // the converter's default: the name the map's settings give it, else its own with an earlier suffix dropped, then the suffix
    public static string DefaultOutput(string mapName, string? own = null, string suffix = DefaultSuffix)
        => (own ?? EarlierSuffix().Replace(mapName, "")) + (suffix.Trim() is { Length: > 0 } s ? " " + s : "");

    public const string DefaultSuffix = "(converted)";

    // "<name> v<n>" with the first n from 2 (or after the name's own v<n>) that isn't taken
    public static string NextVersion(string name, Func<string, bool> taken)
    {
        var match = VersionEnd().Match(name);
        var (stem, n) = match.Success ? (name[..match.Index], int.Parse(match.Groups[1].Value)) : (name, 1);
        string next;
        do next = $"{stem} v{++n}"; while (taken(next));
        return next;
    }

    // a file name for a map name; null when Windows wouldn't take it (the game runs there or under Wine)
    public static string? FileName(string mapName)
    {
        var plain = Plain(mapName).Trim();
        return plain.Length == 0 || plain.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0 || plain.Any(char.IsControl) || plain.EndsWith('.')
            ? null : plain + ".Map.Gbx";
    }

    [GeneratedRegex(@"\$([0-9a-fA-F]{3}|[lLhHpP](\[[^\]]*\])?|.)")]
    private static partial Regex FormatCodes();

    [GeneratedRegex(@" v(\d+)$")]
    private static partial Regex VersionEnd();

    [GeneratedRegex(@"\s*\((ice[^)]*|converted)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex EarlierSuffix();
}
