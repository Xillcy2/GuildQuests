using Meitou.Data.Fcs;

namespace GuildQuestsTools;

static class RivalCampData
{
    const string NpcClass = "NPC class";

    public static void MarkOutlaw(FcsRecord rival)
    {
        // Town law protects ordinary mercenaries as bystanders. These two records
        // are the hostile targets of a posted guild contract.
        rival.Ints[NpcClass] = (int)GuildQuests.Ids.RivalCampNpcClass;
    }

    /// <summary>0.8.2: an examiner is no town police and no bystander (<see cref="GuildQuests.Ids.ExaminerNpcClass"/>).</summary>
    public static void MarkExaminer(FcsRecord examiner) => examiner.Ints[NpcClass] = (int)GuildQuests.Ids.ExaminerNpcClass;

    public static int Update(string path)
    {
        var file = FcsReader.ReadFile(path);
        foreach (string id in new[] { GuildQuests.Ids.Rival, GuildQuests.Ids.RivalCaptain })
            MarkOutlaw(file.Records.Single(r => r.StringId == id));
        foreach (string id in GuildQuests.Ids.AllExaminers) MarkExaminer(file.Records.Single(r => r.StringId == id));
        FcsWriter.WriteFile(file, path);
        return 0;
    }
}
