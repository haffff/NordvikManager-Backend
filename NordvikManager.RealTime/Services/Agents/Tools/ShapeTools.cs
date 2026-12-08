using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>
    /// Draws on a map as the Tools panel's Area and Text tools do: a rectangle, circle or polygon
    /// (an "area": see-through with a dashed outline, or "solid"), or a text. The elements are the
    /// fabric objects those tools save; the client enlivens them with fabric's defaults.
    /// </summary>
    public sealed class DrawShapeTool : IAgentTool
    {
        public const int MaxPoints = 100;
        public const double MaxSize = 100_000;

        private static readonly string[] Shapes = { "rect", "circle", "polygon", "text" };
        private static readonly Regex Hex = new("^#([0-9a-fA-F]{2})([0-9a-fA-F]{2})([0-9a-fA-F]{2})$", RegexOptions.CultureInvariant);
        private static readonly Regex Rgb = new(@"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(,\s*[\d.]+\s*)?\)$", RegexOptions.CultureInvariant);

        public string Name => "draw_shape";
        public bool ChangesGame => true;
        public string Description =>
            "Draws on a map, as the Tools panel's Area and Text tools do: a rectangle (left, top, width, height), a circle " +
            "(left/top is its centre, radius), a polygon (points in map pixels) or a text (left, top, text, fontSize). " +
            "Sizes are map pixels: one grid square is the map's gridSize. An area is see-through with a dashed outline " +
            "(style \"area\", the default) or filled in (\"solid\"). gmOnly hides it from players (who runs the game). " +
            "Returns its id: change or move it with update_element, remove it with delete_element.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("shape", "string", "rect, circle, polygon or text.", true),
                    ("left", "number", "x: the left edge (a circle: its centre).", false),
                    ("top", "number", "y: the top edge (a circle: its centre).", false),
                    ("width", "number", "A rectangle's width.", false),
                    ("height", "number", "A rectangle's height.", false),
                    ("radius", "number", "A circle's radius.", false),
                    ("text", "string", "A text's words.", false),
                    ("fontSize", "number", "A text's size (default 40).", false),
                    ("color", "string", "#rrggbb or rgb(r,g,b) (default red for areas, white for text).", false),
                    ("style", "string", "area (see-through, dashed outline; default) or solid.", false),
                    ("opacity", "number", "An area's fill, 0-1 (default 0.25).", false),
                    ("strokeWidth", "number", "The outline's width (default 3).", false),
                    ("angle", "number", "Rotation in degrees.", false),
                    ("layer", "string", "A layer's name or number (list_layers); default \"token\".", false),
                    ("gmOnly", "boolean", "Hidden from players (only who runs the game).", false),
                    ("mapId", "string", AgentMaps.MapIdDescription, false));
                schema["properties"]!.AsObject()["points"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = $"A polygon's corners, 3-{MaxPoints}, e.g. [{{\"x\":0,\"y\":0}},{{\"x\":200,\"y\":0}},{{\"x\":100,\"y\":150}}].",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject { ["x"] = new JsonObject { ["type"] = "number" }, ["y"] = new JsonObject { ["type"] = "number" } },
                    },
                };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var shape = AgentArgs.RequiredString(args, "shape").Trim().ToLowerInvariant();
            if (!Shapes.Contains(shape))
                throw new AgentToolException("\"shape\" is one of: " + string.Join(", ", Shapes) + ".");

            var obj = shape switch
            {
                "rect" => Rect(args),
                "circle" => Circle(args),
                "polygon" => Polygon(args),
                _ => Text(args),
            };
            if (AgentArgs.Number(args, "angle") is { } angle)
                obj["angle"] = angle;

            var mapId = await AgentMaps.ResolveAsync(context, args);
            var layer = AgentArgs.String(args, "layer") is { } layerName
                ? AgentLayers.Resolve(await AgentLayers.ReadAsync(context), layerName)
                : 100;
            obj["mapId"] = mapId;
            obj["layer"] = layer;

            var data = new JObject
            {
                ["object"] = obj.ToString(Newtonsoft.Json.Formatting.None),
                ["mapId"] = mapId,
                ["layer"] = layer,
            };
            if (AgentArgs.Bool(args, "gmOnly"))
                data["gmOnly"] = true;
            var processed = await context.RunCommandAsync(WebSocketCommandNames.ElementAdd, data);
            return AgentToolResult.Json(new { id = processed.Data?["id"]?.ToString(), mapId, shape, layer });
        }

        private static JObject Rect(JsonElement args)
        {
            var o = Area(args, "rect");
            o["left"] = Required(args, "left");
            o["top"] = Required(args, "top");
            o["width"] = Size(args, "width");
            o["height"] = Size(args, "height");
            return o;
        }

        private static JObject Circle(JsonElement args)
        {
            var o = Area(args, "circle");
            var radius = Size(args, "radius");
            // Saved as the Area tool saves one: top-left origin, around the centre.
            o["left"] = Required(args, "left") - radius;
            o["top"] = Required(args, "top") - radius;
            o["radius"] = radius;
            return o;
        }

        private static JObject Polygon(JsonElement args)
        {
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("points", out var given) || given.ValueKind != JsonValueKind.Array)
                throw new AgentToolException("A polygon needs \"points\": its corners, [{\"x\":..,\"y\":..}, ...].");
            var points = new JArray();
            foreach (var p in given.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object
                    || !p.TryGetProperty("x", out var x) || x.ValueKind != JsonValueKind.Number
                    || !p.TryGetProperty("y", out var y) || y.ValueKind != JsonValueKind.Number)
                    throw new AgentToolException("Each point is {\"x\": number, \"y\": number}.");
                points.Add(new JObject { ["x"] = x.GetDouble(), ["y"] = y.GetDouble() });
            }
            if (points.Count < 3 || points.Count > MaxPoints)
                throw new AgentToolException($"A polygon has 3-{MaxPoints} points.");
            // No left/top: fabric places it from its points.
            var o = Area(args, "polygon");
            o["points"] = points;
            return o;
        }

        private static JObject Text(JsonElement args)
        {
            var text = AgentArgs.String(args, "text");
            if (string.IsNullOrWhiteSpace(text))
                throw new AgentToolException("A text needs \"text\".");
            if (text.Length > 2000)
                throw new AgentToolException("\"text\" is at most 2000 characters.");
            var fontSize = AgentArgs.Number(args, "fontSize") ?? 40;
            if (fontSize <= 0 || fontSize > 2000)
                throw new AgentToolException("\"fontSize\" is above 0 and at most 2000.");
            // As the Text tool makes one: the colour, with a thin black outline.
            return new JObject
            {
                ["type"] = "i-text",
                ["left"] = Required(args, "left"),
                ["top"] = Required(args, "top"),
                ["text"] = text,
                ["fontSize"] = fontSize,
                ["fill"] = Color(args, "rgba(255,255,255,1)", 1),
                ["stroke"] = "rgba(0,0,0,1)",
                ["strokeWidth"] = 1,
            };
        }

        // The Area tool's styles (the frontend's areaStyle).
        private static JObject Area(JsonElement args, string type)
        {
            var style = (AgentArgs.String(args, "style") ?? "area").Trim().ToLowerInvariant();
            if (style is not ("area" or "solid"))
                throw new AgentToolException("\"style\" is area or solid.");
            var strokeWidth = AgentArgs.Number(args, "strokeWidth") ?? 3;
            if (strokeWidth < 0 || strokeWidth > 100)
                throw new AgentToolException("\"strokeWidth\" is 0-100.");
            var opacity = Math.Clamp(AgentArgs.Number(args, "opacity") ?? 0.25, 0, 1);
            var o = new JObject { ["type"] = type, ["strokeWidth"] = strokeWidth, ["strokeUniform"] = true };
            if (style == "solid")
            {
                o["fill"] = Color(args, "rgba(220,60,60,1)", 1);
                o["stroke"] = "rgba(0,0,0,1)";
                o["strokeDashArray"] = null;
            }
            else
            {
                o["fill"] = Color(args, "rgba(220,60,60,1)", opacity);
                o["stroke"] = Color(args, "rgba(220,60,60,1)", 1);
                o["strokeDashArray"] = new JArray(12, 8);
            }
            return o;
        }

        private static string Color(JsonElement args, string fallback, double alpha)
        {
            var given = AgentArgs.String(args, "color")?.Trim();
            if (string.IsNullOrEmpty(given))
                given = fallback;
            int r, g, b;
            if (Hex.Match(given) is { Success: true } hex)
                (r, g, b) = (Convert.ToInt32(hex.Groups[1].Value, 16), Convert.ToInt32(hex.Groups[2].Value, 16), Convert.ToInt32(hex.Groups[3].Value, 16));
            else if (Rgb.Match(given) is { Success: true } rgb)
                (r, g, b) = (int.Parse(rgb.Groups[1].Value), int.Parse(rgb.Groups[2].Value), int.Parse(rgb.Groups[3].Value));
            else
                throw new AgentToolException("\"color\" is #rrggbb or rgb(r,g,b).");
            if (r > 255 || g > 255 || b > 255)
                throw new AgentToolException("\"color\": each part is 0-255.");
            return $"rgba({r},{g},{b},{alpha.ToString(CultureInfo.InvariantCulture)})";
        }

        private static double Required(JsonElement args, string name) =>
            AgentArgs.Number(args, name) ?? throw new AgentToolException($"This shape needs \"{name}\".");

        private static double Size(JsonElement args, string name)
        {
            var value = Required(args, name);
            if (value <= 0 || value > MaxSize)
                throw new AgentToolException($"\"{name}\" is above 0 and at most {MaxSize}.");
            return value;
        }
    }
}
