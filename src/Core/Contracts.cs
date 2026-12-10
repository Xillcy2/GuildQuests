using System.Text.Json;

namespace GuildQuests.Core;

/// <summary>A hand-written contract from contracts.json (design §6 "Contract"): a kind, a target record, a count, the lowest rank, a fixed reward.</summary>
public sealed record Contract(string Id, QuestKind Kind, string Target, string Name, int Count, Rank Rank, int Cats, int Rep)
{
    /// <summary>As a board candidate, offered by any guild (not limited by reach); <paramref name="x"/>/<paramref name="z"/>: where it is shown.</summary>
    public Candidate ToCandidate(float x, float z) =>
        new(Kind, Target, Name, x, z, MinRank: Rank, Anywhere: true, Count: Count, Cats: Cats, Rep: Rep, Contract: Id);
}

/// <summary>
/// Reads contracts.json: <c>{"contracts": [{"id", "kind": "kill"|"hunt"|"bring"|"boss", "target", "name", "count", "rank", "cats", "rep"}]}</c>.
/// Comments and trailing commas are allowed. A bad entry is skipped with a problem line; the rest load.
/// </summary>
public static class Contracts
{
    sealed class FileDto { public List<EntryDto> Contracts { get; set; } = []; }

    sealed class EntryDto
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Target { get; set; } = "";
        public string Name { get; set; } = "";
        public int Count { get; set; } = 1;
        public string Rank { get; set; } = "F";
        public int Cats { get; set; }
        public int Rep { get; set; }
    }

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    public static List<Contract> Parse(string json, List<string> problems)
    {
        var list = new List<Contract>();
        FileDto? file;
        try { file = JsonSerializer.Deserialize<FileDto>(json, Json); }
        catch (JsonException e) { problems.Add($"contracts.json is not valid JSON ({e.Message})"); return list; }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in file?.Contracts ?? [])
        {
            QuestKind? kind = e.Kind.ToLowerInvariant() switch
            {
                "kill" => QuestKind.KillFaction, "hunt" => QuestKind.HuntAnimal, "bring" => QuestKind.BringItems, "boss" => QuestKind.Boss, _ => null,
            };
            string why = e.Id.Length == 0 ? "no id" : !seen.Add(e.Id) ? "id used twice" : kind is null ? $"kind '{e.Kind}' is not kill, hunt, bring or boss"
                : e.Target.Length == 0 ? "no target" : e.Name.Length == 0 ? "no name" : e.Count < 1 ? "count below 1"
                : !Ranks.TryParse(e.Rank, out _) ? $"rank '{e.Rank}' is not F..S" : e.Cats < 0 || e.Rep < 0 ? "negative reward" : "";
            if (why.Length > 0) { problems.Add($"contract '{e.Id}': {why}: skipped"); continue; }
            Ranks.TryParse(e.Rank, out var rank);
            list.Add(new Contract(e.Id, kind!.Value, e.Target, e.Name, kind == QuestKind.Boss ? 1 : e.Count, rank, e.Cats, e.Rep));
        }
        return list;
    }
}
