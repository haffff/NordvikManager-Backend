using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    public class MoveElementStepData
    {
        [Description("GUID of the element (token, shape, ...) to move. E.g. %Data.id% in an Element hook.")]
        public string ElementId { get; set; }

        [Description("New horizontal position (canvas 'left') in pixels.")]
        public string X { get; set; }

        [Description("New vertical position (canvas 'top') in pixels.")]
        public string Y { get; set; }
    }

    // Every field but ElementId is optional: only those given change.
    public class UpdateElementStepData
    {
        [Description("GUID of the element (token, shape, text, ...) to change. E.g. %elementId% (right-click menu, map tool) or %target[0].id%.")]
        public string ElementId { get; set; }

        [Description("New horizontal position (canvas 'left') in pixels.")]
        public string? X { get; set; }

        [Description("New vertical position (canvas 'top') in pixels.")]
        public string? Y { get; set; }

        [Description("Rotation, in degrees (e.g. 90).")]
        public string? Angle { get; set; }

        [Description("Size factor: 1 as built, 2 twice as big, 0.5 half (above 0, at most 50).")]
        public string? Scale { get; set; }

        [Description("Fill colour, e.g. rgba(255,80,0,0.35); text: its colour.")]
        public string? Color { get; set; }

        [Description("New text, for a text element.")]
        public string? Text { get; set; }

        [Description("true: shown on the map; false: hidden.")]
        public string? Visible { get; set; }

        [Description("true: everyone may see it; false: only who has rights on it.")]
        public string? IsPublic { get; set; }

        [Description("map (background), grid or token, or a layer number.")]
        public string? Layer { get; set; }
    }

    public class DeleteElementStepData
    {
        [Description("GUID of the element to remove from its map.")]
        public string ElementId { get; set; }
    }

    public class ChangeMapStepData
    {
        [Description("GUID of the map to show.")]
        public string MapId { get; set; }

        [Description("GUID of the battle map view to switch. Leave empty for the view the player is looking at (or the game's first one).")]
        public string? BattleMapId { get; set; }
    }
}
