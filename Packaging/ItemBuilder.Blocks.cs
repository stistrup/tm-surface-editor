using System.Numerics;
using System.Text;
using GBX.NET;
using GBX.NET.Engines.GameData;

namespace TmSurfaceEditor;

// custom blocks around built items
public sealed partial class ItemBuilder
{
    private readonly HashSet<string> rewritten = [];
    // whether a planned item has the theme's surface on it, known from its mesh before it's built
    private readonly Dictionary<string, bool> themeSurfaces = [];

    // the item's main body plus the baked clips in a custom block of the archetype; the game adds the other clips
    // ramp: local footprint sides (bits -X, +X, -Z, +Z) whose surface rises by the skin lift to meet a skinned neighbour
    public BuiltBlock? BlockFor(ItemLook look, string block, string archetype, bool ground, int variant, int mobil, Id collection, IReadOnlySet<int> baked, ItemKind? kind = null, Vector2 tilt = default, bool lift = false, int ramp = 0)
    {
        var shapes = look.Shapes;
        if (CustomBlockWriter.VariantId(ground, archetype == block ? variant : shapes.VariantOn(archetype, ground, variant), mobil) is not { } variantId) return null;
        var itemKind = kind ?? (!ground ? ItemKind.None : lift ? ItemKind.StackedBody : ItemKind.GroundBody);
        if (For(look, block, ground, variant, mobil, baked, itemKind, tilt) is not { } item || item == BuiltItem.Nothing) return null;
        // none of the theme in it: clips draw the surface (penalty slopes), the game would keep them native
        if (!ThemeSurface(look.Theme, item.FilePath)) return null;
        var name = BlockName(item, (archetype == block ? "" : "_on_" + archetype) + (lift ? "_lift1" : "") + RampKey(ramp, look.Style));
        var ident = new Ident($"{Paths.ItemFolder}\\{name}.Block.Gbx", collection, item.Ident.Author);
        var path = Path.Combine(Paths.Blocks, name + ".Block.Gbx");
        WriteBlock(path, item.FilePath, to =>
        {
            var size = shapes.BlockSize(block, ground, variant);
            (Vector3 At, float Pitch, float Roll)? spawn = shapes.Waypoint(block) is not null ? shapes.Spawn(block, ground, variant, mobil) : null;
            CustomBlockWriter.Write(item.FilePath, to, ident, block, archetype, variantId, spawn, lift ? size : null,
                snowAs: look.Theme.SidesOf(look.Sides).Link, ramp: ramp == 0 ? null : (ramp, look.Style.SkinLift, size));
        });
        return new BuiltBlock(ident, path, item.FilePath);
    }

    internal void WriteBlock(string path, string itemPath, Action<string> write)
    {
        if (Planning) return;
        lock (NameLock(path))
        {
            bool first;
            lock (rewritten) first = rewritten.Add(path);
            if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) < File.GetLastWriteTimeUtc(itemPath)) write(path);
            else if (RewriteBlocks && first) RewriteIfChanged(path, write);
        }
    }

    // an unchanged block keeps its date: the map's embedded zip stores it
    private static void RewriteIfChanged(string path, Action<string> write)
    {
        var fresh = path + ".new";
        write(fresh);
        if (File.ReadAllBytes(fresh).SequenceEqual(File.ReadAllBytes(path))) File.Delete(fresh);
        else File.Move(fresh, path, true);
    }

    private static string RampKey(int ramp, ItemStyle style)
    {
        if (ramp == 0) return "";
        return $"_r{ramp}" + (style.SkinLift != ItemStyle.DefaultSkinLift ? $"l{MathF.Round(style.SkinLift * 1000)}" : "");
    }

    private static string ItemName(BuiltItem item) => Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(item.FilePath));

    // the game keeps a custom block by name for its whole session: what the block is made from goes into the name ("_k" + hash)
    internal string BlockName(BuiltItem item, string suffix) => ItemName(item) + suffix + ContentTag(item.FilePath);

    private readonly Dictionary<(string Path, DateTime Written), string> contentTags = [];

    // the item's bytes and our code; nothing while the item isn't built yet (the preview)
    private string ContentTag(string itemPath)
    {
        if (!File.Exists(itemPath)) return "";
        var key = (itemPath, File.GetLastWriteTimeUtc(itemPath));
        lock (contentTags)
            if (contentTags.TryGetValue(key, out var known)) return known;
        var made = Encoding.UTF8.GetBytes(stamps.Code + Environment.GetEnvironmentVariable("SURFACE_EDITOR_PROBE")).Concat(File.ReadAllBytes(itemPath)).ToArray();
        var tag = "_k" + ItemStamps.Hash(made)[..8];
        lock (contentTags) contentTags[key] = tag;
        return tag;
    }

    private bool ThemeSurface(Theme theme, string itemPath)
    {
        lock (themeSurfaces)
            if (themeSurfaces.TryGetValue(Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(itemPath)), out var known)) return known;
        return !File.Exists(itemPath) || HasThemeSurface(theme, itemPath);
    }

    private static bool HasThemeSurface(Theme theme, string itemPath)
        => (Gbx.ParseNode<CGameItemModel>(itemPath).EntityModel as CGameCommonItemEntityModel)?.StaticObject?.Mesh?.CustomMaterials is { } materials
            && materials.Any(m => m.MaterialUserInst is { } u && (((u.MaterialName ?? "") + (u.Link ?? "")).Contains(theme.Family) || theme.DrivesLikeRoad(u.MaterialName ?? "")));
}
