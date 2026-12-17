using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Turn Order step: one map's turn order. Old AddToTurnOrder, RemoveFromTurnOrder,
    // SetInitiative, NextTurn, PreviousTurn, SortTurnOrder, ResetTurnOrder and GetTurnOrder steps
    // run as it (StepAliases); GetTurnOrder's Output is its Result.
    public class TurnOrderStepData
    {
        [Options("Add", "Remove", "Initiative", "Next", "Previous", "Sort", "Reset", "Get")]
        [DefaultValue("Add")]
        [Description("Add a token or a free entry; Remove an entry; set an entry's Initiative; pass the turn to the Next or Previous entry; " +
            "Sort by initiative, highest first; Reset to round 1 (or clear it); or Get the whole turn order into a variable.")]
        public string? Operation { get; set; }

        [UIType("mapid")]
        [Description("Map whose turn order it is, e.g. %Data.mapId% in a Turn Changed hook. Leave empty for the map the player is looking at (or the game's first battle map view).")]
        public string? MapId { get; set; }

        [ShowIf("Operation", "Remove|Initiative")]
        [Description("Id of the entry. Or leave empty and give ElementId.")]
        public string? EntryId { get; set; }

        [ShowIf("Operation", "Add|Remove|Initiative")]
        [Description("A token (element) on that map. Add: leave empty to add a free entry with just a Name. Remove, Initiative: the token whose entry it is.")]
        public string? ElementId { get; set; }

        [ShowIf("Operation", "Add")]
        [Description("Name shown in the turn order. For a token it defaults to the token's name.")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Add|Initiative")]
        [Description("Initiative (a number). Add: optional. Initiative: leave empty to clear it.")]
        public string? Initiative { get; set; }

        [ShowIf("Operation", "Add")]
        [Description("\"true\" to hide the entry from players (the GM still runs its turn).")]
        public string? Hidden { get; set; }

        [ShowIf("Operation", "Initiative")]
        [Description("\"true\" to sort the turn order afterwards (highest initiative first).")]
        public string? Sort { get; set; }

        [ShowIf("Operation", "Reset")]
        [Description("\"true\" to remove every entry; otherwise the entries stay and round 1 starts again with the first one.")]
        public string? Clear { get; set; }

        [ShowIf("Operation", "Add")]
        [VariableOutput("value")]
        [Description("Name of the variable where the new entry's id will be stored.")]
        public string? Output { get; set; }

        [ShowIf("Operation", "Get")]
        [VariableOutput("object", "mapId", "round", "currentEntryId", "entries")]
        [Description("Name of the variable for the turn order: { MapId, Round, CurrentEntryId, Entries: [{ Id, Name, Initiative, ElementId, Hidden }] }.")]
        public string? Result { get; set; }
    }
}
