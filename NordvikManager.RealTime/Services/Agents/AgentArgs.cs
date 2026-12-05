using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NordvikManager.Services.Agents
{
    /// <summary>Reads a tool's arguments; a missing or wrong one is an <see cref="AgentToolException"/> naming it.</summary>
    public static class AgentArgs
    {
        public static string? String(JsonElement args, string name, bool required = false)
        {
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var value))
            {
                if (value.ValueKind == JsonValueKind.String)
                    return value.GetString();
                if (value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                    return value.GetRawText();
                if (value.ValueKind != JsonValueKind.Null)
                    throw new AgentToolException($"\"{name}\" must be text.");
            }
            if (required)
                throw new AgentToolException($"\"{name}\" is required.");
            return null;
        }

        public static string RequiredString(JsonElement args, string name)
        {
            var value = String(args, name, required: true);
            if (string.IsNullOrWhiteSpace(value))
                throw new AgentToolException($"\"{name}\" can't be empty.");
            return value!;
        }

        public static Guid? Guid(JsonElement args, string name, bool required = false)
        {
            var text = String(args, name, required);
            if (text == null)
                return null;
            if (!System.Guid.TryParse(text, out var id))
                throw new AgentToolException($"\"{name}\" must be an id (a GUID), not \"{text}\".");
            return id;
        }

        public static double? Number(JsonElement args, string name, bool required = false)
        {
            var text = String(args, name, required);
            if (text == null)
                return null;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
                throw new AgentToolException($"\"{name}\" must be a number.");
            return number;
        }

        public static int Int(JsonElement args, string name, int fallback, int min, int max)
        {
            var number = Number(args, name);
            if (number == null)
                return fallback;
            return (int)Math.Clamp(Math.Round(number.Value), min, max);
        }

        public static bool Bool(JsonElement args, string name, bool fallback = false)
        {
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var value))
            {
                if (value.ValueKind == JsonValueKind.True) return true;
                if (value.ValueKind == JsonValueKind.False) return false;
                if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed)) return parsed;
            }
            return fallback;
        }

        /// <summary>An object schema: <c>Schema(("text", "string", "What to say", true), ...)</c>.</summary>
        public static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] properties)
        {
            var props = new JsonObject();
            var required = new JsonArray();
            foreach (var (name, type, description, isRequired) in properties)
            {
                props[name] = new JsonObject { ["type"] = type, ["description"] = description };
                if (isRequired)
                    required.Add(name);
            }
            var schema = new JsonObject { ["type"] = "object", ["properties"] = props };
            if (required.Count > 0)
                schema["required"] = required;
            return schema;
        }
    }
}
