using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;

namespace NordvikManager.Services.Agents.TokenFiles
{
    /// <summary>
    /// Token files (the JSON a token is built from: its picture, the parts drawn around it, its
    /// quick-edit fields and status icons) for AIs: the schema they're checked against, a copy of
    /// NordvikManager-Addons schemas/token.json (the token editor checks with the same one), and
    /// the guide <c>get_token_format</c> gives the model.
    /// </summary>
    public static class TokenFileFormat
    {
        public const string SchemaResourceName = "NordvikManager.TokenFiles.token.schema.json";

        /// <summary>At most this many problems are reported: the first ones are what to fix first.</summary>
        public const int MaxProblems = 15;

        private static readonly Lazy<string> schemaText = new(() =>
        {
            using var stream = typeof(TokenFileFormat).Assembly.GetManifestResourceStream(SchemaResourceName)
                ?? throw new InvalidOperationException($"The token schema ({SchemaResourceName}) isn't embedded.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });

        private static readonly Lazy<JsonNode> schemaNode = new(() => JsonNode.Parse(SchemaText)!);

        // Built once (JsonSchema.Net 8 builds a schema ahead and evaluates it many times), as
        // draft 7, which the file declares and the token editor's Ajv checks.
        private static readonly Lazy<JsonSchema> schema = new(() =>
            JsonSchema.FromText(SchemaText, new BuildOptions { Dialect = Dialect.Draft07 }));

        /// <summary>The schema as text, for the model to read.</summary>
        public static string SchemaText => schemaText.Value;

        /// <summary>The schema as JSON.</summary>
        public static JsonNode Schema => schemaNode.Value.DeepClone();

        /// <summary>What's wrong with a token file ("/path: problem"), empty when it's fine.</summary>
        public static IReadOnlyList<string> Check(JsonNode? token)
        {
            if (token is not JsonObject)
                return new[] { "/: a token file is a JSON object, e.g. { \"name\": \"...\", \"object\": { ... } }." };

            var results = schema.Value.Evaluate(JsonSerializer.SerializeToElement(token), new EvaluationOptions
            {
                OutputFormat = OutputFormat.List,
            });
            if (results.IsValid)
                return Array.Empty<string>();

            var details = (results.Details ?? new List<EvaluationResults>()).Prepend(results).ToList();
            var failed = details.Where(d => !d.IsValid).Select(d => d.EvaluationPath.ToString()).ToHashSet();
            var problems = new List<string>();
            void Add(EvaluationResults detail, string problem)
            {
                var where = detail.InstanceLocation.ToString();
                var line = $"{(string.IsNullOrEmpty(where) ? "/" : where)}: {problem}";
                if (!problems.Contains(line))
                    problems.Add(line);
            }

            foreach (var detail in details)
            {
                var path = detail.EvaluationPath.ToString();
                // A removed field ("not": {}): the library reports the "not" subschema as matching,
                // under a failing parent, with no message. Say so, in the schema's own words.
                if (detail.IsValid && path.EndsWith("/not", StringComparison.Ordinal) && failed.Contains(path[..^4]))
                {
                    var description = (SchemaAt(path[..^4]) as JsonObject)?["description"]?.GetValue<string>();
                    Add(detail, description != null ? $"not allowed. {description}" : "not allowed here.");
                    continue;
                }
                if (detail.IsValid || detail.Errors == null)
                    continue;
                foreach (var error in detail.Errors)
                    Add(detail, Explain(path, error.Key, error.Value));
            }
            // oneOf (a rule's arguments) reports every branch it tried: those say what's missing,
            // the summary ("matched 0 of 4") says less, so it goes last.
            problems = problems.OrderBy(p => p.Contains("subschema", StringComparison.OrdinalIgnoreCase) ? 1 : 0).ToList();
            if (problems.Count == 0)
                problems.Add("/: doesn't match the token schema.");
            if (problems.Count > MaxProblems)
                problems = problems.Take(MaxProblems).Append($"... and {problems.Count - MaxProblems} more.").ToList();
            return problems;
        }

        private static readonly Regex OneOfBranch = new(@"/oneOf/\d+/\$ref$", RegexOptions.CultureInvariant);

        // The library's message, made clearer where it says too little.
        private static string Explain(string evaluationPath, string keyword, string message)
        {
            // An unknown field where only some are allowed (additionalProperties: false).
            const string additional = "/additionalProperties";
            if (keyword.Length == 0 && evaluationPath.EndsWith(additional, StringComparison.Ordinal))
            {
                var allowed = (SchemaAt(evaluationPath[..^additional.Length]) as JsonObject)?["properties"] as JsonObject;
                return allowed == null
                    ? "isn't a field here."
                    : $"isn't a field here; allowed: {string.Join(", ", allowed.Select(p => p.Key))}.";
            }
            // One branch of a oneOf (a rule's arguments: FromTo, Math, Enum, FromToEnum): name it.
            if (OneOfBranch.IsMatch(evaluationPath)
                && SchemaAt(evaluationPath[..^"/$ref".Length]) is JsonObject alternative
                && alternative["$ref"]?.GetValue<string>() is { } reference)
                return $"(if it's {reference.Split('/')[^1]}) {message}";
            return message;
        }

        // The schema node an evaluation path leads to, following $refs as the path does.
        private static JsonNode? SchemaAt(string evaluationPath)
        {
            JsonNode? node = schemaNode.Value;
            foreach (var raw in evaluationPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (node == null)
                    return null;
                var segment = raw.Replace("~1", "/").Replace("~0", "~");
                if (segment == "$ref" && node is JsonObject withRef && withRef["$ref"]?.GetValue<string>() is { } reference)
                {
                    node = Resolve(reference);
                    continue;
                }
                node = node switch
                {
                    JsonObject obj => obj[segment],
                    JsonArray array when int.TryParse(segment, out var index) && index < array.Count => array[index],
                    _ => null,
                };
            }
            return node;
        }

        private static JsonNode? Resolve(string reference)
        {
            if (!reference.StartsWith("#/", StringComparison.Ordinal))
                return null;
            JsonNode? node = schemaNode.Value;
            foreach (var part in reference[2..].Split('/'))
                node = (node as JsonObject)?[part.Replace("~1", "/").Replace("~0", "~")];
            return node;
        }

        /// <summary>For the model: how token files work, before the schema's details.</summary>
        public const string Guide = """
# Token files

A token file is a JSON material that says how a token is drawn on a battle map: the picture,
the parts drawn around it (bars, labels, status icons, rings), the fields in its quick-edit
panel and the status icons a player can toggle. Tokens are built from it when placed; tokens
already on a map keep what they were built from.

## How a token file is used
- A card's token: set the card's "token" property to the file's key or id (set_property),
  then place it with create_token { cardId }. The card also gives the token its picture
  ("tokenImage", a material id), name ("character_name", else the card's name) and size
  ("drop_token_size", in squares).
- A token without a card: create_token { token: "<key or id>", image: "<picture material>" }.

## Start from a real one
Most games have the Basics addon's generic token: read_material { key: "basics_token_generic.json" }
(two bars, status icons, quick-edit fields, all stored on the token itself). list_materials
{ kind: "json" } lists the game's other token files. Copy their patterns rather than inventing.

## The shape
{
  "name": "goblin",                       required: the token's name
  "size": 1,                              squares, for a token placed without a card
  "object": { "type": "image" },          required: the picture (Fabric.js properties). Don't set "src":
                                          it comes from "tokenImage". Round tokens need a round picture.
  "tokenData": { "propDeps": [...] },     bindings on the picture itself (e.g. opacity from a property)
  "additions": [ ...parts... ],           everything drawn around the token
  "editableProps": [ ...fields... ],      the quick-edit panel (the gear next to a selected token)
  "assignableIcons": [ ...icons... ]      the icon picker (right-click → icons)
}

## Parts ("additions")
Each part is a Fabric.js object with a unique "name" and a "type": "rect", "circle", "text",
"i-text", "path", "group"...; "svg" (with "svgString" or "src"); or "reactIcon" (with
"iconPack", e.g. "gi"/"fa"/"md", and "iconName", the exact export, e.g. "GiPoisonBottle").
Its "tokenData" places and drives it:
- "anchor": where on the token it sits: left-top (default), top, right-top, left, center, right,
  left-bottom, bottom, right-bottom; then "offsetX"/"offsetY" in pixels. With "originX": "center"
  a part anchored at "top"/"bottom" is centred. "fitToToken": scale to the token's width (a ring).
  Parts anchored "right-top" (or with "stack": true) line up side by side: status icons.
- "maskGroup" + "label": a switch the GM uses to show, make GM-only or hide every part in the
  group (e.g. a bar's background and fill share "bar1"). Letters, digits, "_" and "-" only.
- "showOnTokenControl": shown only while the token is selected.
- "propDeps": bindings, below.
- "actions": { onClick | onDblClick | onHover | onHoverEnd | onRightClick | onMouseDown:
  { "Action": "<prefix>/<action name>", "Args": {} } } runs a game action (cardId and tokenId are added).

## Bindings ("propDeps")
Each sets one Fabric property of the part from game properties, whenever they change:
{ "expression": "...", "objectProperty": "width", "type": "number", "source": "card" }
- "objectProperty": "width", "fill", "text", "opacity", "visible", "src"... With "visible" the part
  starts hidden and shows only when the value is true: status icons.
- "type": "string" | "number" | "bool": how the result is read.
- "source": where %properties% are read: "card" (the token's card), "element" (the token itself,
  each placed token its own values), "map" or "game". A token without a card uses "element" only.
- "expression": "%hp%" (a property), or a rule:
  FromTo(%hp%, 0, %maxHp%, 0, 100)  scales hp from 0..maxHp to 0..100 (a bar's width);
  FromToEnum(%hp%, 0, %maxHp%, 0, 100, <default>, [{"min":0,"max":25,"enumValue":"red"}, ...])
  picks a value by range (a bar's colour); Enum(%status%, {"alive":"green","dead":"red"}, <default>).
  Or, without an expression: "dtoProperty": "status_poisoned" (one property as it is).

## Quick-edit fields and icons
- "editableProps": { "name", "dtoProperty", "label", "source", "group"?, "type"? } — type omitted:
  text; "boolean": a checkbox; "image": a material picker (use "tokenImage" with source "element"
  to let players change a card-less token's picture). Same "group": one row (a bar's value and max).
- "assignableIcons": { "id", "label", "iconPack", "iconName", "dtoProperty", "source" } — picking
  one sets the boolean property; to show it, add a part whose propDep sets "visible" from the
  same dtoProperty and source.

## Working
1. Write the file; check it with save_token_file { content, checkOnly: true } and fix every problem.
2. Save it (save_token_file), set a card's "token" property to the key it returns, and place a
   token to try it. You can't see the result: say what you made, and that a GM can open it in
   the token editor (Edit in token editor, on the material) to see it drawn and adjust it.
3. A token file an addon installed is replaced when the addon updates: make a new file instead.
""";
    }
}
