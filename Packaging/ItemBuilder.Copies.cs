using GBX.NET;
using GBX.NET.Engines.GameData;

namespace TmSurfaceEditor;

// themed copies of placed items that drive on a replaced surface (mats, tubes, ramps)
public sealed partial class ItemBuilder
{
    private readonly Dictionary<string, BuiltItem?> itemCopies = [];
    private readonly Dictionary<string, (string ItemId, string? Environment, string? Theme, string? Sides)> plannedCopies = [];

    // theme, sides: the pick's ("snow/snowgrass:copy"); null: the default theme, its own sides
    public BuiltItem? ForItem(string? environment, string itemId, string? theme = null, string? sides = null)
    {
        var key = CopyKey(environment, itemId, theme, sides);
        lock (NameLock("copy:" + key))
        {
            lock (itemCopies) if (itemCopies.TryGetValue(key, out var known)) return known;
            var copy = BuildItemCopy(itemId, environment, theme, sides, Log, Planning);
            bool planning;
            lock (plannedCopies) planning = plannedCopies.ContainsKey(key);
            if (!planning) lock (itemCopies) itemCopies[key] = copy;
            return copy;
        }
    }

    private static string CopyKey(string? environment, string itemId, string? theme, string? sides) => $"{environment}:{itemId}:{theme}/{sides}";

    private List<Action<TextWriter>> TakeCopies()
    {
        List<(string ItemId, string? Environment, string? Theme, string? Sides)> copies;
        lock (plannedCopies)
        {
            copies = [.. plannedCopies.Values];
            plannedCopies.Clear();
        }
        return [.. copies.Select(c => (Action<TextWriter>)(log =>
        {
            BuiltItem? copy;
            try { copy = BuildItemCopy(c.ItemId, c.Environment, c.Theme, c.Sides, log, plan: false); }
            finally { if (new BlockCatalog(Paths.ExtractedStadium) { Environment = c.Environment }.ItemFile(c.ItemId) is { } file) Built(ItemPath(CopyName(c.ItemId, file, ThemeNamed(c.Theme), c.Sides))); }
            lock (itemCopies) itemCopies[CopyKey(c.Environment, c.ItemId, c.Theme, c.Sides)] = copy;
        }))];
    }

    private BuiltItem? BuildItemCopy(string itemId, string? environment, string? themeName, string? sides, TextWriter log, bool plan)
    {
        var look = new BlockCatalog(Paths.ExtractedStadium) { Environment = environment };
        if (look.ItemFile(itemId) is not { } file) return null;
        var theme = ThemeNamed(themeName);
        try
        {
            var materialMap = theme.Map("item:");
            // "native": kept under its own name, linked to the game's after import
            var native = materialMap.Where(kv => kv.Value == "native").Select(kv => kv.Key).ToHashSet();
            foreach (var key in native) materialMap[key] = key;
            if (!DrivesOnReplaced(theme, look, file, materialMap)) return null;
            var name = CopyName(itemId, file, theme, sides);
            var path = ItemPath(name);
            var ident = ItemIdent(name);
            if (!stamps.IsCurrent(name, path, out var builtFrom))
            {
                if (plan)
                {
                    lock (unbuilt) unbuilt.Add(path);
                    lock (plannedCopies) plannedCopies.TryAdd(CopyKey(environment, itemId, themeName, sides), (itemId, environment, themeName, sides));
                    return new BuiltItem(ident, path, (1, 1));
                }
                var catalog = new BlockCatalog(Paths.ExtractedStadium) { Environment = environment };
                var pieces = (new MeshExporter(catalog.Files, materialMap).ExportItem(file, out var reason) ?? throw new InvalidDataException(reason))
                    .Select(p => native.Contains(p.Material) ? p with { Material = MaterialLib.NativePrefix + p.Material } : p).ToList();
                lock (Missing) Missing.UnionWith(catalog.Missing);
                if (Finish(theme, new HashSet<string>(), name, pieces, null, catalog, builtFrom, log) is { } error) throw new InvalidDataException(error);
            }
            if (SnowLink(theme, sides) is { } link) ItemPatches.LinkSnow(path, theme, link);
            var header = Gbx.ParseHeaderNode<CGameItemModel>(path).Ident;
            return new BuiltItem(ident with { Collection = header.Collection, Author = header.Author }, path, (1, 1));
        }
        catch (Exception e)
        {
            lock (failures) failures[itemId] = Reason(e);
            log.WriteLine($"  no {theme.Tag.ToLowerInvariant()} copy of item {itemId}: {Reason(e)}");
            return null;
        }
    }

    // false also when the item can't be read (InvalidCast) or has no mesh
    private bool DrivesOnReplaced(Theme theme, BlockCatalog look, string file, Dictionary<string, string> materialMap)
    {
        List<MeshPiece>? plain;
        try { plain = look.Plain.ExportItem(file, out _); }
        catch (InvalidCastException) { return false; }
        lock (Missing) Missing.UnionWith(look.Missing);
        bool Converts(string m) => materialMap.ContainsKey(m)
            ? theme.SwappedIn(materialMap, m)
            : MaterialLib.Surface(m) is { } own && theme.Replaces.Contains(own);
        return plain is not null && plain.Any(p => Converts(p.Material));
    }

    // sides with a link (snow with grass): the copy's snow is that game material
    private static string? SnowLink(Theme theme, string? sides) => sides is null ? null : theme.SidesOf(sides).Link;

    private static string CopyName(string itemId, string file, Theme theme, string? sides)
    {
        var env = Path.GetRelativePath(Path.GetDirectoryName(Paths.ExtractedStadium)!, file).Split('/')[0];
        return theme.ItemPrefix + itemId + theme.NameTag + (env == "Stadium" ? "" : "_" + env) + (SnowLink(theme, sides) is null ? "" : "_" + sides);
    }
}
