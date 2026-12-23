using GuildQuests.Core;
using Xunit;

namespace GuildQuests.Tests;

public class FurnishingsTests
{
    static readonly string Root = Path.Combine(Path.GetTempPath(), "gq");
    static readonly Dictionary<string, string> Mods = new() { ["Little Garden"] = Path.Combine(Root, "294", "Little Garden.mod") };

    static string? Resolve(string path, HashSet<string> missing, bool onDisk = true) => Furnishings.Resolve(path, "GuildQuests", Mods, missing, _ => onDisk);

    [Fact]
    public void A_model_or_texture_of_a_mod_on_disk_gets_its_full_path()
    {
        var missing = new HashSet<string>();
        Assert.Equal(Path.Combine(Root, "294", "materials", "a.dds"), Resolve(@".\mods\Little Garden\materials\a.dds", missing));
        Assert.Equal(Path.Combine(Root, "294", "materials", "a.dds"), Resolve(@".\mods\little garden\materials\a.dds", missing));
        Assert.Equal(Path.Combine(Root, "294", "buildings", "b.mesh"), Resolve(@".\mods\Little Garden\buildings\b.mesh", missing));
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData(@".\data\buildings\materials\a.dds")]
    [InlineData(@".\mods\GuildQuests\art\a.dds")]
    [InlineData(@".\mods\Little Garden\buildings\a.xml")]
    [InlineData("")]
    [InlineData("a.dds")]
    public void Other_paths_stay(string path)
    {
        var missing = new HashSet<string>();
        Assert.Null(Resolve(path, missing));
        Assert.Empty(missing);
    }

    [Fact]
    public void A_file_that_is_not_there_stays() => Assert.Null(Resolve(@".\mods\Little Garden\x.dds", [], onDisk: false));

    [Fact]
    public void A_mod_that_is_not_installed_is_named_once_whether_by_model_or_texture()
    {
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Null(Resolve(@".\mods\Interior Plus\a.dds", missing));
        Assert.Null(Resolve(@".\mods\Interior Plus\a.mesh", missing));
        Assert.Equal(["Interior Plus"], missing);
        Assert.Contains("Interior Plus", Furnishings.Notice(missing));
        Assert.Null(Furnishings.Notice([]));
    }
}
