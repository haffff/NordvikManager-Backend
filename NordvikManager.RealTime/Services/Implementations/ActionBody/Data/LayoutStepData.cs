using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    public class LayoutStepData
    {
        [Options("Create", "Apply", "Default", "Delete")]
        [DefaultValue("Create")]
        [Description("Create a layout (an arrangement of panels); Apply one: everyone switches to it now; make one the Default players get on joining (or one player's own); or Delete one.")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Apply|Default|Delete")]
        [UIType("layoutid")]
        [Description("The layout. Pick one, or type its GUID / %variable%. Default with a PlayerId: leave empty to put the player back on the game's default.")]
        public string? LayoutId { get; set; }

        [ShowIf("Operation", "Default")]
        [UIType("playerid")]
        [Description("Only this player: the layout is their own, in place of the game's default. Empty: the game's default.")]
        public string? PlayerId { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("The layout's name, 1 to 100 characters.")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Create")]
        [Options("combat", "exploration", "roleplay", "custom")]
        [DefaultValue("combat")]
        [Description("A ready arrangement, or custom: give the Spec.")]
        public string? Preset { get; set; }

        [ShowIf("Operation", "Create")]
        [ShowIf("Preset", "custom")]
        [UIType("textarea")]
        [Description("The arrangement, as JSON. Each part is a panel name (\"chat\"), { \"panels\": [\"map\", \"dice\"], \"size\": 65 } (tabs) or { \"split\": \"columns\" | \"rows\", \"items\": [ ... ], \"size\": 30 }; size is a percentage of its parent. See the step reference.")]
        public string? Spec { get; set; }

        [ShowIf("Operation", "Create")]
        [UIType("battlemapid")]
        [Description("The battle map view its map panel shows. Empty: the one the player is looking at (or the game's first).")]
        public string? BattleMapId { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Players get this layout on joining.")]
        public bool MakeDefault { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Players may pick it in their Layouts panel.")]
        public bool Share { get; set; }

        [ShowIf("Operation", "Create")]
        [VariableOutput("value")]
        [Description("Variable for the new layout's id (e.g. to Apply it).")]
        public string? Output { get; set; }
    }
}
