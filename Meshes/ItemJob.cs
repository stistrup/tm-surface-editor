using System.Numerics;

namespace TmSurfaceEditor;

// what one item is made from
internal sealed record ItemJob(Theme Theme, ItemRequest Request, ItemRecipe Recipe, BlockCatalog Catalog, ItemMaterials Materials, Matrix4x4 Tilt,
    MeshExporter Export, List<(string Path, Matrix4x4 Transform)> Parts, string? Waypoint)
{
    public string Block => Request.Block;
    public ItemKind Kind => Request.Kind;
    public string? Environment => Catalog.Environment;
    public bool Gameplay => BlockNames.IsGameplayBlock(Block);

    public static ItemJob For(ItemRequest r, Theme theme)
    {
        var catalog = new BlockCatalog(Paths.ExtractedStadium) { Environment = r.Environment };
        var recipe = ItemRecipe.For(r, catalog, theme);
        var materials = ItemMaterials.For(r, recipe, theme, catalog.Environment);
        var tilt = Matrix4x4.CreateFromYawPitchRoll(0, r.Tilt.X, r.Tilt.Y);
        var export = ItemExporters.For(r, recipe, catalog, materials.Map, theme, tilt);
        var parts = catalog.FindPlacedBlockParts(r.Block, r.Ground, r.Variant, r.Mobil, r.Clips)
            ?? throw new InvalidDataException($"{r.Block} has nothing to draw");
        var waypoint = recipe.Skin ? null : catalog.Waypoint(r.Block);
        return new(theme, r, recipe, catalog, materials, tilt, export, parts, waypoint);
    }

    public bool IsTerrainFace(MeshPiece p) => TerrainFaces.IsTerrain(p.Material, Environment);

    // a material left as the game's that the block's modifier swaps (PlatformGrass: TrackWall drawn as concrete): the modifier's version
    public string? Modified(string material)
    {
        if (Materials.Map.ContainsKey(material) && !Materials.Native.Contains(material)
            || Catalog.MaterialModifierOf(Block) is not { Folder: { } folder } modifier || !modifier.Swaps.TryGetValue(material, out var swapped)) return null;
        var name = MaterialLib.ModifiedName(Path.GetFileName(folder), swapped);
        return MaterialLib.NativeLink(name, Environment) is not null ? name : null;
    }

    // left as the game's own material, linked after import; also any unmapped one the importer's library lacks
    public bool LinksNative(string material)
        => (Materials.Native.Contains(material)
                || !Materials.Map.ContainsKey(material) && (Recipe.Body && !Theme.KeepsOwnSurface(material) || MaterialLib.Surface(material) is null))
            && MaterialLib.NativeLink(material, Environment) is not null;
}
