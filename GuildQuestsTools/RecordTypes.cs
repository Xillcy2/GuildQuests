using Meitou.Data.Fcs;

namespace GuildQuestsTools;

/// <summary>
/// The record types the tools name. 0.17.2-nightly.20261109 renamed FcsRecordType's members (SQUAD_TEMPLATE -> SquadTemplate, same numbers), so the
/// tools name them here, once per layout (MeitouMods/_dual/README.md); constants, so they work in patterns.
/// </summary>
static class RecordTypes
{
    /// <summary>COLOR_DATA (55 in both layouts; named by number because the classic name was never needed before 0.6.2).</summary>
    public const FcsRecordType COLOR_DATA = (FcsRecordType)55;
#if MEITOU_CLASSIC
    public const FcsRecordType AI_PACKAGE = FcsRecordType.AI_PACKAGE;
    public const FcsRecordType AI_TASK = FcsRecordType.AI_TASK;
    public const FcsRecordType BIOME_GROUP = FcsRecordType.BIOME_GROUP;
    public const FcsRecordType BUILDING = FcsRecordType.BUILDING;
    public const FcsRecordType CHARACTER = FcsRecordType.CHARACTER;
    public const FcsRecordType DIALOGUE = FcsRecordType.DIALOGUE;
    public const FcsRecordType DIALOGUE_LINE = FcsRecordType.DIALOGUE_LINE;
    public const FcsRecordType DIALOG_ACTION = FcsRecordType.DIALOG_ACTION;
    public const FcsRecordType FACTION = FcsRecordType.FACTION;
    public const FcsRecordType GAMESTATE_BUILDING = FcsRecordType.GAMESTATE_BUILDING;
    public const FcsRecordType INSTANCE_COLLECTION = FcsRecordType.INSTANCE_COLLECTION;
    public const FcsRecordType INVENTORY_ITEM_STATE = FcsRecordType.INVENTORY_ITEM_STATE;
    public const FcsRecordType INVENTORY_STATE = FcsRecordType.INVENTORY_STATE;
    public const FcsRecordType ITEM = FcsRecordType.ITEM;
    public const FcsRecordType ITEM_PLACEMENT_GROUP = FcsRecordType.ITEM_PLACEMENT_GROUP;
    public const FcsRecordType LIGHT = FcsRecordType.LIGHT;
    public const FcsRecordType RACE = FcsRecordType.RACE;
    public const FcsRecordType SQUAD_TEMPLATE = FcsRecordType.SQUAD_TEMPLATE;
    public const FcsRecordType TOWN = FcsRecordType.TOWN;
#else
    public const FcsRecordType AI_PACKAGE = FcsRecordType.AiPackage;
    public const FcsRecordType AI_TASK = FcsRecordType.AiTask;
    public const FcsRecordType BIOME_GROUP = FcsRecordType.BiomeGroup;
    public const FcsRecordType BUILDING = FcsRecordType.Building;
    public const FcsRecordType CHARACTER = FcsRecordType.Character;
    public const FcsRecordType DIALOGUE = FcsRecordType.Dialogue;
    public const FcsRecordType DIALOGUE_LINE = FcsRecordType.DialogueLine;
    public const FcsRecordType DIALOG_ACTION = FcsRecordType.DialogAction;
    public const FcsRecordType FACTION = FcsRecordType.Faction;
    public const FcsRecordType GAMESTATE_BUILDING = FcsRecordType.GamestateBuilding;
    public const FcsRecordType INSTANCE_COLLECTION = FcsRecordType.InstanceCollection;
    public const FcsRecordType INVENTORY_ITEM_STATE = FcsRecordType.InventoryItemState;
    public const FcsRecordType INVENTORY_STATE = FcsRecordType.InventoryState;
    public const FcsRecordType ITEM = FcsRecordType.Item;
    public const FcsRecordType ITEM_PLACEMENT_GROUP = FcsRecordType.ItemPlacementGroup;
    public const FcsRecordType LIGHT = FcsRecordType.Light;
    public const FcsRecordType RACE = FcsRecordType.Race;
    public const FcsRecordType SQUAD_TEMPLATE = FcsRecordType.SquadTemplate;
    public const FcsRecordType TOWN = FcsRecordType.Town;
#endif
}
