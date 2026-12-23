using System.Text.Json;
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// The 0.7.7 water check (<c>trial-floors &lt;package&gt; [--write]</c>): loads the player's load order with the package's own GuildQuests.mod and leveldata,
/// measures every hall's trial floors again (<see cref="TrialFloors.Measure"/>: dry first, then the largest) and prints, per hall, where the game stands
/// the house and the game's water state on each floor (Meitou.Simulation.Bodies.Speed.WaterState). The world has one water level everywhere, so a
/// basement under it is flooded whatever the ground looks like; in deep water nobody can be hit in melee. Each hall's examiner style comes from the
/// package's trialfloors.json. Exit 1 when a hall has no dry trial floor, 2 when the package is not complete.
/// </summary>
static class TrialFloorWater
{
    public static int Run(string package, bool write, bool fresh = false)
    {
        string mod = Path.Combine(package, Ids.File), spots = Path.Combine(package, TrialFloorSpots.File);
        if (!File.Exists(mod) || !File.Exists(spots)) { Console.WriteLine($"not a built package (no {Ids.File} or {TrialFloorSpots.File}): {package}"); return 2; }
        var published = TrialFloorSpots.Parse(File.ReadAllText(spots), out var problems);
        foreach (var p in problems) Console.WriteLine($"published file: {p}");
        var styles = JsonDocument.Parse(File.ReadAllText(spots)).RootElement.GetProperty("sites").EnumerateArray()
            .ToDictionary(e => e.GetProperty("site").GetInt32(), e => Enum.Parse<ExaminerStyle>(e.GetProperty("style").GetString()!));
        var g = GameData.Load(mod);
        var measure = new TrialFloors(g);
        var floors = new List<TrialFloors.Measured>();
        int wet = 0;
        for (int site = 0; site < Sites.Count; site++)
        {
            string town = SiteTable.Sites[site].Town;
            float standY = measure.StandY(site);
            string was = published.TryGetValue(site, out var old)
                ? $"published: {(old.FloorY < 0 ? "basement" : "upstairs")} {TrialFloors.WaterWords(Meitou.Simulation.Bodies.Speed.WaterState(standY + old.Low, 1, swims: true))}"
                : "published: none";
            if (measure.Measure(site, styles.GetValueOrDefault(site), out string? problem) is not { } f)
            {
                Console.WriteLine($"FAIL hall {site + 1,2} {town,-16} {problem}; {was}");
                wet++;
                continue;
            }
            floors.Add(f);
            string Kind(TrialFloors.Measured m) => m.FloorY < 0 ? "basement" : "upstairs";
            Console.WriteLine($"PASS hall {site + 1,2} {town,-16} house at {standY / 10,5:0.0} m: trial {Kind(f)} lowest {(standY + f.Low) / 10:0.0} m ({TrialFloors.WaterWords(f.WaterState)})"
                + string.Concat(f.Others.Select(o => $"; other {Kind(o)} {(standY + o.Low) / 10:0.0} m ({TrialFloors.WaterWords(o.WaterState)})"))
                + $"; {was}{(old is not null && Kind(f) != (old.FloorY < 0 ? "basement" : "upstairs") ? " -> CHANGED" : "")}");
        }
        Console.WriteLine($"{floors.Count} of {Sites.Count} halls have a dry trial floor; {wet} have none");
        if (write && wet == 0)
        {
            Merge(spots, floors, fresh ? [] : published);
            Console.WriteLine($"written: {spots}");
        }
        return wet == 0 ? 0 : 1;
    }

    /// <summary>
    /// Writes the measured floors into the package's trialfloors.json, keeping what was played: a hall whose trial stays on the same storey keeps its
    /// published spots (verified in play; a newer game's walking mesh can move a spot by a step, as Catun's stair foot moved 1.8 m between 0.27.1 and
    /// 0.32.0) and only gains its lowest point ("low") and its other floors ("others"); a hall whose trial moves to another storey (Bad Teeth: a dry
    /// upstairs instead of the flooded basement) is written as measured.
    /// </summary>
    static void Merge(string file, List<TrialFloors.Measured> floors, Dictionary<int, TrialFloor> published)
    {
        string dir = Path.Combine(Path.GetTempPath(), "gq-trialfloors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        TrialFloors.Write(dir, floors);
        var measured = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dir, TrialFloorSpots.File)))!;
        Directory.Delete(dir, recursive: true);
        var old = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        var byOld = old["sites"]!.AsArray().ToDictionary(e => e!["site"]!.GetValue<int>(), e => e!);
        var sites = new System.Text.Json.Nodes.JsonArray();
        foreach (var e in measured["sites"]!.AsArray())
        {
            int site = e!["site"]!.GetValue<int>();
            var f = floors.Single(x => x.Site == site);
            bool same = published.TryGetValue(site, out var was) && (was.FloorY < 0) == (f.FloorY < 0) && byOld.ContainsKey(site);
            var row = same ? byOld[site].DeepClone() : e.DeepClone();
            if (same)
            {
                row["low"] = e["low"]!.DeepClone();
                row["others"] = e["others"]!.DeepClone();
            }
            Console.WriteLine($"hall {site + 1,2}: {(same ? "published spots kept" : "MEASURED (trial moved to another storey)")}");
            sites.Add(row);
        }
        old["sites"] = sites;
        File.WriteAllText(file, old.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
