using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    public class MapStepData
    {
        [Options("Create", "Update", "Delete", "Show")]
        [DefaultValue("Create")]
        [Description("Create a map; Update one (only the fields given change); Delete one; or Show one: a battle map view switches to it for everyone.")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Update|Delete|Show")]
        [UIType("mapid")]
        [Description("GUID of the map, e.g. %mapId% (right-click menus of the Maps panel). Update: leave empty for the map the player looks at.")]
        public string? MapId { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("The map's name, 1 to 100 characters.")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Create")]
        [UIType("resourceid")]
        [Description("An image material to be the map's background, e.g. %resourceId% (the Materials panel's right-click menu). The map takes its size unless Width or Height is given.")]
        public string? ImageId { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("Width in map pixels, 100 to 20000. With an image and no Height, the height follows the image's proportions.")]
        public string? Width { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("Height in map pixels, 100 to 20000. With an image and no Width, the width follows the image's proportions.")]
        public string? Height { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("One grid square, in map pixels (5 to 1000), e.g. 50.")]
        public string? GridSize { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("true: the grid shows; false: it doesn't.")]
        public string? GridVisible { get; set; }

        [ShowIf("Operation", "Create|Update")]
        [Description("The grid's colour, e.g. #000000.")]
        public string? GridColor { get; set; }

        [ShowIf("Operation", "Create")]
        [Description("Folder of the Maps panel to put the map in, e.g. \"Chapter 1/Towns\". Found by name, ignoring case, and made where missing. Leave empty for the top level.")]
        public string? Folder { get; set; }

        [ShowIf("Operation", "Show")]
        [UIType("battlemapid")]
        [Description("GUID of the battle map view to switch. Leave empty for the view the player is looking at (or the game's first one).")]
        public string? BattleMapId { get; set; }

        [ShowIf("Operation", "Create")]
        [VariableOutput("value")]
        [Description("Name of the variable where the new map's id will be stored.")]
        public string? Output { get; set; }
    }

    public class BattleMapViewStepData
    {
        [Options("Create", "Rename", "Delete")]
        [DefaultValue("Create")]
        [Description("Create a battle map view (a Battlemap panel in layouts, showing one map at a time; most games need one); Rename one; or Delete one.")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Rename|Delete")]
        [UIType("battlemapid")]
        [Description("GUID of the view, e.g. %battleMapId% (View → Battle Maps right-click menu). Rename: leave empty for the view the player is looking at.")]
        public string? BattleMapId { get; set; }

        [ShowIf("Operation", "Create|Rename")]
        [Description("The view's name, 1 to 100 characters.")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Create")]
        [UIType("mapid")]
        [Description("GUID of the map the view shows first. Leave empty for the map the player looks at.")]
        public string? MapId { get; set; }

        [ShowIf("Operation", "Create")]
        [VariableOutput("value")]
        [Description("Name of the variable where the new view's id will be stored.")]
        public string? Output { get; set; }
    }
}
