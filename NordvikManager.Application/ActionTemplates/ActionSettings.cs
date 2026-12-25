using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Enums;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using NordvikManager.Application.Exceptions;

namespace NordvikManager.Application.ActionTemplates
{
    /// <summary>
    /// An action's settings: values a GM fills in without touching its steps, each a variable
    /// with the setting's key when the action runs. Stored as a JSON list on the action, and on
    /// a template (which has defaults, no values).
    /// </summary>
    public static class ActionSettings
    {
        public const int MaxSettings = 30;
        public const int MaxValueLength = 10_000;

        /// <summary>What a setting's form field is. Pickers (sound to layout) hold an id.</summary>
        public static readonly IReadOnlyList<string> Types = new[]
        {
            "text", "longText", "number", "dice", "yesNo", "choice", "color",
            "sound", "material", "playlist", "map", "layout",
        };

        // Set by the engine, or handed over by a menu, map tool or hook: a setting of that name
        // would hide it from the steps.
        private static readonly HashSet<string> Reserved = new(
            HookInfo.GetAll().SelectMany(h => h.Variables).Concat(new[]
            {
                "gameId", "gmId", "actionId", "actionName", "actionPrefix",
                "playerId", "playerName", "playerColor", "playerIsOwner", "playerIsGm",
                "battleMapId", "mapId", "position", "elementId", "elementIds", "cardId",
            }), StringComparer.OrdinalIgnoreCase);

        private static readonly Regex KeyPattern = new("^[A-Za-z_][A-Za-z0-9_]{0,39}$", RegexOptions.Compiled);
        private static readonly Regex ColorPattern = new("^(#[0-9a-fA-F]{3,8}|rgba?\\([0-9., %]+\\)|[a-zA-Z]{3,30})$", RegexOptions.Compiled);

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new TextOrValueConverter() },
        };

        public sealed class Setting
        {
            public string? Key { get; set; }
            public string? Label { get; set; }
            public string? Type { get; set; }
            public string? Help { get; set; }
            /// <summary>choice: what can be picked.</summary>
            public List<string>? Options { get; set; }
            /// <summary>The form asks for it: the action does nothing without.</summary>
            public bool? Required { get; set; }
            /// <summary>number: its limits.</summary>
            public double? Min { get; set; }
            public double? Max { get; set; }
            public string? Default { get; set; }
            /// <summary>What the GM set; the default until then.</summary>
            public string? Value { get; set; }
        }

        /// <summary>Checks settings and tidies them for storing: null when there are none. Throws saying which one is wrong.</summary>
        public static string? Normalize(string? json)
        {
            var settings = Read(json);
            if (settings.Count == 0)
                return null;
            if (settings.Count > MaxSettings)
                throw WrongArgumentsException.Because($"An action can have at most {MaxSettings} settings.");

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in settings)
            {
                var key = setting.Key = setting.Key?.Trim();
                if (key == null || !KeyPattern.IsMatch(key))
                    throw WrongArgumentsException.Because($"'{key}' can't be a setting's key: letters, digits and '_' (at most 40), not starting with a digit.");
                if (Reserved.Contains(key))
                    throw WrongArgumentsException.Because($"A setting can't be called '{key}': every action already gets a variable of that name.");
                if (!keys.Add(key))
                    throw WrongArgumentsException.Because($"There are two settings called '{key}'.");

                setting.Label = string.IsNullOrWhiteSpace(setting.Label) ? key : setting.Label.Trim();
                setting.Type = string.IsNullOrWhiteSpace(setting.Type) ? "text" : setting.Type.Trim();
                if (!Types.Contains(setting.Type))
                    throw WrongArgumentsException.Because($"Setting '{key}': there is no type '{setting.Type}'. It is one of {string.Join(", ", Types)}.");
                if (setting.Type == "choice" && !(setting.Options?.Count > 0))
                    throw WrongArgumentsException.Because($"Setting '{key}' is a choice: list what to choose from in \"options\".");
                if (setting.Type != "choice")
                    setting.Options = null;
                CheckValue(setting, setting.Default);
                CheckValue(setting, setting.Value);
            }
            return JsonSerializer.Serialize(settings, Json);
        }

        /// <summary>The settings as an action's variables: its value, or the default when it has none.</summary>
        public static Dictionary<string, object> Variables(string? json) =>
            Read(json).Where(s => !string.IsNullOrEmpty(s.Key)).ToDictionary(s => s.Key!, s => (object)(s.Value ?? s.Default ?? string.Empty));

        private static List<Setting> Read(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new List<Setting>();
            try
            {
                var settings = JsonSerializer.Deserialize<List<Setting?>>(json, Json) ?? new();
                return settings.Contains(null)
                    ? throw WrongArgumentsException.Because("A setting in the list is empty.")
                    : settings.Select(s => s!).ToList();
            }
            catch (JsonException e)
            {
                throw WrongArgumentsException.Because($"The settings aren't a JSON list of {{ \"key\", \"label\", \"type\", \"default\" }}: {e.Message}");
            }
        }

        private static void CheckValue(Setting setting, string? value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            var problem = setting.Type switch
            {
                _ when value.Length > MaxValueLength => $"is longer than {MaxValueLength} characters",
                "number" when !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) => $"'{value}' isn't a number",
                "number" when Number(value) < setting.Min => $"{value} is less than {Text(setting.Min)}",
                "number" when Number(value) > setting.Max => $"{value} is more than {Text(setting.Max)}",
                "yesNo" when value is not ("true" or "false") => $"'{value}' isn't true or false",
                "choice" when !setting.Options!.Contains(value) => $"'{value}' isn't one of its options",
                "color" when !ColorPattern.IsMatch(value) => $"'{value}' isn't a colour, e.g. #e94560",
                _ => null,
            };
            if (problem != null)
                throw WrongArgumentsException.Because($"Setting '{setting.Label}': {problem}.");
        }

        private static double Number(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

        private static string? Text(double? number) => number?.ToString(CultureInfo.InvariantCulture);

        // "default": 6 and "default": true are as good as "6" and "true".
        private sealed class TextOrValueConverter : JsonConverter<string>
        {
            public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.String: return reader.GetString();
                    case JsonTokenType.True: return "true";
                    case JsonTokenType.False: return "false";
                    case JsonTokenType.Number:
                        using (var number = JsonDocument.ParseValue(ref reader))
                            return number.RootElement.GetRawText();
                    default: throw new JsonException("expected a text, a number, true or false");
                }
            }

            public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
        }
    }
}
