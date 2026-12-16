using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Agents.Layouts;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>Layouts (<see cref="ILayoutService"/>): what the Layout step and the AI's layout tools do.</summary>
    public sealed class LayoutService : ILayoutService
    {
        public const int MaxNameLength = 100;

        /// <summary>A preset's spec ("combat", "exploration", "roleplay"), or a refusal naming them.</summary>
        public static JToken Preset(string name) =>
            LayoutBuilder.Presets.TryGetValue(name.Trim().ToLowerInvariant(), out var json)
                ? JToken.Parse(json)
                : throw new GameRefusedException($"Unknown preset \"{name}\": {string.Join(", ", LayoutBuilder.Presets.Keys)}.");

        public async Task<Guid> CreateAsync(GameCall call, string name, JToken spec, Guid? battleMapId, bool makeDefault, bool share,
            Dictionary<string, object>? variables = null)
        {
            name = name?.Trim() ?? "";
            if (name.Length is 0 or > MaxNameLength)
                throw new GameRefusedException($"A layout's name is 1 to {MaxNameLength} characters.");

            var view = await ActiveMap.BattleMapAsync(call.Mediator, call.Lobby, variables, battleMapId?.ToString());
            string value;
            try { value = LayoutBuilder.Build(spec, view?.Id, view?.MapId); }
            catch (LayoutSpecException e) { throw new GameRefusedException(e.Message); }

            var processed = await call.RunAsync(WebSocketCommandNames.LayoutAdd, new JObject
            {
                ["name"] = name,
                ["value"] = value,
                ["default"] = makeDefault,
            });
            var id = Guid.Parse(processed.Data!["id"]!.ToString());
            if (share)
                await ShareAsync(call, id);
            return id;
        }

        public Task ShareAsync(GameCall call, Guid layoutId) =>
            call.RunAsync(WebSocketCommandNames.PermissionsUpdate, new JObject
            {
                ["id"] = layoutId,
                ["entityType"] = "LayoutModel",
                ["permissions"] = new JObject { [Guid.Empty.ToString()] = (int)Permission.Read },
            });

        public async Task ApplyAsync(GameCall call, Guid layoutId)
        {
            await ShareAsync(call, layoutId);
            await call.RunAsync(WebSocketCommandNames.LayoutForceChange, new JValue(layoutId.ToString()));
        }

        public Task SetDefaultAsync(GameCall call, Guid layoutId) =>
            call.RunAsync(WebSocketCommandNames.LayoutUpdate, new JObject
            {
                ["id"] = layoutId,
                ["gameModelId"] = call.GameId,
                ["default"] = true,
            });

        public Task AssignAsync(GameCall call, Guid playerId, Guid? layoutId) =>
            call.RunAsync(WebSocketCommandNames.LayoutAssign, new JObject
            {
                ["playerId"] = playerId,
                ["layoutId"] = layoutId?.ToString(),
            });

        public Task DeleteAsync(GameCall call, Guid layoutId) =>
            call.RunAsync(WebSocketCommandNames.LayoutRemove, new JValue(layoutId.ToString()));
    }
}
