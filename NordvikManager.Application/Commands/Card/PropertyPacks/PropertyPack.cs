using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NordvikManager.Application.Commands.Card;
using NordvikManager.Application.Exceptions;

namespace NordvikManager.Application.Commands.Card.PropertyPacks
{
    /// <summary>
    /// A property pack: one or more cards, as names and property values for one template (its
    /// key). It's shared on Central, which checks the same (its propertyPack.js): anything else
    /// in the file is refused, so a pack can't bring card code, files, owners or rights.
    /// </summary>
    public sealed record PropertyPack(string Template, IReadOnlyList<PropertyPackEntry> Entries)
    {
        public const string Format = "nordvik-property-pack";
        public const int MaxBytes = 2 * 1024 * 1024;
        public const int MaxEntries = 500;
        public const int MaxProperties = 200;
        public const int MaxName = 100;

        /// <summary>What ties a card to its template and player in one game.</summary>
        public static readonly IReadOnlySet<string> Reserved =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { TemplateLinks.IdProperty, TemplateLinks.KeyProperty, "player_owner" };

        /// <summary>Reads a pack's file; throws WrongArgumentsException when it holds anything a pack can't.</summary>
        public static PropertyPack Read(byte[] file)
        {
            if (file.Length > MaxBytes)
                throw Refused("it is too big");
            try
            {
                using var json = JsonDocument.Parse(file);
                var pack = Members(json.RootElement, "format", "version", "template", "entries");
                if (Text(pack, "format") != Format)
                    throw Refused("it isn't a property pack");
                if (!pack.TryGetValue("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1)
                    throw Refused("it is of a newer kind. Update this GM server");
                if (!pack.TryGetValue("entries", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is 0 or > MaxEntries)
                    throw Refused($"it must have 1 to {MaxEntries} entries");
                return new PropertyPack(Name(Text(pack, "template")), list.EnumerateArray().Select(ReadEntry).ToList());
            }
            catch (JsonException)
            {
                throw Refused("it isn't valid JSON");
            }
            catch (InvalidOperationException)
            {
                // Half of a character pair ("\ud800"): JSON, but not text.
                throw Refused("it has text that can't be read");
            }
        }

        private static PropertyPackEntry ReadEntry(JsonElement element)
        {
            var entry = Members(element, "name", "properties");
            if (!entry.TryGetValue("properties", out var list) || list.ValueKind != JsonValueKind.Object)
                throw Refused("an entry has no properties");
            var properties = new Dictionary<string, string>();
            foreach (var property in list.EnumerateObject())
            {
                Name(property.Name);
                if (Reserved.Contains(property.Name.Trim()) || property.Value.ValueKind != JsonValueKind.String)
                    throw Refused($"it sets \"{property.Name}\" to something a pack can't");
                properties[property.Name] = property.Value.GetString()!;
            }
            if (properties.Count > MaxProperties)
                throw Refused($"an entry has more than {MaxProperties} properties");
            return new PropertyPackEntry(Name(Text(entry, "name")).Trim(), properties);
        }

        private static Dictionary<string, JsonElement> Members(JsonElement element, params string[] allowed)
        {
            if (element.ValueKind != JsonValueKind.Object)
                throw Refused("it isn't a property pack");
            var members = new Dictionary<string, JsonElement>();
            foreach (var member in element.EnumerateObject())
            {
                if (!allowed.Contains(member.Name))
                    throw Refused($"it has \"{member.Name}\", which a pack can't hold");
                members[member.Name] = member.Value;
            }
            return members;
        }

        private static string? Text(Dictionary<string, JsonElement> members, string name) =>
            members.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static string Name(string? text) =>
            string.IsNullOrWhiteSpace(text) || text.Length > MaxName ? throw Refused($"a name in it is missing or longer than {MaxName} characters") : text;

        private static WrongArgumentsException Refused(string why) => WrongArgumentsException.Because($"This property pack can't be used: {why}.");

        /// <summary>The pack as its file's text.</summary>
        public string Write()
        {
            using var stream = new MemoryStream();
            // Readable by people: letters of any language as they are.
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                json.WriteStartObject();
                json.WriteString("format", Format);
                json.WriteNumber("version", 1);
                json.WriteString("template", Template);
                json.WriteStartArray("entries");
                foreach (var entry in Entries)
                {
                    json.WriteStartObject();
                    json.WriteString("name", entry.Name);
                    json.WriteStartObject("properties");
                    foreach (var (name, value) in entry.Properties)
                        json.WriteString(name, value);
                    json.WriteEndObject();
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    public sealed record PropertyPackEntry(string Name, IReadOnlyDictionary<string, string> Properties);
}
