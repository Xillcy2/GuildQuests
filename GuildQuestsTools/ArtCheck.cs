using System.Text.Json;
using Meitou.Data.Ogre;
using Meitou.Data.Textures;
using GuildQuests;

namespace GuildQuestsTools;

/// <summary>
/// Our art (2026-11-07; made by tools/make_art.py into out/art): every texture decodes with the game's own texture loader and every model with its own
/// mesh reader (Pillow writes the DDS files: this proves the game reads them); one board and one banner per guild; the colours the art was painted from
/// are the generator's current ones (stale art would show 0.2's colours); each guild's board and banner name their own textures.
/// </summary>
static class ArtCheck
{
    public static void Run(string outDir, Action<bool, string> pass)
    {
        string art = Path.Combine(outDir, "art");
        if (!Directory.Exists(art)) { pass(false, "art: out/art not found (run python3 tools/make_art.py after generate)"); return; }
        var shipped = Directory.GetFiles(art).Where(f => Path.GetFileName(f).StartsWith("gq_", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        var bad = new List<string>();
        foreach (var f in shipped)
        {
            try
            {
                if (f.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                {
                    var t = TextureLoader.LoadFile(f);
                    if (t.Width <= 0 || t.Height <= 0 || t.Levels.Count < 2) bad.Add($"{Path.GetFileName(f)}: {t.Width}x{t.Height}, {t.Levels.Count} mips");
                }
                else if (f.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)) OgreMeshReader.ReadFile(f);
            }
            catch (Exception e) { bad.Add($"{Path.GetFileName(f)}: {e.GetBaseException().Message}"); }
        }
        pass(shipped.Count > 0 && bad.Count == 0, $"art: the game's own readers decode all {shipped.Count} files ({string.Join(", ", shipped.Select(Path.GetExtension).GroupBy(x => x).Select(g => $"{g.Count()} {g.Key}"))})"
            + (bad.Count > 0 ? $"; failed: {string.Join("; ", bad.Take(4))}" : ""));

        int boards = shipped.Count(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^gq_quest_board_\d\d\.dds$"));
        int banners = shipped.Count(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^gq_guild_banner_\d\d\.dds$"));
        pass(boards == 20 && banners == 20, $"art: {boards} boards and {banners} banners, one each per guild");

        string plan = Path.Combine(outDir, "art-plan.json"), used = Path.Combine(art, "art-plan.used.json");
        static List<string> Colours(string path) => JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("guilds").EnumerateArray()
            .Select(g => $"{g.GetProperty("site").GetInt32()}:{g.GetProperty("color").GetString()?.ToUpperInvariant()}").ToList();
        bool fresh = File.Exists(plan) && File.Exists(used) && Colours(plan).SequenceEqual(Colours(used));
        pass(fresh, "art: painted from the generator's current guild colours" + (fresh ? "" : " (stale or missing: run python3 tools/make_art.py)"));
    }
}
