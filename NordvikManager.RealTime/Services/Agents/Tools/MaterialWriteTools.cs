using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Resources.CreateResource;
using NordvikManager.Application.Commands.Resources.UpdateResourceData;
using NordvikManager.Application.Commands.Resoures;
using NordvikManager.Application.Commands.Resources;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    // Writing and deleting materials: text files (notes, handouts, JSON data, a card's HTML page)
    // an AI writes into the game, as an upload in the Materials panel does.

    internal static class AgentMaterialFiles
    {
        /// <summary>The text files an AI may write, by extension, with the type they're stored as.</summary>
        public static readonly Dictionary<string, string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            [".txt"] = "text/plain",
            [".md"] = "text/plain",
            [".json"] = "application/json",
            [".html"] = "text/html",
            [".htm"] = "text/html",
            [".css"] = "text/css",
            [".js"] = "text/javascript",
        };

        /// <summary>
        /// Saves a material by key: a new one is announced to who made it and the GMs (their
        /// Materials lists); an existing key is overwritten only with replace. True when it replaced one.
        /// </summary>
        public static async Task<(bool Replaced, Guid? Id)> SaveAsync(
            AgentToolContext context, string key, string name, byte[] bytes, string mimeType, bool replace, string existsHint = "")
        {
            var lobby = context.Lobby ?? throw new AgentToolException("The game isn't running: the GM has to start a session first.");
            var (response, id) = await context.Mediator.Send(new CreateResourceCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
                Key = key,
                Name = name,
                Data = bytes,
                MimeType = mimeType,
            });

            if (response == CommandResponse.AlreadyExists)
            {
                if (!replace)
                    throw new AgentToolException(
                        $"There's already a material with the key \"{key}\". Pass replace: true to overwrite it, or choose another key." + existsHint);
                try
                {
                    (_, id) = await context.Mediator.Send(new UpdateResourceDataCommand
                    {
                        GameId = context.GameId,
                        Player = context.Call.Actor,
                        Key = key,
                        Content = Convert.ToBase64String(bytes),
                        MimeType = mimeType,
                    });
                }
                catch (NordvikManager.Application.Exceptions.WrongArgumentsException)
                {
                    // The content is valid base64: only a material linked to a file on the server's disk refuses it.
                    throw new AgentToolException(
                        $"\"{key}\" is linked to a file on the server's disk and can't be overwritten here: choose another key.");
                }
                catch (NordvikManager.Application.Exceptions.PermissionException)
                {
                    throw new AgentToolException($"\"{key}\" is someone else's material: only they or who runs the game may overwrite it.");
                }
                // Open clients take the new content: a game stylesheet is applied again straight away.
                await AnnounceUpdateAsync(context, lobby, id);
                return (true, id);
            }
            if (response != CommandResponse.Ok)
                throw new AgentToolException($"The game didn't save it: {response}.");

            await lobby.HandlePostCommand(context.Call.Actor, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ResourceAdd,
                Result = WebSocketCommandNames.ResultOk,
                Data = JToken.FromObject(new
                {
                    id,
                    name,
                    path = (string?)null,
                    mimeType,
                    playerId = context.Call.Actor.Id,
                    playerName = context.Call.Actor.Name,
                }),
            });
            return (false, id);
        }

        private static async Task AnnounceUpdateAsync(AgentToolContext context, NordvikManager.Services.Implementations.GameLobby lobby, Guid? id)
        {
            var (_, resources) = await context.Mediator.Send(new GetResourcesCommand { GameId = context.GameId, Player = context.Call.Actor });
            if (resources?.FirstOrDefault(r => r.Id == id) is not { } material)
                return;
            material.Data = null;
            // The Materials list swaps the whole row for this: the material as listed.
            await lobby.HandlePostCommand(context.Call.Actor, new WebSocketCommand
            {
                Command = WebSocketCommandNames.ResourceUpdate,
                Result = WebSocketCommandNames.ResultOk,
                Data = JObject.FromObject(material, Newtonsoft.Json.JsonSerializer.Create(new Newtonsoft.Json.JsonSerializerSettings
                {
                    ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
                })),
            });
        }

        /// <summary>A material the actor sees, by its "id" or "key" argument.</summary>
        public static async Task<ResourceDTO> FindAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "id");
            var key = AgentArgs.String(args, "key")?.Trim();
            if (id == null && string.IsNullOrEmpty(key))
                throw new AgentToolException("Give the material's \"id\" or \"key\" (list_materials).");
            var (_, resources) = await context.Mediator.Send(new GetResourcesCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
            });
            return (resources ?? new List<ResourceDTO>()).FirstOrDefault(r => id != null ? r.Id == id : r.Key == key)
                ?? throw new AgentToolException($"No material {(id != null ? $"with id '{id}'" : $"with key '{key}'")} that you can see.");
        }
    }

    public sealed class WriteMaterialTool : IAgentTool
    {
        public const int MaxBytes = 512 * 1024;

        public string Name => "write_material";
        public bool ChangesGame => true;
        public string Description =>
            "Saves a text file as a game material: notes or a handout (.txt, .md), data (.json), or a card's page " +
            "(.html, .css, .js), or a stylesheet that restyles the game (.css). The key's extension says which, e.g. " +
            "{ key: \"handout_letter.md\", content: \"...\" }. An existing key needs replace: true (read_material it first " +
            "to change it); open games take a replaced stylesheet straight away. Token files go through save_token_file, " +
            "which checks them. Yours if you don't run the game. " + StylingHelp;

        /// <summary>How a GM's AI recolours the game: what Central's user guide (custom-styling) says, in short.</summary>
        public const string StylingHelp =
            "Restyling the game (GM): write a .css material, then add its id to the game's stylesheets with " +
            "update_game_settings { customStylesheets } (keep the ids already there). The quickest change is the colour " +
            "variables: :root { --nordvik-background-color; --nordvik-surface; --nordvik-surface-raised; --nordvik-border; " +
            "--nordvik-text-color; --nordvik-accent (the highlight colour); --nordvik-toolbar; --nordvik-dock-panel; " +
            "--nordvik-dock-tab } and, for buttons, inputs, menus and dialogs, :root, .dark { --chakra-colors-bg-panel; " +
            "--chakra-colors-fg; --chakra-colors-border }. No !important needed. url() may only point at data: URIs or " +
            "this game's materials (others are dropped), @import is ignored, and the battle map (a canvas) can't be " +
            "styled. A broken theme: open the game with ?nostyles. All variables and selectors: " +
            "https://nordvikmanager.pl/user-guide/custom-styling";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("key", "string", "The material's key with its extension, e.g. \"notes_session3.md\" (letters, digits, _ . -).", true),
            ("content", "string", $"The file's text (up to {MaxBytes / 1024} KB).", true),
            ("name", "string", "The name shown in Materials (default: the key).", false),
            ("replace", "boolean", "Overwrite the material with this key if there is one.", false),
            (AgentFolders.ArgName, "string", "A Materials folder to put it in (a path; it must exist: create_folder).", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var key = AgentArgs.RequiredString(args, "key").Trim();
            if (!SaveTokenFileTool.KeyPattern.IsMatch(key))
                throw new AgentToolException("\"key\" is 1-100 letters, digits, '_', '.' or '-', starting with a letter or digit, e.g. notes_session3.md.");
            if (!AgentMaterialFiles.TextTypes.TryGetValue(Path.GetExtension(key), out var mimeType))
                throw new AgentToolException(
                    $"\"key\" ends with the file's type: one of {string.Join(", ", AgentMaterialFiles.TextTypes.Keys)}.");
            var content = AgentArgs.String(args, "content")
                ?? throw new AgentToolException("\"content\" (the file's text) is required.");
            if (mimeType == "application/json")
            {
                try { JsonNode.Parse(content); }
                catch (JsonException e) { throw new AgentToolException($"\"content\" isn't valid JSON: {e.Message}"); }
            }
            var bytes = Encoding.UTF8.GetBytes(content);
            if (bytes.Length > MaxBytes)
                throw new AgentToolException($"The file is too big: {bytes.Length / 1024} KB, at most {MaxBytes / 1024} KB.");
            var name = AgentArgs.String(args, "name")?.Trim();
            if (string.IsNullOrEmpty(name))
                name = key;

            // The folder first: a wrong one saves nothing.
            var folderArg = AgentArgs.String(args, AgentFolders.ArgName)?.Trim();
            var folders = string.IsNullOrEmpty(folderArg) ? null : await AgentFolders.LoadAsync(context, AgentFolders.Materials);
            var folder = folders?.RequireFolder(folderArg);

            var (replaced, id) = await AgentMaterialFiles.SaveAsync(context, key, name, bytes, mimeType, AgentArgs.Bool(args, "replace"));

            if (folder != null && id is { } saved
                && (await AgentFolders.LoadAsync(context, AgentFolders.Materials)).EntryOf(saved) is { } entry)
                await AgentFolderPanels.MoveAsync(context, entry, folder.Id);

            return AgentToolResult.Json(new
            {
                saved = true,
                replaced,
                key,
                id,
                folder = folder != null ? AgentFolders.Normalize(folderArg) : null,
            });
        }
    }

    public sealed class DeleteMaterialTool : IAgentTool
    {
        public string Name => "delete_material";
        public bool ChangesGame => true;
        public bool Destructive => true;
        public string Description =>
            "Deletes a material (by id or key) for everyone: cards, tokens and actions that use it lose it. A material " +
            "linked to a file on the server's disk is only unlinked. Yours, or any if you run the game. Ask first unless " +
            "the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("id", "string", "The material's id (list_materials).", false),
            ("key", "string", "Or its key.", false));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var material = await AgentMaterialFiles.FindAsync(context, args);
            await context.RunCommandAsync(WebSocketCommandNames.ResourceDelete, new JValue(material.Id.ToString()));
            return AgentToolResult.Json(new
            {
                deleted = material.Key ?? material.Name,
                unlinked = material.Storage != ResourceStorageKind.ManagedFile ? true : (bool?)null,
            });
        }
    }
}
