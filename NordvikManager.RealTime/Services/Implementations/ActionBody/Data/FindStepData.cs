using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    public class FindStepData
    {
        [UIType("findkind")]
        [Description("What to find: tokens, elements, cards, maps, battleMaps, players, actions, layouts, playlists or materials.")]
        public string? What { get; set; }

        [Description("Only the one with this id.")]
        public string? Id { get; set; }

        [Description("Only those with this name.")]
        public string? Name { get; set; }

        [Description("Only those whose name has this in it, e.g. 'tavern' (case ignored).")]
        public string? NameContains { get; set; }

        [ShowIf("What", "playlists")]
        [Options("music", "soundboard", "any")]
        [DefaultValue("music")]
        [Description("Playlists: music (default), soundboard or any.")]
        public string? Kind { get; set; }

        [ShowIf("What", "playlists")]
        [Options("any", "active", "playing", "paused", "stopped")]
        [DefaultValue("any")]
        [Description("Music playlists: only those active now (playing or paused), playing, paused or stopped. Several can play at once.")]
        public string? State { get; set; }

        [ShowIf("What", "materials")]
        [Description("Materials: only the one with this key.")]
        public string? Key { get; set; }

        [ShowIf("What", "materials")]
        [Options("any", "image", "audio", "video", "json", "text", "other")]
        [DefaultValue("any")]
        [Description("Materials: only this type of file.")]
        public string? Type { get; set; }

        [ShowIf("What", "tokens|elements|cards|maps")]
        [Description("Only those that have a property with this name (cards, maps, tokens, elements), e.g. 'hostile'.")]
        public string? Property { get; set; }

        [ShowIf("What", "tokens|elements")]
        [UIType("mapid")]
        [Description("Tokens and elements: the map to look on. Empty: the map the player is looking at.")]
        public string? MapId { get; set; }

        [ShowIf("What", "tokens|elements")]
        [Description("Tokens and elements: look on every map of the game.")]
        public bool AllMaps { get; set; }

        [ShowIf("What", "tokens|elements")]
        [Description("Tokens: only those linked to a card.")]
        public bool WithCard { get; set; }

        [ShowIf("What", "tokens|elements")]
        [Description("Tokens and elements: only those in an area at this point ({x, y}, e.g. %point%) or token (its id, or %target%): " +
            "its centre (circle, rect) or start (line, cone)…")]
        public string? Near { get; set; }

        [ShowIf("What", "tokens|elements")]
        [UIType("areashape")]
        [DefaultValue("circle")]
        [Description("…of this shape: circle (default), rect, line or cone. A token counts when it touches the area.")]
        public string? Shape { get; set; }

        [ShowIf("What", "tokens|elements")]
        [ShowIf("Shape", "circle|line|cone")]
        [Description("Circle: its radius, in squares; line, cone: its length.")]
        public string? Radius { get; set; }

        [ShowIf("What", "tokens|elements")]
        [ShowIf("Shape", "rect|line")]
        [Description("Rect: its width, in squares; line: its width (default 1).")]
        public string? Width { get; set; }

        [ShowIf("What", "tokens|elements")]
        [ShowIf("Shape", "rect")]
        [Description("Rect: its height, in squares.")]
        public string? Height { get; set; }

        [ShowIf("What", "tokens|elements")]
        [ShowIf("Shape", "cone")]
        [Description("Cone: how wide it spreads, in degrees (default 53).")]
        public string? Angle { get; set; }

        [ShowIf("What", "tokens|elements")]
        [ShowIf("Shape", "line|cone")]
        [Description("Line, cone: the point or token it points at, e.g. %point%.")]
        public string? Toward { get; set; }

        [ShowIf("What", "cards")]
        [Description("Cards: include templates too.")]
        public bool IncludeTemplates { get; set; }

        [Description("Give only the first one found (or nothing), instead of a list.")]
        public bool First { get; set; }

        [VariableOutput("list", FieldsBy = nameof(What), FieldsFrom = typeof(NordvikManager.Application.Commands.Actions.Find.FindShapes), SingleWhen = nameof(First))]
        [Description("Variable to store the result in.")]
        public string? Output { get; set; }
    }
}
