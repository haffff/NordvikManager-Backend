using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Property List step. Old AddPropertyListItem, UpdatePropertyListItem and RemovePropertyListItem steps run as it (StepAliases).
    public class PropertyListStepData
    {
        [Options("Add", "Update", "Remove")]
        [DefaultValue("Add")]
        [Description("Add a row at the end of the list, Update some fields of a row, or Remove a row.")]
        public string? Operation { get; set; }

        [UIType("propertyowner")]
        [Description("Whose property: empty for the entity in ParentId; tokenCard for the card of the token in ParentId; map for the map in ParentId (empty: the one the player is looking at); game for the game.")]
        public string? Of { get; set; }

        [Description("GUID of the entity that owns the list property. Supports %variable% substitution.")]
        public string? ParentId { get; set; }

        [Description("Name of the list-typed property (must already exist: create it first with a Property step, Value \"[]\").")]
        public string? PropertyName { get; set; }

        [ShowIf("Operation", "Update|Remove")]
        [Description("Id of the row. Supports %variable% substitution.")]
        public string? ItemId { get; set; }

        [ShowIf("Operation", "Add|Update")]
        [UIType("textarea")]
        [Description("The row's fields as a JSON object, e.g. {\"name\":\"Hunt\",\"value\":\"2\"}. Update: only the supplied keys change. Supports %variable% substitution.")]
        public string? Fields { get; set; }

        [ShowIf("Operation", "Add")]
        [VariableOutput("value")]
        [Description("Optional: variable for the new row's id.")]
        public string? Output { get; set; }
    }
}
