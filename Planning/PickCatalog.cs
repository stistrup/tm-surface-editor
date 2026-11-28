namespace TmSurfaceEditor;

// data/picks.jsonc: a pick = material + way (+ option)
internal sealed record PickCatalog(
    Dictionary<string, PickCatalog.Named> Materials,
    Dictionary<string, PickCatalog.Named> Ways,
    Dictionary<string, PickCatalog.Named> Options,
    Dictionary<string, PickCatalog.Pick> Picks,
    Dictionary<string, PickCatalog.Kind> Kinds)
{
    // Sides (ways): the pieces' sides can be chosen too. Sides only: BlocksOnly, only custom blocks can have them; VariantOf + Option, a tick under those sides
    public sealed record Named(string Label, string Description, bool Sides = false, bool BlocksOnly = false, string? VariantOf = null, string? Option = null);

    // data/sides.jsonc, and each material's own (its theme's)
    public Dictionary<string, Named> SideWords { get; init; } = [];
    public Dictionary<string, string> DefaultSides { get; init; } = [];

    public sealed record Pick(string Label, string Material, string? Way, string? Option);

    // Ways: a pick shown under another way for this kind (snow cover on deco is a custom block)
    public sealed record Kind(string Label, List<string> Picks, Dictionary<string, string>? Ways = null);

    public sealed record Choice(string Value, string Label, string Material, string? Way, string? Option);

    // labels in their order: ways in theirs is the default order
    public sealed record Words(Dictionary<string, Named> Materials, Dictionary<string, Named> Ways, Dictionary<string, Named> Options,
        Dictionary<string, Named> Sides, Dictionary<string, string> DefaultSides);

    public static PickCatalog Load(string dataDir)
    {
        var catalog = Jsonc.Load<PickCatalog>(Path.Combine(dataDir, "picks.jsonc"));
        var unknown = catalog.Picks.Keys.Where(p => p != "" && !ConversionRules.IsPieceChoice(p))
            .Concat(catalog.Kinds.Values.SelectMany(k => k.Picks).Where(p => !catalog.Picks.ContainsKey(p)))
            .Concat(catalog.Picks.Values.SelectMany(p => new[] { p.Material }.Where(m => !catalog.Materials.ContainsKey(m))
                .Concat(new[] { p.Way }.Where(w => w is not null && !catalog.Ways.ContainsKey(w)))
                .Concat(new[] { p.Option }.Where(o => o is not null && !catalog.Options.ContainsKey(o)))!))
            .Concat(catalog.Kinds.Values.SelectMany(k => k.Ways ?? []).SelectMany(w => new[] { w.Key }.Where(p => !catalog.Picks.ContainsKey(p))
                .Concat(new[] { w.Value }.Where(way => !catalog.Ways.ContainsKey(way)))))
            .ToList();
        if (unknown.Count > 0) throw new FormatException($"picks.jsonc: unknown pick(s), material(s), way(s) or option(s) {string.Join(", ", unknown.Distinct())}");
        return catalog with
        {
            SideWords = SideChoice.All(dataDir).ToDictionary(s => s.Key, s => new Named(s.Value.Label, "", BlocksOnly: s.Value.Link is not null, VariantOf: s.Value.VariantOf, Option: s.Value.Option)),
            DefaultSides = catalog.Materials.Keys.Where(m => Theme.Exists(dataDir, m)).ToDictionary(m => m, m => Theme.Load(dataDir, m).Sides),
        };
    }

    public Dictionary<string, List<Choice>> Choices
        => Kinds.ToDictionary(k => k.Key, k => k.Value.Picks
            .Select(p => Picks[p] is var c ? new Choice(p, c.Label, c.Material, k.Value.Ways?.GetValueOrDefault(p) ?? c.Way, c.Option) : null!).ToList());

    public Dictionary<string, string> KindLabels => Kinds.ToDictionary(k => k.Key, k => k.Value.Label);

    public Words Labels => new(Materials, Ways, Options, SideWords, DefaultSides);
}
