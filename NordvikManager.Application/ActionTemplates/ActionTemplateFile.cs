using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Enums;
using System.Text.Json;
using System.Text.RegularExpressions;
using NordvikManager.Application.Exceptions;

namespace NordvikManager.Application.ActionTemplates
{
    /// <summary>
    /// An action template's JSON: the one format of the built-in templates, an addon's
    /// ActionTemplates/ files and the files GMs import. Described by NordvikManager-Addons'
    /// schemas/action-template.json and the docs' addon-guide/actions/templates.md: change all three together.
    /// </summary>
    public static class ActionTemplateFile
    {
        public const int MaxContentLength = 500_000;

        /// <summary>Categories of the template browser.</summary>
        public static readonly IReadOnlyList<string> Categories = new[] { "combat", "dice", "maps", "characters", "sound", "session", "other" };

        /// <summary>
        /// Ways to start an action: the map's right-click menu on empty space and on a token, a
        /// card's menu, a toolbar button, a chat command, a hook ("event"), or only by name.
        /// </summary>
        public static readonly IReadOnlyList<string> Starts = new[] { "mapMenu", "tokenMenu", "cardMenu", "toolbar", "chatCommand", "event", "manual" };

        private static readonly Regex KeyPattern = new("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.Compiled);

        /// <summary>One template. Throws <see cref="WrongArgumentsException"/> with a sentence saying what's wrong.</summary>
        public static ActionTemplateModel Parse(string json)
        {
            using var document = Open(json);
            return Read(document.RootElement);
        }

        /// <summary>One template, or a list of them.</summary>
        public static List<ActionTemplateModel> ParseMany(string json)
        {
            using var document = Open(json);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().Select(Read).ToList() : new() { Read(root) };
        }

        private static JsonDocument Open(string json)
        {
            try
            {
                return JsonDocument.Parse(json.TrimStart('\uFEFF'), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            }
            catch (JsonException e)
            {
                throw WrongArgumentsException.Because($"Not valid JSON: {e.Message}");
            }
        }

        private static ActionTemplateModel Read(JsonElement json)
        {
            if (json.ValueKind != JsonValueKind.Object)
                throw WrongArgumentsException.Because("An action template is an object: { \"key\", \"name\", \"content\": [steps] }.");

            var name = Text(json, "name")?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 100 || name.Contains('/'))
                throw WrongArgumentsException.Because("The template needs a \"name\": at most 100 characters, without \"/\".");
            var key = Text(json, "key")?.Trim();
            if (key == null || !KeyPattern.IsMatch(key))
                throw WrongArgumentsException.Because($"'{name}' needs a \"key\": lower case letters, digits, '_' and '-' (at most 64).");

            string Problem(string text) => $"'{name}': {text}";

            var category = Text(json, "category") ?? "other";
            if (!Categories.Contains(category))
                throw WrongArgumentsException.Because(Problem($"there is no category '{category}'. It is one of {string.Join(", ", Categories)}."));

            var starts = Starting(json, Problem);
            var hook = Event(json, starts, Problem);

            var command = Text(json, "command");
            if (starts.Contains("chatCommand"))
            {
                var (normalized, error) = HookFilters.Normalize(Hook.ChatCommand, command);
                if (error != null)
                    throw WrongArgumentsException.Because(Problem($"\"command\" for its chat command start: {error}"));
                command = normalized;
            }

            string? settings;
            try
            {
                settings = ActionSettings.Normalize(Raw(json, "settings"));
            }
            catch (WrongArgumentsException e)
            {
                throw WrongArgumentsException.Because(Problem(e.Message));
            }

            return new ActionTemplateModel
            {
                Key = key,
                Name = name,
                Category = category,
                Description = Text(json, "description")?.Trim(),
                Settings = settings,
                Start = string.Join(",", starts),
                Command = starts.Contains("chatCommand") ? command : null,
                Hook = hook,
                ForPlayers = Property(json, "forPlayers") is { ValueKind: JsonValueKind.True },
                Content = Steps(json, Problem),
            };
        }

        private static List<string> Starting(JsonElement json, Func<string, string> problem)
        {
            if (Property(json, "start") is not { ValueKind: not JsonValueKind.Null } given)
                return new List<string> { "manual" };
            if (given.ValueKind != JsonValueKind.Array || given.EnumerateArray().Any(s => s.ValueKind != JsonValueKind.String))
                throw WrongArgumentsException.Because(problem($"\"start\" is a list of {string.Join(", ", Starts)}."));
            var starts = given.EnumerateArray().Select(s => s.GetString()!).Distinct().ToList();
            var unknown = starts.FirstOrDefault(s => !Starts.Contains(s));
            if (unknown != null)
                throw WrongArgumentsException.Because(problem($"it can't start by '{unknown}'. \"start\" is a list of {string.Join(", ", Starts)}."));
            return starts.Count > 0 ? starts : new List<string> { "manual" };
        }

        private static Hook Event(JsonElement json, List<string> starts, Func<string, string> problem)
        {
            if (!starts.Contains("event"))
                return Hook.None;
            // Install and Uninstall are an addon's own; a chat command is a start of its own.
            if (Property(json, "hook") is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out var value)
                && Enum.IsDefined((Hook)value) && (Hook)value is not (Hook.None or Hook.Install or Hook.Uninstall or Hook.ChatCommand))
                return (Hook)value;
            throw WrongArgumentsException.Because(problem("its event start needs a \"hook\": the event's number, not 0, Install, Uninstall or Chat Command."));
        }

        private static string Steps(JsonElement json, Func<string, string> problem)
        {
            var text = Raw(json, "content") ?? throw WrongArgumentsException.Because(problem("\"content\", the list of steps, is missing."));
            if (text.Length > MaxContentLength)
                throw WrongArgumentsException.Because(problem("its steps are too long."));
            using var steps = Open(text);
            if (steps.RootElement.ValueKind != JsonValueKind.Array || steps.RootElement.GetArrayLength() == 0
                || steps.RootElement.EnumerateArray().Any(s => s.ValueKind != JsonValueKind.Object || string.IsNullOrEmpty(Text(s, "Type"))))
                throw WrongArgumentsException.Because(problem("\"content\" is a list of steps, each { \"Type\", \"Data\" }."));
            return JsonSerializer.Serialize(steps.RootElement, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }

        private static JsonElement? Property(JsonElement json, string name)
        {
            foreach (var property in json.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return property.Value;
            return null;
        }

        private static string? Text(JsonElement json, string name) =>
            Property(json, name) is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

        // JSON given as itself or as text holding it (an exported action's content).
        private static string? Raw(JsonElement json, string name) => Property(json, name) switch
        {
            null or { ValueKind: JsonValueKind.Null } => null,
            { ValueKind: JsonValueKind.String } text => text.GetString(),
            { } value => value.GetRawText(),
        };
    }
}
