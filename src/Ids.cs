namespace GuildQuests;

/// <summary>
/// The string ids of the records GuildQuests.mod defines: written by the generator (GuildQuestsTools), looked up by the mod; one file, compiled
/// into both. Numbers are fixed forever (a renumbered record is a different record in every save): add new ones, never reuse or change one.
/// </summary>
public static class Ids
{
    public const string File = "GuildQuests.mod";
    static string Of(int n) => $"{n}-{File}";

    // Factions (100s)
    public static readonly string FactionGuild = Of(101), FactionWanderers = Of(102), FactionRivals = Of(103), FactionExaminers = Of(104),
        FactionRobbers = Of(105);
    public static readonly string SquadWanderers = Of(430), SquadRobbers = Of(431), SquadExaminers = Of(432), SquadCaravan = Of(433);
    /// <summary>A rival adventurers' camp (a board quest kind from rank E), spawned by the camp part where the quest says.</summary>
    public static readonly string SquadRivalCamp = Of(434);
    /// <summary>The examiners of each rank trial, E..S (index 0 = the rank E trial): more of them and stronger at each rank.</summary>
    public static readonly string[] SquadExaminersByRank = [Of(435), Of(436), Of(437), Of(438), Of(439), Of(429)];
    public static readonly string AiExaminerPackage = Of(901), AiCaravanPackage = Of(902);
    /// <summary>Per-guild uniform factions. Each gets a distinct COLOR_DATA scheme so every staff member in one house shares its colors.</summary>
    public static readonly string[] GuildFactions = Enumerable.Range(0, 20).Select(i => Of(110 + i)).ToArray();

    // Buildings (200s): the guild house types, one per (vanilla house, vanilla interior) pair (SiteTable.Houses), the quest board and its part.
    public static readonly string[] Houses = [Of(201), Of(202), Of(203), Of(204), Of(205), Of(206), Of(207), Of(208), Of(209)];
    public static readonly string QuestBoard = Of(220), QuestBoardPart = Of(221);

    // Guild halls (1000s, 2026-11-07). One house per site, a copy of its site's house type with its own interior, still named "Adventurers Guild": a
    // save keeps a building's interior NAME and rebuilds the furniture from current data under it, and the building record comes from the current
    // zone file, so a new record behind the same placement reaches games saved with 0.2. The 9 shared records above stay defined, placed nowhere.
    static string[] Run(int first) => Enumerable.Range(0, 20).Select(i => Of(first + i)).ToArray();
    public static readonly string[] SiteHouses = Run(1001);
    /// <summary>Each guild's quest board (its colour on the board's trim), the board's one part (model + material) and the material (texture + glow map).</summary>
    public static readonly string[] SiteBoards = Run(1021), SiteBoardParts = Run(1041), SiteBoardMaterials = Run(1061);
    /// <summary>Each guild's banner outside its door: the vanilla banner with a cloth in the guild's colour (its part and material).</summary>
    public static readonly string[] SiteBanners = Run(1081), SiteBannerParts = Run(1101), SiteBannerMaterials = Run(1121);
    /// <summary>The GUILD sign (one for every house: the vanilla sign bracket and a panel of ours), its panel part and material.</summary>
    public static readonly string GuildSign = Of(1141), GuildSignPart = Of(1142), GuildSignMaterial = Of(1143);
    /// <summary>The Emperor Statue made small enough for a room (the vanilla one is 8.4 m tall).</summary>
    public static readonly string GuildStatue = Of(1144);

    // Characters (300s)
    public static readonly string Receptionist = Of(301), Guard = Of(302), Elite = Of(303);
    public static readonly string Examiner = Of(304);
    /// <summary>The rank and file of a guild house (2026-11-07): adventurers and a veteran standing guard with the staff.</summary>
    public static readonly string Adventurer = Of(305), Veteran = Of(306);
    /// <summary>The examiner character of each rank trial, E..S.</summary>
    public static readonly string[] ExaminersByRank = [Of(310), Of(311), Of(312), Of(313), Of(314), Of(315)];
    /// <summary>A rival adventurer (camp member).</summary>
    public static readonly string Rival = Of(320), RivalCaptain = Of(321);
    internal const Meitou.Data.Gameplay.FundamentalType RivalCampNpcClass = Meitou.Data.Gameplay.FundamentalType.Bandit;
    /// <summary>0.8.2: every examiner's class. A copied town soldier (MILITARY) in his home town is police to the game: each trial blow was an Assault.</summary>
    internal const Meitou.Data.Gameplay.FundamentalType ExaminerNpcClass = Meitou.Data.Gameplay.FundamentalType.Bandit;

    // Squads (400s): the guild staff: receptionist (leader, runs the shop and the board), guards and the Guild Elite. One resident squad, because a
    // town building houses one squad (ResidentHomes.Assign) and the guild house is the only building the mod owns in a town.
    public static readonly string SquadStaff = Of(401);
    /// <summary>One staff template per guild house, allowing its faction uniform scheme to remain distinct.</summary>
    public static readonly string[] GuildStaff = Enumerable.Range(0, 20).Select(i => Of(440 + i)).ToArray();

    // The guild shop's stock by rank F..S (data-only templates: never spawned; RankShop fills the staff's shop from them).
    public static readonly string[] ShopRanks = [Of(411), Of(412), Of(413), Of(414), Of(415), Of(416), Of(417)];

    // Items (500s)
    public static readonly string Licence = Of(501);

    // Dialogue (600s), its lines (700s) and actions (800s)
    public static readonly string DialogueReceptionist = Of(601);
    /// <summary>What the guild's guards, adventurers and Elite say when talked to (event 1, on each member CHARACTER's own dialogue list).</summary>
    public static readonly string DialogueMember = Of(602);
    public static readonly string LineMemberGreeting = Of(731), LineMemberAdvice = Of(732), LineMemberTrials = Of(733), LineMemberContracts = Of(734),
        LineMemberBye = Of(735), LineMemberAdviceAnswer = Of(741), LineMemberTrialsAnswer = Of(742), LineMemberContractsAnswer = Of(743);
    public static readonly string LineGreeting = Of(701), LineShowBoard = Of(711), LineBuyLicence = Of(712), LineShort = Of(713), LineTrade = Of(714),
        LineHow = Of(715), LineBye = Of(716), LineGotLicence = Of(721), LineComeBack = Of(722), LineExplain = Of(723);
    public static readonly string ActBuyLicence = Of(801), CondCanAfford = Of(802), CondHasLicence = Of(803), ActTrade = Of(804), CondMoneyMore = Of(805),
        ActTakeMoney = Of(806), CondMoneyLess = Of(807);

    /// <summary>Dialogue codes (FCS DIALOG_ACTION <c>action name</c> / <c>condition name</c>). Mod codes start at 1000; these are unusual on purpose.</summary>
    public const int EffectBuyLicence = 7101, ConditionCanAffordLicence = 7102, ConditionHasLicence = 7103;

    // 0.5 trial floors (2026-11-09). These ids sit in the 1200s, not in their kinds' hundreds (characters 300s, squads 400s, lines 700s, actions 800s),
    // because those ranges are nearly full and ids are never reused.
    /// <summary>The examiners of each style and gear band: index = style * 3 + band (styles Frontier, Shek, Holy Nation, United Cities, Swamp; bands 0..2).</summary>
    public static readonly string[] SquadFloorExaminers = Enumerable.Range(0, 15).Select(i => Of(1200 + i)).ToArray();
    public static readonly string[] FloorExaminers = Enumerable.Range(0, 15).Select(i => Of(1220 + i)).ToArray();
    public static readonly string[] FloorExaminerLeaders = Enumerable.Range(0, 15).Select(i => Of(1240 + i)).ToArray();
    /// <summary>The stair warden and the trial officiant, and their own 2-member squad (placed by TrialStaffPart while you are near a guild).</summary>
    public static readonly string Warden = Of(1260), Officiant = Of(1261), SquadTrialStaff = Of(1262);
    public static readonly string DialogueWarden = Of(1263), DialogueOfficiant = Of(1264);
    public static readonly string LineWardenGreeting = Of(1270), LineWardenAsk = Of(1271), LineWardenSendDown = Of(1272), LineWardenBye = Of(1273),
        LineOfficiantGreeting = Of(1274), LineOfficiantBegin = Of(1275), LineOfficiantClear = Of(1276), LineOfficiantBye = Of(1277);
    public static readonly string ActWardenAsk = Of(1280), ActWardenSendDown = Of(1281), ActOfficiantBegin = Of(1282);
    /// <summary>Dialogue codes of the trial staff (0.5): ask the warden to go up, send your people down, start the fight.</summary>
    public const int EffectWardenAsk = 7104, EffectWardenSendDown = 7105, EffectOfficiantBegin = 7106;
    /// <summary>
    /// 0.6.2: each guild's COLOR_DATA scheme (its uniform colours), the target of its faction's <c>color</c> reference. Before 0.6.2 the faction carried
    /// an int <c>color</c>, which the game never reads (a wearer's scheme is a reference to a COLOR_DATA record), so the uniforms had no colour.
    /// </summary>
    public static readonly string[] GuildColours = Enumerable.Range(0, 20).Select(i => Of(1300 + i)).ToArray();
    public static int FloorExaminerIndex(Core.ExaminerStyle style, int band) => (int)style * 3 + Math.Clamp(band, 0, 2);
    public static bool IsFloorExaminerSquad(string? record) => record is not null && Array.IndexOf(SquadFloorExaminers, record) >= 0;
    /// <summary>Every examiner CHARACTER record: 0.2's, the rank trials' and the trial floors'.</summary>
    internal static IEnumerable<string> AllExaminers => [Examiner, .. ExaminersByRank, .. FloorExaminers, .. FloorExaminerLeaders];
    public static bool IsTrialStaffSquad(string? record) => record == SquadTrialStaff;

    public static bool IsHouse(string? record) => record is not null && (Array.IndexOf(SiteHouses, record) >= 0 || Array.IndexOf(Houses, record) >= 0);
    /// <summary>The big board on the board wall of each designed hall (0.8): the guild's own board, larger (gen/build.py writes the records).</summary>
    public static readonly string[] GrandBoards = Run(2001);
    /// <summary>A quest board: a guild's own, its big one, or the shared one of 0.2.</summary>
    public static bool IsQuestBoard(string? record) => record is not null && (record == QuestBoard || Array.IndexOf(SiteBoards, record) >= 0 || Array.IndexOf(GrandBoards, record) >= 0);
    public static bool IsStaffSquad(string? record) => record == SquadStaff || Array.IndexOf(GuildStaff, record) >= 0;
    public static bool IsExaminerSquad(string? record) => record == SquadExaminers || Array.IndexOf(SquadExaminersByRank, record) >= 0;
    /// <summary>The faction of a guild house's people: the shared guild faction or one of the 20 per-guild ones.</summary>
    public static bool IsGuildFaction(string? faction) => faction == FactionGuild || Array.IndexOf(GuildFactions, faction) >= 0;
}
