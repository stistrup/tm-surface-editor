using System.Text.RegularExpressions;

namespace TmSurfaceEditor;

// a placed custom block's name -> the item it was built from; Archetype = the native block the game draws its clips from
internal sealed partial record CustomBlockMesh(string Item, string Source, int Variant, int Mobil = 0)
{
    public string Archetype { get; init; } = Source;
    // ice raised over the same native block, which stays placed under it
    public bool Stacked { get; init; }
    // CoverBlocks' terrain and gameplay ground: on DecoPlatformBase, whose clips the game doesn't show there (none in game shots); the source's clips aren't drawn either
    public bool Cover { get; init; }

    private const string Suffix = ".Block.Gbx_CustomBlock";

    public static CustomBlockMesh? Parse(string blockName)
    {
        if (!Paths.IsOurs(blockName) || !blockName.EndsWith(Suffix)) return null;
        var item = BlockExtras().Replace(blockName[(blockName.IndexOf('\\') + 1)..^Suffix.Length], "");
        var theme = Theme.ForItem(item);
        if (item.IndexOf(theme.NameTag) <= 0) return null;
        var source = ItemRecipe.SourceBlock(item, theme);
        var variant = VariantMark().Match(item);
        var on = OnArchetype().Match(blockName);
        var mesh = variant.Success
            ? new CustomBlockMesh(item, source, int.Parse(variant.Groups[1].Value), int.Parse(variant.Groups[2].Value))
            : new CustomBlockMesh(item, source, 0);
        return mesh with { Archetype = on.Success ? on.Groups[1].Value : mesh.Source, Stacked = blockName.Contains("_lift1"), Cover = CoverBlock().IsMatch(blockName) };
    }

    // see ItemBuilder.BlockFor and CoverBlocks
    [GeneratedRegex(@"(_on_[^_]+)?(_lift1)?(_r\d+(l\d+)?)?(_snowland|_snowhollow|_decosnow2|_snowground)?(_k[0-9A-F]{8})?$")]
    private static partial Regex BlockExtras();

    [GeneratedRegex(@"_(snowland|snowhollow|snowground)(_k[0-9A-F]{8})?\.Block\.Gbx_CustomBlock$")]
    private static partial Regex CoverBlock();

    [GeneratedRegex(@"_on_([^_.]+)")]
    private static partial Regex OnArchetype();

    [GeneratedRegex(@"_v(\d+)m(\d+)_")]
    private static partial Regex VariantMark();
}
