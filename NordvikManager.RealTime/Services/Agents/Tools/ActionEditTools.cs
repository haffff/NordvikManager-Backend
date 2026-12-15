using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Actions.GetActions;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.Enums;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    internal static class AgentActions
    {
        public static async Task<ActionDto> GetAsync(AgentToolContext context, Guid id)
        {
            var (response, action) = await context.Mediator.Send(new GetActionByIdCommand { GameId = context.GameId, Player = context.Call.Actor, Id = id });
            if (response != CommandResponse.Ok || action == null)
                throw new AgentToolException("There is no such action, or you can't see it (list_actions with includeOff lists them with their ids).");
            return action;
        }

        /// <summary>action_update overwrites every field: send the whole action, its rights untouched.</summary>
        public static Task SaveAsync(AgentToolContext context, ActionDto action)
        {
            action.Permission = null;
            action.GenericPermission = null;
            action.GmPermission = null;
            return context.RunCommandAsync(WebSocketCommandNames.ActionUpdate, JObject.FromObject(action, PropertyListStepHelper.CamelSerializer));
        }

        public static string Call(ActionDto action) => string.IsNullOrEmpty(action.Prefix) ? action.Name : $"{action.Prefix}/{action.Name}";
    }

    public sealed class UpdateActionTool : IAgentTool
    {
        private readonly HashSet<string> _stepTypes;

        public UpdateActionTool(IEnumerable<IActionStepDefinition> steps)
        {
            _stepTypes = CreateActionTool.StepTypes(steps);
        }

        public string Name => "update_action";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public string Description =>
            "Changes an action: its name, description, hook or steps (written as " + CreateActionTool.GuideUrl +
            " says). Only what you give changes. Its id comes from list_actions or create_action. Changing the hook, " +
            "its filter or the steps of an action that's on switches it off: enable_action turns it back on, only when " +
            "the user asked for it.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("actionId", "string", "The action's id.", true),
                    ("name", "string", "New short name.", false),
                    ("description", "string", "New description.", false),
                    ("hook", "integer", "When it runs by itself (guide, section 4); 0: only when called by name.", false),
                    ("hookFilter", "string", "Which occurrences of the hook run it.", false));
                schema["properties"]!["content"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "The new steps, replacing all of them.",
                    ["items"] = new JsonObject { ["type"] = "object" },
                };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "actionId", required: true)!.Value;
            string? content = null;
            if (args.TryGetProperty("content", out var given) && given.ValueKind != JsonValueKind.Null)
            {
                CreateActionTool.ValidateContent(given, _stepTypes);
                content = CreateActionTool.Stored(given);
            }
            var name = AgentArgs.String(args, "name")?.Trim();
            if (name != null && (name.Length is 0 or > 100 || name.Contains('/')))
                throw new AgentToolException("\"name\" is a short name without \"/\" (at most 100 characters).");
            var description = AgentArgs.String(args, "description");
            var hookFilter = AgentArgs.String(args, "hookFilter");
            var hook = UpdateElementTool.Has(args, "hook") ? AgentArgs.Int(args, "hook", 0, 0, 1000) : (int?)null;
            if (content == null && name == null && description == null && hookFilter == null && hook == null)
                throw new AgentToolException("Nothing to change.");

            var action = await AgentActions.GetAsync(context, id);
            // What runs, and when, changing on an action that's on would run the new steps at once with nobody
            // having looked at them: switched off, as create_action makes them.
            var whatRunsChanges =
                (content != null && content != action.Content) ||
                (hook != null && (Hook)hook.Value != action.Hook) ||
                (hookFilter != null && hookFilter != (action.HookFilter ?? string.Empty));
            var switchedOff = whatRunsChanges && action.IsEnabled;
            if (content != null) action.Content = content;
            if (name != null) action.Name = name;
            if (description != null) action.Description = description;
            if (hook != null) action.Hook = (Hook)hook.Value;
            if (hookFilter != null) action.HookFilter = hookFilter;
            if (switchedOff) action.IsEnabled = false;
            await AgentActions.SaveAsync(context, action);
            return AgentToolResult.Json(new
            {
                id,
                call = AgentActions.Call(action),
                enabled = action.IsEnabled,
                note = switchedOff
                    ? "Its hook or steps changed, so it's switched off now: enable_action turns it back on, if the user wants it running."
                    : null,
            });
        }
    }

    public sealed class EnableActionTool : IAgentTool
    {
        public string Name => "enable_action";
        public bool ChangesGame => true;
        public string Description =>
            "GM only. Switches an action on or off. An action with a hook runs by itself only while it's on, so only switch " +
            "one on when the user asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("actionId", "string", "The action's id.", true),
            ("enabled", "boolean", "On (true) or off (false).", true));
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "actionId", required: true)!.Value;
            if (!UpdateElementTool.Has(args, "enabled"))
                throw new AgentToolException("\"enabled\" is required.");
            var enabled = AgentArgs.Bool(args, "enabled");

            var action = await AgentActions.GetAsync(context, id);
            if (action.IsEnabled == enabled)
                return AgentToolResult.Ok(enabled ? "It's already on." : "It's already off.");
            action.IsEnabled = enabled;
            await AgentActions.SaveAsync(context, action);
            return AgentToolResult.Ok($"\"{AgentActions.Call(action)}\" is {(enabled ? "on" : "off")}.");
        }
    }

    public sealed class DeleteActionTool : IAgentTool
    {
        public string Name => "delete_action";
        public bool ChangesGame => true;
        public string Description =>
            "GM only (Remove on the action). Deletes an action. Ask first unless the user clearly asked for it.";
        public JsonObject InputSchema => AgentArgs.Schema(("actionId", "string", "The action's id.", true));
        public bool ReadOnly => false;
        public bool Destructive => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "actionId", required: true)!.Value;
            await context.RunCommandAsync(WebSocketCommandNames.ActionRemove, new JValue(id.ToString()));
            return AgentToolResult.Ok("Deleted.");
        }
    }
}
