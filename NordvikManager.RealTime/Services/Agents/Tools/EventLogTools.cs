using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>
    /// The game's event log (the Event Log panel: actions run, refusals, addon and AI activity,
    /// errors), for who runs the game, as api/Addon/EventLog. It lives in the running game only.
    /// </summary>
    public sealed class ReadEventLogTool : IAgentTool
    {
        public const int MaxListed = 200;

        public string Name => "read_event_log";
        public bool ReadOnly => true;
        public string Description =>
            "Reads the game's event log, as the Event Log panel shows it: what actions ran and why some failed, what " +
            "addons and AIs did, errors. Newest last. Narrow it by level (Info, Warning, Error), category (e.g. Action, " +
            "Addon, AI), or text; sinceId (an entry's id) gives only what came after it. Only who runs the game; the log " +
            "keeps the running session's last 500 entries.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("level", "string", "Only this level: Info, Warning or Error (case ignored).", false),
            ("category", "string", "Only this category, e.g. Action, Addon, AI (case ignored).", false),
            ("search", "string", "Only entries whose message or player contains this (case ignored).", false),
            ("sinceId", "string", "Only entries after this one.", false),
            ("limit", "integer", $"How many of the newest to return (1-{MaxListed}, default 50).", false));

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            await AgentPermissions.RequireRunsGameAsync(context);
            var lobby = context.Lobby ?? throw new AgentToolException("The game isn't running, so it has no event log now.");

            var level = AgentArgs.String(args, "level")?.Trim();
            var category = AgentArgs.String(args, "category")?.Trim();
            var search = AgentArgs.String(args, "search")?.Trim();
            var since = AgentArgs.Guid(args, "sinceId");
            var limit = AgentArgs.Int(args, "limit", 50, 1, MaxListed);

            var all = lobby.EventLog.GetEntries(since);
            var matching = all
                .Where(e => string.IsNullOrEmpty(level) || e.Level.Equals(level, StringComparison.OrdinalIgnoreCase))
                .Where(e => string.IsNullOrEmpty(category) || e.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                .Where(e => string.IsNullOrEmpty(search)
                    || e.Message.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (e.Player?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
                .ToList();
            var shown = matching.Skip(Math.Max(0, matching.Count - limit)).ToList();

            return AgentToolResult.Json(new
            {
                total = matching.Count,
                shown = shown.Count,
                categories = all.Select(e => e.Category).Distinct().OrderBy(c => c).ToList(),
                entries = shown.Select(e => new
                {
                    id = e.Id,
                    time = e.Timestamp.ToString("u"),
                    level = e.Level,
                    category = e.Category,
                    player = e.Player,
                    message = AgentJson.Clip(e.Message, 500),
                    details = e.Details == null ? null : AgentJson.Clip(e.Details, 300),
                }),
            });
        }
    }
}
