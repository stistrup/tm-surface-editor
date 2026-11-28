using GBX.NET;

namespace TmSurfaceEditor;

internal static class MapFile
{
    // chunks from newer game versions that GBX.NET can't read stay raw instead of failing the map
    public static readonly GbxReadSettings ReadSettings = new() { SafeSkippableChunks = true };
}
