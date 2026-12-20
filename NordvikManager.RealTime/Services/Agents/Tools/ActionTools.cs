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
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    public sealed class ListActionsTool : IAgentTool
    {
        public string Name => "list_actions";
        public string Description =>
            "The game's actions (automations from addons or the GM: attacks, checks, spells...) that are switched on, " +
            "with what they do. Run one with run_action by its \"call\" name; change one (GM) by its id.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("includeOff", "boolean", "Also the actions that are switched off (GMs edit those too).", false));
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

            var includeOff = AgentArgs.Bool(args, "includeOff");
            return AgentToolResult.Json(actions
                .Where(a => includeOff || a.IsEnabled || a.Hook == Hook.None)
                .Select(a => new
                {
                    id = a.Id,
                    call = string.IsNullOrEmpty(a.Prefix) ? a.Name : $"{a.Prefix}/{a.Name}",
                    off = a.IsEnabled ? (bool?)null : true,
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

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>
    /// Adds an action to the game (GMs and co-GMs: action_add needs Edit on the game), in the
    /// format of the actions guide for AI assistants. It's added switched off: a GM turns a
    /// hooked action on, so an AI can't quietly make something run on every chat message.
    /// </summary>
    public sealed class CreateActionTool : IAgentTool
    {
        public const string GuideUrl = "https://nordvikmanager.xyz/ai/ACTIONS.md";

        private readonly HashSet<string> _stepTypes;

        public CreateActionTool(IEnumerable<NordvikManager.Services.Implementations.ActionSteps.IActionStepDefinition> steps)
        {
            _stepTypes = StepTypes(steps);
        }

        public string Name => "create_action";
        public bool RunsGameOnly => true;
        public bool ChangesGame => true;
        public string Description =>
            "Adds an action (a list of steps the GM's server runs: roll dice, ask a player to pick tokens, " +
            "change properties, post to chat...) to the game. Write it exactly as the guide for AI assistants says: " +
            GuideUrl + " (read it first; never guess a step type or field). The action is added switched off: " +
            "tell the GM to switch it on in Addons > Actions if it has a hook. Run it with run_action.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("name", "string", "Short name, e.g. roll_check.", true),
                    ("prefix", "string", "Groups actions; others call it as prefix/name. Not the key of an installed addon.", false),
                    ("description", "string", "What it does, one line.", false),
                    ("hook", "integer", "When it runs by itself (guide, section 4); 0: only when called by name.", false),
                    ("hookFilter", "string", "Which occurrences of the hook run it, e.g. the chat commands for hook 19.", false));
                schema["properties"]!["content"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "The steps, top to bottom: { \"Type\": \"<step>\", \"Data\": { ... } } as in the guide's section 5.",
                    ["items"] = new JsonObject { ["type"] = "object" },
                };
                ((JsonArray)schema["required"]!).Add("content");
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var name = AgentArgs.RequiredString(args, "name").Trim();
            if (name.Length > 100 || name.Contains('/'))
                throw new AgentToolException("\"name\" is a short name without \"/\" (at most 100 characters).");
            var prefix = AgentArgs.String(args, "prefix")?.Trim() ?? string.Empty;
            if (prefix.Contains('/'))
                throw new AgentToolException("\"prefix\" can't contain \"/\".");

            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("content", out var content))
                throw new AgentToolException("\"content\" must be the list of steps.");
            ValidateContent(content, _stepTypes);

            var processed = await context.RunCommandAsync(WebSocketCommandNames.ActionAdd, new JObject
            {
                ["Name"] = name,
                ["Prefix"] = prefix,
                ["Description"] = AgentArgs.String(args, "description") ?? string.Empty,
                ["Hook"] = AgentArgs.Int(args, "hook", 0, 0, 1000),
                ["HookFilter"] = AgentArgs.String(args, "hookFilter"),
                ["Content"] = Stored(content),
                ["IsEnabled"] = false,
            });

            var call = prefix.Length == 0 ? name : $"{prefix}/{name}";
            return AgentToolResult.Json(new
            {
                id = processed.Data?["id"]?.ToString(),
                call,
                note = "Added switched off. Run it by name with run_action; for its hook to fire, a GM switches it on in Addons > Actions " +
                       "(reopen the panel if it was open).",
            });
        }

        /// <summary>At most this much JSON in an action's steps.</summary>
        public const int MaxContentLength = 100_000;

        /// <summary>A list of known steps, not too long: else an error for the model naming what's wrong.</summary>
        internal static void ValidateContent(JsonElement content, ISet<string> stepTypes)
        {
            if (content.ValueKind != JsonValueKind.Array)
                throw new AgentToolException("\"content\" must be the list of steps.");
            if (content.GetRawText().Length > MaxContentLength)
                throw new AgentToolException($"\"content\" is too long: at most {MaxContentLength / 1000} KB of JSON. Split it into several actions.");
            var unknown = new SortedSet<string>(StringComparer.Ordinal);
            CollectUnknownSteps(content, unknown, stepTypes);
            if (unknown.Count > 0)
                throw new AgentToolException($"Unknown step type(s): {string.Join(", ", unknown)}. Use only the steps in {GuideUrl} (section 5), with their exact casing.");
        }

        /// <summary>The step types an action may use: the steps, and the old types that now run as one of them.</summary>
        internal static HashSet<string> StepTypes(IEnumerable<NordvikManager.Services.Implementations.ActionSteps.IActionStepDefinition> steps) =>
            steps.Select(s => s.Value).Concat(StepAliases.All.Select(a => a.Old)).ToHashSet(StringComparer.Ordinal);

        /// <summary>The steps as stored: old step types (StepAliases) in their new form.</summary>
        internal static string Stored(JsonElement content)
        {
            var steps = JToken.Parse(content.GetRawText());
            return StepAliases.Upgrade(steps) > 0 ? steps.ToString(Newtonsoft.Json.Formatting.None) : content.GetRawText();
        }

        /// <summary>Every { "Type": ..., "Data": ... } object, at any depth (blocks hold steps), must be a known step.</summary>
        private static void CollectUnknownSteps(JsonElement element, ISet<string> unknown, ISet<string> stepTypes)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        CollectUnknownSteps(item, unknown, stepTypes);
                    break;
                case JsonValueKind.Object:
                    if (element.TryGetProperty("Type", out var type) && type.ValueKind == JsonValueKind.String
                        && element.TryGetProperty("Data", out _) && !stepTypes.Contains(type.GetString()!))
                        unknown.Add(type.GetString()!);
                    foreach (var property in element.EnumerateObject())
                        CollectUnknownSteps(property.Value, unknown, stepTypes);
                    break;
            }
        }
    }
}
