using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Card step. Old CreateCard and DeleteCard steps run as it (StepAliases).
    public class CardStepData
    {
        [Options("Create", "Delete")]
        [DefaultValue("Create")]
        [Description("Create a card (from a template, if you like), or Delete one with its properties. Properties have their own steps (Set Property, ...).")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Delete")]
        [Description("GUID of the card to delete (with its properties).")]
        public string? CardId { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Display name for the new card.")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Id of the template card to create from (e.g. resolved via %q:card[Template Name].id%). Determines the card's bundle (MainResource/AdditionalResources) and seeds its initial properties.")]
        public string? TemplateId { get; set; }

        [ShowIf("Operation", "Create")]
        [UIType("playerid")]
        [Description("Player to grant Edit permission on the new card. Pick one, or type an ID / %variable%. Leave empty to skip.")]
        public string? Owner { get; set; }

        [ShowIf("Operation", "Create")]
        [VariableOutput("value")]
        [Description("Name of the variable where the new card's id will be stored.")]
        public string? Output { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("If true, the new card is created as a reusable Template (IsTemplate=true) instead of a regular Instance — e.g. for an addon that imports/generates a new card blueprint at runtime. Defaults to false (a normal instance).")]
        public bool IsTemplate { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Key for the new card, e.g. \"myaddon_goblin\" for a template an addon makes at runtime: cards made from a template remember its key, so they find it again in another game or after it is re-created. If the key is taken in this game, \"_2\", \"_3\", ... is added. Only actions that may edit the game set it. Leave empty for none.")]
        public string? Key { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Folder of the Cards panel (or Templates, for a template) to put the new card in, e.g. \"Lore/Trilium\". Folders are found by name, ignoring case, and made where missing. Leave empty for the top level.")]
        public string? Folder { get; set; }
    }
}
