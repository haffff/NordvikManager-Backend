using MediatR;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Layouts (arrangements of panels), through ILayoutService (shared with the AI's layout tools).</summary>
    public class LayoutStepDefinition : IActionStepDefinition
    {
        public const string Step = "Layout";

        private readonly ILayoutService layouts;

        public LayoutStepDefinition(ILayoutService layouts) => this.layouts = layouts;

        public string Name => "Layout";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "layout", "panels", "arrangement", "battle mode", "combat layout", "switch layout", "default layout" };
        public string Category => StepCategories.Screen;
        public string Description => "Creates a layout (an arrangement of panels) from a preset or a spec, switches everyone to one now, " +
            "makes one the layout players get on joining (or one player's own), or deletes one. It runs as the game itself.";
        public string? Summary => "{Operation} layout[ {Name}][ {LayoutId}][ for {PlayerId}][ → {Output}]";
        public Type DataType => typeof(LayoutStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<LayoutStepData>() ?? new LayoutStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Create", "Apply", "Default", "Delete");
            var call = GameCall.AsSystem(mediator, gameLobby);

            switch (operation)
            {
                case "Create":
                {
                    if (string.IsNullOrWhiteSpace(data.Name))
                        throw new ActionProcessException($"{Step}: 'Name' is required.");
                    var id = await layouts.CreateAsync(call, data.Name, Spec(data), StepOperation.Guid(Step, "BattleMapId", data.BattleMapId),
                        data.MakeDefault, data.Share, variables);
                    if (!string.IsNullOrWhiteSpace(data.Output))
                        variables[data.Output] = id.ToString();
                    break;
                }
                case "Apply":
                    await layouts.ApplyAsync(call, ElementStepHelper.ParseGuid(Step, "LayoutId", data.LayoutId!));
                    break;
                case "Default":
                    if (StepOperation.Guid(Step, "PlayerId", data.PlayerId) is { } playerId)
                        await layouts.AssignAsync(call, playerId, StepOperation.Guid(Step, "LayoutId", data.LayoutId));
                    else
                        await layouts.SetDefaultAsync(call, ElementStepHelper.ParseGuid(Step, "LayoutId", data.LayoutId!));
                    break;
                default: // Delete
                {
                    var layoutId = ElementStepHelper.ParseGuid(Step, "LayoutId", data.LayoutId!);
                    await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, "a layout");
                    await layouts.DeleteAsync(call, layoutId);
                    break;
                }
            }
        }

        private static JToken Spec(LayoutStepData data)
        {
            var preset = string.IsNullOrWhiteSpace(data.Preset) ? "combat" : data.Preset.Trim();
            if (!preset.Equals("custom", StringComparison.OrdinalIgnoreCase))
                return LayoutService.Preset(preset);
            if (string.IsNullOrWhiteSpace(data.Spec))
                throw new ActionProcessException($"{Step}: 'Spec' is required for a custom layout.");
            try { return JToken.Parse(data.Spec); }
            catch (Newtonsoft.Json.JsonException) { throw new ActionProcessException($"{Step}: 'Spec' is not valid JSON."); }
        }
    }
}
