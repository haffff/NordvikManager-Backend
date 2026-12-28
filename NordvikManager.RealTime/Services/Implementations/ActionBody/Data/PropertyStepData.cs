using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Property step. Old SetProperty, SetProperties, GetPropertyValue and DeleteProperty steps run as it (StepAliases).
    public class PropertyStepData
    {
        [Options("Set", "SetMany", "Change", "Get", "Delete")]
        [DefaultValue("Set")]
        [Description("Set a property (made if missing); SetMany: several at once; Change a number by an amount, e.g. damage or healing; Get its value into a variable; or Delete it.")]
        public string? Operation { get; set; }

        [UIType("propertyowner")]
        [Description("Whose property: empty for the entity in ParentId; tokenCard for the card of the token in ParentId; map for the map in ParentId (empty: the one the player is looking at); game for the game.")]
        public string? Of { get; set; }

        [Description("GUID of the token, card, map or game whose property it is. Supports %variable% substitution (e.g. %target.id%, %newCardId%, %q:card[My card].id%).")]
        public string? ParentId { get; set; }

        [ShowIf("Operation", "Set|Change|Get|Delete")]
        [Description("Name of the property, e.g. hp.")]
        public string? PropertyName { get; set; }

        [ShowIf("Operation", "Set")]
        [Description("Value to store. Supports %variable% substitution.")]
        public string? PropertyValue { get; set; }

        [ShowIf("Operation", "Set")]
        [Description("Store it as a protected property, e.g. an API key a settings view saves for Send Request's bearer token: no player, card or later step can read it back. A protected property stays protected.")]
        public bool Protected { get; set; }

        [ShowIf("Operation", "SetMany")]
        [Description("One property per line as 'propertyName=value', e.g. 'item_name=%name%'. Values support %variable%, %variable.field% and %q:% tokens; " +
            "they are substituted after the lines are split, so a value may safely contain line breaks or '='.")]
        [UIType("textarea")]
        public string? Properties { get; set; }

        [ShowIf("Operation", "Change")]
        [Description("How much to add; negative to take away, e.g. 5, -5 or -%damage%.")]
        public string? Amount { get; set; }

        [ShowIf("Operation", "Change")]
        [Description("Taking away stops here: a number (0 for HP), or the name of another property of the same owner. A value already lower stays. Empty: no limit.")]
        public string? Min { get; set; }

        [ShowIf("Operation", "Change")]
        [Description("Adding stops here: a number, or the name of another property of the same owner, e.g. hp_max. A value already higher stays. Empty: no limit.")]
        public string? Max { get; set; }

        [ShowIf("Operation", "Get|Change")]
        [VariableOutput("value")]
        [Description("Variable for the value. Get: the property's value. Change: the new value (optional).")]
        public string? Output { get; set; }

        [ShowIf("Operation", "Get|Change")]
        [Description("When the property doesn't exist: Get stores this in Output; Change starts from it (empty: Change is an error). Not substituted like other fields.")]
        public string? DefaultValue { get; set; }
    }
}
