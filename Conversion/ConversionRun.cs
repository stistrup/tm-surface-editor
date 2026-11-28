using System.Numerics;
using GBX.NET;
using GBX.NET.Engines.Game;
using static TmSurfaceEditor.BlockFlags;

namespace TmSurfaceEditor;

// one map's conversion: what it works from and what's been decided so far
internal sealed class ConversionRun
{
    public static readonly HashSet<int> NoClips = [];

    public CGameCtnChallenge Map { get; }
    public string Collection { get; }
    public ConversionRules Rules { get; }
    public ConversionReport Report { get; } = new();

    // what pieces are built as: the map's, with the piece's theme while its pick runs (WithTheme)
    public ItemLook Look { get; private set; }

    public ConversionRules DataRules { get; }
    public HashSet<string> KnownBlocks { get; }
    public BlockCatalog Shapes { get; }
    public ItemBuilder Items { get; }
    public SurfaceParents SurfaceParents { get; }
    public Dictionary<string, List<(Vector3 A, Vector3 B, Vector3 C)>> FlatTops { get; }

    // clips as in the original
    public List<CGameCtnBlock> Grid { get; }
    public List<ClipResolver.Placed> Placed { get; }
    public List<HashSet<int>> Target { get; }
    public Dictionary<CGameCtnBlock, List<Int3>> Cells { get; } = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CGameCtnBlock, HashSet<int>> clips = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CGameCtnBlock, int> variants = new(ReferenceEqualityComparer.Instance);
    // terrain height per column
    private readonly Dictionary<(int X, int Z), int> terrainTop;

    public CoverArea Cover { get; }
    // converted blocks' surfaces, set once the blocks are decided
    public CoverSurfaces? ConvertedSurfaces { get; set; }

    // picks that wouldn't change a piece (blocks, items), learnt for the preview
    public Dictionary<object, HashSet<string>> CannotPick { get; } = new(ReferenceEqualityComparer.Instance);
    public HashSet<CGameCtnBlock> Replaced { get; } = new(ReferenceEqualityComparer.Instance);
    public HashSet<CGameCtnBlock> Renamed { get; } = new(ReferenceEqualityComparer.Instance);
    public HashSet<CGameCtnBlock> Skinned { get; } = new(ReferenceEqualityComparer.Instance);
    // renamed only at the end: clips and snow work on the native name
    public Dictionary<CGameCtnBlock, BuiltBlock> Customs { get; } = new(ReferenceEqualityComparer.Instance);
    // planning: pieces whose items weren't built yet, with the item file (custom blocks say so themselves)
    public Dictionary<CGameCtnBlock, string> Waiting { get; } = new(ReferenceEqualityComparer.Instance);
    public Dictionary<CGameCtnAnchoredObject, string> WaitingItems { get; } = new(ReferenceEqualityComparer.Instance);
    // embedded item files and the original block or item each was placed for
    public List<(object Piece, string File)> PlacedFor { get; } = [];
    public Dictionary<CGameCtnBlock, (string Archetype, IReadOnlySet<int> Baked, bool Lift)> BuiltAs { get; } = new(ReferenceEqualityComparer.Instance);
    public HashSet<CGameCtnBlock> Stacked { get; } = new(ReferenceEqualityComparer.Instance);
    public Dictionary<(int X, int Z), (CGameCtnBlock Block, int Variant, int Mobil)>? CoveredGameplay { get; set; }

    // a covered gameplay block's ground (the terrain cell under it) -> the block
    public Dictionary<CGameCtnBlock, CGameCtnBlock> GroundOf { get; } = new(ReferenceEqualityComparer.Instance);
    // snow terrain cells, with the shape their flags held
    public List<(CGameCtnBlock Block, int Variant, int Mobil)> Covered { get; } = [];
    // custom bodies in snow; their trees freeze
    public HashSet<CGameCtnBlock> CoverBodies { get; } = new(ReferenceEqualityComparer.Instance);
    public List<CGameCtnBlock> EngineOffGates { get; } = [];
    // convertScenery off: left alone by the neighbour and top passes too
    public HashSet<CGameCtnBlock> SceneryKept { get; } = new(ReferenceEqualityComparer.Instance);
    public HashSet<CGameCtnBlock> Topped { get; } = new(ReferenceEqualityComparer.Instance);
    // the rule that dealt with each block
    public Dictionary<CGameCtnBlock, string> DecidedBy { get; } = new(ReferenceEqualityComparer.Instance);

    public ConversionRun(CGameCtnChallenge map, string collection, ConversionRules rules, ConversionRules dataRules, HashSet<string> knownBlocks,
        BlockCatalog shapes, ItemBuilder items, ItemLook look, SurfaceParents surfaceParents, Dictionary<string, List<(Vector3 A, Vector3 B, Vector3 C)>> flatTops)
    {
        (Map, Collection, Rules, DataRules, KnownBlocks, Shapes, Items, Look, SurfaceParents, FlatTops) = (map, collection, rules, dataRules, knownBlocks, shapes, items, look, surfaceParents, flatTops);
        var resolver = this.resolver = new ClipResolver(shapes);
        Grid = map.GetBlocks().Where(b => !b.IsFree).ToList();
        Placed = resolver.OfAll(Grid);
        Target = resolver.Resolve(Placed);
        for (int i = 0; i < Grid.Count; i++)
        {
            (clips[Grid[i]], variants[Grid[i]]) = (Target[i], Placed[i].Variant);
            Cells[Grid[i]] = resolver.UnitCells(Placed[i]).ToList();
        }
        terrainTop = Grid.Where(b => b.IsGround).SelectMany(b => Cells[b]).GroupBy(c => (c.X, c.Z)).ToDictionary(g => g.Key, g => g.Max(c => c.Y));
        // snow picked at ground level snows its column; a block up in the air snows only itself
        foreach (var block in Grid)
            if (rules.PieceChoice(block) is "snow" or "snowflip" && (block.IsGround || shapes.IsTerrain(block.Name) || BelowGround(block)))
                rules.CoverCells.Add((block.Coord.X, block.Coord.Z));
        Cover = new CoverArea(this);
    }

    private readonly ClipResolver resolver;

    // the theme's own sides: no name of their own, so the items stay as they were
    public IDisposable WithTheme(string? name, string? sides = null)
    {
        var before = Look;
        var theme = Items.ThemeNamed(name);
        Look = Look with { Theme = theme, Sides = sides == theme.Sides ? null : sides };
        return new Restore(() => Look = before);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
    private Dictionary<Int3, List<int>>? byCell;

    // a clipless block here (the stand-in): a neighbour would show clips it hides now, borders where the two joined
    public bool ClipsShowWithout(CGameCtnBlock block)
    {
        if (byCell is null)
        {
            byCell = [];
            for (int i = 0; i < Grid.Count; i++)
                foreach (var c in Cells[Grid[i]]) (byCell.TryGetValue(c, out var l) ? l : byCell[c] = []).Add(i);
        }
        var self = Grid.IndexOf(block);
        Int3[] steps = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)];
        var near = Cells[block].SelectMany(c => steps.Select(s => c + s)).SelectMany(c => byCell.GetValueOrDefault(c) ?? []).Where(i => i != self).Distinct().ToList();
        if (near.Count == 0) return false;
        var with = resolver.Resolve([.. near.Select(i => Placed[i]), Placed[self]]);
        var without = resolver.Resolve([.. near.Select(i => Placed[i])]);
        return near.Index().Any(n => without[n.Index].Except(with[n.Index]).Any());
    }

    // the resolver's variant, may differ from the placed one (VariantOf)
    public int Variant(CGameCtnBlock block) => block.IsFree ? VariantOf(block) : variants[block];

    public IReadOnlySet<int> Clips(CGameCtnBlock block) => block.IsFree ? BlockKinds.FreeClips(Shapes, block) : clips[block];

    // at or below the ground in one of its cells
    public bool BelowGround(CGameCtnBlock block) => Cells[block].Any(c => terrainTop.TryGetValue((c.X, c.Z), out var groundY) && c.Y <= groundY);

    // deco set into the terrain
    public bool InTerrain(CGameCtnBlock block) => !block.IsGround && !block.IsFree && block.Name.StartsWith("Deco") && BelowGround(block);

    // grid blocks by cell, free blocks by position
    public bool OnKeepList(CGameCtnBlock block)
        => !Rules.RulesOn && Rules.PieceChoice(block) is null || (block.IsFree
            ? block.AbsolutePositionInMap is { } p && Rules.Keep.Any(e => ConversionRules.IsAt(e, block.Name, new Vector3(p.X, p.Y, p.Z)) == true)
            : Rules.Keep.Contains(ConversionRules.KeepKey(block.Name, block.Coord.X, block.Coord.Y, block.Coord.Z)));
}
