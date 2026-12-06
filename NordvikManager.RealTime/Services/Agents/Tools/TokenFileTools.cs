using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Resources.CreateResource;
using NordvikManager.Application.Commands.Resources.UpdateResourceData;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Agents.TokenFiles;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    // Token files for AIs: how they work (the guide and the schema) and saving one, checked
    // against the schema the token editor uses, so a broken file never reaches a map.

    public sealed class GetTokenFormatTool : IAgentTool
    {
        public string Name => "get_token_format";
        public string Description =>
            "How token files work (the JSON a token is drawn from: its picture, bars, labels, status icons, " +
            "quick-edit fields), with the full JSON Schema they're checked against. Read it before writing or " +
            "changing a token file with save_token_file.";
        public JsonObject InputSchema => AgentArgs.Schema();
        public bool ReadOnly => true;

        public Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args) =>
            Task.FromResult(AgentToolResult.Ok(
                TokenFileFormat.Guide + "\n## The JSON Schema\n" + TokenFileFormat.SchemaText));
    }

    public sealed class SaveTokenFileTool : IAgentTool
    {
        /// <summary>The largest token file saved (the token editor's own files are tens of KB).</summary>
        public const int MaxBytes = 512 * 1024;

        private static readonly Regex KeyPattern = new("^[A-Za-z0-9][A-Za-z0-9_.-]{0,99}$", RegexOptions.CultureInvariant);

        public string Name => "save_token_file";
        public bool ChangesGame => true;
        public string Description =>
            "Saves a token file as a game material, after checking it against the token schema (read " +
            "get_token_format first). Problems come back as \"/path: problem\" and nothing is saved; checkOnly: " +
            "true only checks. A new key makes a new file; an existing key needs replace: true (you must be its " +
            "uploader or run the game). Returns the key: set a card's \"token\" property to it, then place a " +
            "token with create_token.";
        public JsonObject InputSchema => new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["content"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "The token file: a JSON object with at least \"name\" and \"object\" (see get_token_format).",
                },
                ["key"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "The material's key, e.g. \"token_goblin.json\" (letters, digits, _ . -). Default: token_<content name>.json.",
                },
                ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The name shown in Materials (default: the key)." },
                ["replace"] = new JsonObject { ["type"] = "boolean", ["description"] = "Overwrite the file with this key if there is one." },
                ["checkOnly"] = new JsonObject { ["type"] = "boolean", ["description"] = "Only check the file; save nothing." },
            },
            ["required"] = new JsonArray("content"),
        };
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var token = ReadContent(args);
            var problems = TokenFileFormat.Check(token);
            if (problems.Count > 0)
                return AgentToolResult.Error(
                    $"The token file has {(problems.Count == 1 ? "a problem" : "problems")}; nothing was saved. Fix:\n- " +
                    string.Join("\n- ", problems));
            if (AgentArgs.Bool(args, "checkOnly"))
                return AgentToolResult.Ok("The token file is fine (checked only; nothing saved).");

            if (context.Lobby == null)
                throw new AgentToolException("The game isn't running: the GM has to start a session first.");

            var key = AgentArgs.String(args, "key")?.Trim();
            if (string.IsNullOrEmpty(key))
                key = DefaultKey(token!["name"]?.GetValue<string>());
            if (!KeyPattern.IsMatch(key))
                throw new AgentToolException("\"key\" is 1-100 letters, digits, '_', '.' or '-', starting with a letter or digit, e.g. token_goblin.json.");
            var name = AgentArgs.String(args, "name")?.Trim();
            if (string.IsNullOrEmpty(name))
                name = key;

            var bytes = Encoding.UTF8.GetBytes(token!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (bytes.Length > MaxBytes)
                throw new AgentToolException($"The token file is too big: {bytes.Length / 1024} KB, at most {MaxBytes / 1024} KB.");

            var (response, id) = await context.Mediator.Send(new CreateResourceCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
                Key = key,
                Name = name,
                Data = bytes,
                MimeType = JsonMime,
            });

            if (response == CommandResponse.AlreadyExists)
            {
                if (!AgentArgs.Bool(args, "replace"))
                    throw new AgentToolException(
                        $"There's already a material with the key \"{key}\". Pass replace: true to overwrite it, or choose another key. " +
                        "(A token file an addon installed comes back when the addon updates: better make your own.)");
                try
                {
                    (_, id) = await context.Mediator.Send(new UpdateResourceDataCommand
                    {
                        GameId = context.GameId,
                        Player = context.Call.Actor,
                        Key = key,
                        Content = Convert.ToBase64String(bytes),
                        MimeType = JsonMime,
                    });
                }
                catch (NordvikManager.Application.Exceptions.WrongArgumentsException)
                {
                    // The content is valid base64: only a material linked to a file on the server's disk refuses it.
                    throw new AgentToolException(
                        $"\"{key}\" is linked to a file on the server's disk and can't be overwritten here: choose another key.");
                }
                return AgentToolResult.Json(new
                {
                    replaced = true,
                    key,
                    id,
                    next = "Tokens placed from now on use the new file; tokens already on a map keep the old one.",
                });
            }
            if (response != CommandResponse.Ok)
                throw new AgentToolException($"The game didn't save it: {response}.");

            // As a new material made by key is announced: to who made it and the GMs (their Materials lists).
            await context.Lobby.HandlePostCommand(context.Call.Actor, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ResourceAdd,
                Result = WebSocketCommandNames.ResultOk,
                Data = JToken.FromObject(new
                {
                    id,
                    name,
                    path = (string?)null,
                    mimeType = JsonMime,
                    playerId = context.Call.Actor.Id,
                    playerName = context.Call.Actor.Name,
                }),
            });

            return AgentToolResult.Json(new
            {
                created = true,
                key,
                id,
                next = $"Set a card's \"token\" property to \"{key}\" (set_property) and place it with create_token, " +
                       $"or place it without a card with create_token {{ token: \"{key}\" }}.",
            });
        }

        public const string JsonMime = "application/json";

        // The file, as an object or (models sometimes send one) a JSON string.
        private static JsonNode? ReadContent(JsonElement args)
        {
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("content", out var content))
                throw new AgentToolException("\"content\" (the token file, a JSON object) is required.");
            try
            {
                return content.ValueKind == JsonValueKind.String
                    ? JsonNode.Parse(content.GetString() ?? string.Empty)
                    : JsonNode.Parse(content.GetRawText());
            }
            catch (JsonException e)
            {
                throw new AgentToolException($"\"content\" isn't valid JSON: {e.Message}");
            }
        }

        internal static string DefaultKey(string? tokenName)
        {
            var slug = Regex.Replace((tokenName ?? string.Empty).ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
            if (slug.Length > 60)
                slug = slug[..60].TrimEnd('_');
            return $"token_{(slug.Length == 0 ? "custom" : slug)}.json";
        }
    }
}
