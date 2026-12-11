using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>MeshCache.Misses е общ брояч за целия процес: тестът върви сам, след паралелните,
/// иначе мрежите, строени от другите тестове в същия момент, го объркват.</summary>
[CollectionDefinition(nameof(MeshCacheCounter), DisableParallelization = true)]
public class MeshCacheCounter { }

[Collection(nameof(MeshCacheCounter))]
public class MeshCacheTests
{
    [Fact]
    public void Mesh_cache_does_not_rebuild_unchanged_solids()
    {
        var s = new CylinderSolid { Radius = 7.123, Height = 9.87, Segments = 77 };
        s.BuildMesh();
        int misses = MeshCache.Misses;
        for (int i = 0; i < 20; i++) { s.X = i; s.Color = "#00000" + (i % 10); s.BuildMesh(); }
        Assert.Equal(misses, MeshCache.Misses);
        s.Height = 11;
        s.BuildMesh();
        Assert.Equal(misses + 1, MeshCache.Misses);
    }
}
