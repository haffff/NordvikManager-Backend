using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Properties.GetProperties;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    public sealed class GetPropertiesTool : IAgentTool
    {
        public string Name => "get_properties";
        public string Description =>
            "The properties (named values such as hp, ac, notes) of an entity you can see: an element, a card " +
            "(character sheet), a map, or the game itself (its id from get_game_overview is not needed: use \"game\").";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("parentId", "string", "The entity's id, or \"game\".", true),
            ("name", "string", "Only this property.", false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var parentId = AgentProperties.Parent(context, args);
            var name = AgentArgs.String(args, "name");
            var properties = await context.Mediator.Send(new GetPropertiesCommand
            {
                Player = context.Call.Actor,
                ParentID = parentId,
                PropertyName = string.IsNullOrWhiteSpace(name) ? null : name,
            });
            return AgentToolResult.Json(properties
                .Where(p => !string.IsNullOrEmpty(p.Name))
                .Select(p => new
                {
                    name = p.Name,
                    value = p.IsProtected ? null : AgentJson.Clip(p.Value, 2000),
                    @protected = p.IsProtected ? true : (bool?)null,
                }));
        }
    }

    public sealed class SetPropertyTool : IAgentTool
    {
        public string Name => "set_property";
        public string Description =>
            "Sets a property of an entity (an element, a card, a map, or \"game\"), adding it if it doesn't exist, " +
            "e.g. hp to 12. Values are text. Needs Edit on the entity.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("parentId", "string", "The entity's id, or \"game\".", true),
            ("name", "string", "The property's name.", true),
            ("value", "string", "The new value.", true));
        public bool ReadOnly => false;

        public const int MaxValueLength = 20000;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var parentId = AgentProperties.Parent(context, args);
            var name = AgentArgs.RequiredString(args, "name").Trim();
            var value = AgentArgs.String(args, "value", required: true) ?? string.Empty;
            if (value.Length > MaxValueLength)
                throw new AgentToolException($"The value is too long: at most {MaxValueLength} characters.");

            var updated = await AgentProperties.SetAsync(context, parentId, name, value);
            return AgentToolResult.Ok(updated ? $"{name} set to {AgentJson.Clip(value, 100)}." : $"{name} added: {AgentJson.Clip(value, 100)}.");
        }
    }

    internal static class AgentProperties
    {
        public static Guid Parent(AgentToolContext context, JsonElement args)
        {
            var text = AgentArgs.RequiredString(args, "parentId").Trim();
            if (text.Equals("game", StringComparison.OrdinalIgnoreCase))
                return context.GameId;
            return Guid.TryParse(text, out var id) ? id : throw new AgentToolException("\"parentId\" must be an id (a GUID) or \"game\".");
        }

        /// <summary>The entity's property of that name, if the actor can see it.</summary>
        public static async Task<NordvikManager.Application.DataTransferObjects.Game.PropertyDTO?> FindAsync(AgentToolContext context, Guid parentId, string name) =>
            (await context.Mediator.Send(new GetPropertiesCommand
            {
                Player = context.Call.Actor,
                ParentID = parentId,
                PropertyName = name,
            })).FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));

        /// <summary>The game's AI switches are a GM's to change, by hand, never an AI's; its map layers too (they have their own commands).</summary>
        public static void RefuseSwitch(AgentToolContext context, Guid parentId, string name)
        {
            // The game's settings (layouts, character sheets, units...) are properties of the game too: setting
            // one is changing the game, as update_game_settings is, which the GM may not have allowed. Free values
            // of the game ("weather") and those of cards, elements and maps stay play.
            if (parentId == context.GameId && !context.GameChangesAllowed && UpdateGameSettingsTool.IsSetting(name))
                throw new AgentToolException(NordvikManager.Application.Commands.Agent.AiSwitches.GameChangesOff);
            if (parentId == context.GameId && NordvikManager.Application.Commands.Agent.AiSwitches.IsSwitch(name))
                throw new AgentToolException($"\"{name}\" is the game's AI switch: only a GM changes it, in Settings → Game → AI.");
            // The layer commands number the layers and move a removed layer's elements; the raw list would skip that.
            if (parentId == context.GameId && name == AgentLayers.ListPropertyName)
                throw new AgentToolException($"\"{name}\" is the game's list of map layers: the GM changes it in the map's layer menu. " +
                    "To put an element on a layer, use update_element with the layer's name (list_layers).");
        }

        /// <summary>Sets a property as the actor, adding it when missing; true when it existed. Protected ones are refused.</summary>
        public static async Task<bool> SetAsync(AgentToolContext context, Guid parentId, string name, string value)
        {
            if (value.Length > SetPropertyTool.MaxValueLength)
                throw new AgentToolException($"The value of \"{name}\" is too long: at most {SetPropertyTool.MaxValueLength} characters.");
            RefuseSwitch(context, parentId, name);
            var existing = await FindAsync(context, parentId, name);
            if (existing?.IsProtected == true)
                throw new AgentToolException($"\"{name}\" is protected: only the game's actions set it.");

            if (existing != null)
                await context.RunCommandAsync(WebSocketCommandNames.PropertyUpdate,
                    new JObject { ["id"] = existing.Id, ["parentID"] = parentId, ["name"] = name, ["value"] = value });
            else
                await context.RunCommandAsync(WebSocketCommandNames.PropertyAdd,
                    new JObject { ["parentID"] = parentId, ["name"] = name, ["value"] = value });
            return existing != null;
        }
    }
}
