using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Actions.GetActions;
using NordvikManager.Domain.Enums;
using NordvikManager.Enums;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    public sealed class ListActionsTool : IAgentTool
    {
        public string Name => "list_actions";
        public string Description =>
            "The game's actions (automations from addons or the GM: attacks, checks, spells...) that are switched on, " +
            "with what they do. Run one with run_action by its \"call\" name.";
        public JsonObject InputSchema => AgentArgs.Schema();
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var (response, actions) = await context.Mediator.Send(new GetActionsCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
                flatList = true,
                ExcludeDisabledAddons = true,
            });
            if (response != CommandResponse.Ok || actions == null)
                throw new AgentToolException("The actions can't be listed now.");

            return AgentToolResult.Json(actions
                .Where(a => a.IsEnabled || a.Hook == Hook.None)
                .Select(a => new
                {
                    call = string.IsNullOrEmpty(a.Prefix) ? a.Name : $"{a.Prefix}/{a.Name}",
                    description = AgentJson.Clip(a.Description, 300),
                    runsOn = a.Hook == Hook.None ? null : a.Hook.ToString(),
                }));
        }
    }

    public sealed class RunActionTool : IAgentTool
    {
        public string Name => "run_action";
        public string Description =>
            "Runs one of the game's actions (see list_actions) as your player, with optional arguments " +
            "(text values). It runs on the GM's server; its effects (chat, map, properties) show in the game.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(("name", "string", "The action's call name from list_actions.", true));
                schema["properties"]!["args"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "Arguments for the action, as text values.",
                    ["additionalProperties"] = new JsonObject { ["type"] = "string" },
                };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var name = AgentArgs.RequiredString(args, "name").Trim();
            var actionArgs = new JObject();
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("args", out var given))
            {
                if (given.ValueKind == JsonValueKind.Object)
                    foreach (var item in given.EnumerateObject())
                        actionArgs[item.Name] = item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() : item.Value.GetRawText();
                else if (given.ValueKind != JsonValueKind.Null)
                    throw new AgentToolException("\"args\" must be an object of text values.");
            }

            await context.RunCommandAsync(WebSocketCommandNames.CmdExecuteAction, new JObject
            {
                [WebSocketCommandNames.DataKeyAction] = name,
                [WebSocketCommandNames.DataKeyArgs] = actionArgs,
            });
            return AgentToolResult.Ok($"Started \"{name}\". Its results show in the game (read_chat to see them).");
        }
    }
}
