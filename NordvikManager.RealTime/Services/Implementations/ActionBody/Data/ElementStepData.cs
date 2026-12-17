using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Element step. Old AddElement, UpdateElement, MoveElement and DeleteElement steps run as it
    // (StepAliases); UpdateElement's Angle (a rotation) is its Rotation, because Angle is a cone's spread.
    public class ElementStepData
    {
        [Options("Add", "Update", "Move", "Delete")]
        [DefaultValue("Add")]
        [Description("Add a shape or text to a map; Update an element (only the fields given change); Move one, which players see glide like a drag; or Delete one.")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Update|Move|Delete")]
        [Description("GUID of the element (token, shape, text, ...). E.g. %elementId% (right-click menu, map tool), %target[0].id% or %Data.id% in an Element hook.")]
        public string? ElementId { get; set; }

        [ShowIf("Operation", "Add")]
        [Options("circle", "rect", "line", "cone", "text", "image", "custom")]
        [DefaultValue("circle")]
        [Description("circle (default), rect, line, cone, text; image: a picture from the materials (not a token); or custom: a fabric.js object you write.")]
        public string? Shape { get; set; }

        [ShowIf("Operation", "Add")]
        [ShowIf("Shape", "custom")]
        [UIType("textarea")]
        [Description("Custom: a fabric.js object as JSON, e.g. { \"type\": \"ellipse\", \"rx\": 80, \"ry\": 40, \"fill\": \"#3366ff88\" }. " +
            "Positions are map pixels; with At, it's placed there (its left / top). %% is a percent sign: write a token's own %hp% as %%hp%%.")]
        public string? Object { get; set; }

        [ShowIf("Operation", "Add")]
        [ShowIf("Shape", "image")]
        [UIType("resourceid")]
        [Description("Image: the picture, an image material. Pick one, or type its GUID / %variable% (e.g. %resourceId% from the Materials panel's right-click menu).")]
        public string? ImageId { get; set; }

        [ShowIf("Operation", "Add")]
        [Description("Where: a point ({x, y}, e.g. %point%) or a token (its id, or %target%). The centre of a circle, rect or text; " +
            "where a line or cone starts; image: placed around it, its corner on the grid (a 1x1 image fills the square it is in). Custom: optional.")]
        public string? At { get; set; }

        [ShowIf("Operation", "Add")]
        [ShowIf("Shape", "line|cone")]
        [Description("Line, cone: the point or token it points at.")]
        public string? Toward { get; set; }

        [ShowIf("Operation", "Add")]
        [ShowIf("Shape", "circle|line|cone")]
        [Description("Circle: its radius, in squares (e.g. 4 for a 20 ft Fireball on a 5 ft grid); line, cone: its length.")]
        public string? Radius { get; set; }

        [ShowIf("Operation", "Add")]
        [ShowIf("Shape", "rect|line|image")]
        [Description("Rect: its width, in squares; line: its width (default 1); image: its width in squares (empty: from Height, or the image's own size).")]
        public string? Width { get; set; }

        [ShowIf("Operation", "Add")]
        [ShowIf("Shape", "rect|image")]
        [Description("Rect: its height, in squares; image: its height in squares (empty: from Width, or the image's own size).")]
        public string? Height { get; set; }

        [ShowIf("Operation", "Add")]
        [ShowIf("Shape", "cone")]
        [Description("Cone: how wide it spreads, in degrees (default 53).")]
        public string? Angle { get; set; }

        [ShowIf("Operation", "Update|Move")]
        [Description("New horizontal position (canvas 'left') in pixels.")]
        public string? X { get; set; }

        [ShowIf("Operation", "Update|Move")]
        [Description("New vertical position (canvas 'top') in pixels.")]
        public string? Y { get; set; }

        [ShowIf("Operation", "Update")]
        [Description("Rotation, in degrees (e.g. 90).")]
        public string? Rotation { get; set; }

        [ShowIf("Operation", "Update")]
        [Description("Size factor: 1 as built, 2 twice as big, 0.5 half (above 0, at most 50).")]
        public string? Scale { get; set; }

        [ShowIf("Operation", "Add|Update")]
        [Description("Fill colour, e.g. rgba(255,80,0,0.35); text: its colour. Add, empty: the colour of the player whose action it is.")]
        public string? Color { get; set; }

        [ShowIf("Operation", "Add|Update")]
        [Description("Text to show: Add, a text shape; Update, a text element's new text.")]
        public string? Text { get; set; }

        [ShowIf("Operation", "Update")]
        [Description("true: shown on the map; false: hidden.")]
        public string? Visible { get; set; }

        [ShowIf("Operation", "Update")]
        [Description("true: everyone may see it; false: only who has rights on it.")]
        public string? IsPublic { get; set; }

        [ShowIf("Operation", "Add|Update")]
        [Description("map (background), grid or token, or a layer number. Add, empty: the map layer, under tokens.")]
        public string? Layer { get; set; }

        [ShowIf("Operation", "Add")]
        [UIType("mapid")]
        [Description("The map to add it to. Empty: the map the player is looking at.")]
        public string? MapId { get; set; }

        [ShowIf("Operation", "Add")]
        [VariableOutput("value")]
        [Description("Variable for the new element's id (e.g. to delete it later).")]
        public string? Output { get; set; }
    }
}
