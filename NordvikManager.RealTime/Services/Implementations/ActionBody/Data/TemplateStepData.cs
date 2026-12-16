using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    public class TemplateStepData
    {
        [Options("Create", "Update", "Delete", "Apply")]
        [DefaultValue("Create")]
        [Description("Create a card template; Update one (only the fields given change); Delete one (cards made from it stay); " +
            "or Apply one to a card: switch the card to it, or update the card from its own, as the card's Template tab does.")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Update|Delete|Apply")]
        [Description("GUID of the template, e.g. %q:card[Template Name].id%. Apply: leave empty to update the card from its own template.")]
        public string? TemplateId { get; set; }

        [ShowIf("Operation", "Apply")]
        [Description("GUID of the card. It takes the template's page and token; its own values stay.")]
        public string? CardId { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("The template's name, 1 to 200 characters.")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("What it's for.")]
        public string? Description { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [UIType("resourceid")]
        [Description("The HTML material (its id or key) that shows cards made from it.")]
        public string? Page { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Folder of the Templates panel to put it in, e.g. \"Monsters/Undead\". Found by name, ignoring case, and made where missing. Empty: the top level.")]
        public string? Folder { get; set; }

        [ShowIf("Operation", "Create")]
        [VariableOutput("value")]
        [Description("Variable for the new template's id (e.g. to set its starting values with Set Properties).")]
        public string? Output { get; set; }
    }
}
