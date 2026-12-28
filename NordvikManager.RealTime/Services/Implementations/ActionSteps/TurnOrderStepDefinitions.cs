using NordvikManager.Application.Commands.BattleMap;
using NordvikManager.Application.Commands.TurnOrder;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using NordvikManager.WebSockets.Handlers;
using MediatR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// Everything an action does to a map's turn order: what changes it is ITurnOrderService's (shared
    /// with the AI's turn order tools), run as the System player through the lobby.
    /// </summary>
    public class TurnOrderStepDefinition : IActionStepDefinition
    {
        public const string Step = "TurnOrder";

        private readonly ITurnOrderService turnOrder;

        public TurnOrderStepDefinition(ITurnOrderService turnOrder) => this.turnOrder = turnOrder;

        public string Name => "Turn Order";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "initiative", "turn", "round", "combat", "next turn", "previous turn", "sort", "reset", "clear" };
        public string Category => StepCategories.TurnOrder;
        public string Description => "Adds a token (or a free entry, by name) to a map's turn order (the first entry starts round 1), removes one " +
            "(if it was its turn, the turn passes on), sets or clears an entry's initiative, passes the turn on or back, sorts by initiative " +
            "(highest first; entries without one go last), starts round 1 again or clears it, or reads it (hidden entries too) into a variable.";
        public string? Summary => "Turn order: {Operation}[ {ElementId}][ {EntryId}][ {Name}][ initiative {Initiative}][ → {Output}][ → {Result}]";
        public Type DataType => typeof(TurnOrderStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<TurnOrderStepData>() ?? new TurnOrderStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Add", "Remove", "Initiative", "Next", "Previous", "Sort", "Reset", "Get");

            switch (operation)
            {
                case "Add":
                {
                    var entry = new TurnOrderEntryInput
                    {
                        ElementId = TurnOrderStepHelper.OptionalGuid(Step, nameof(data.ElementId), data.ElementId),
                        Name = string.IsNullOrWhiteSpace(data.Name) ? null : data.Name,
                        Initiative = TurnOrderStepHelper.OptionalNumber(Step, nameof(data.Initiative), data.Initiative),
                        Hidden = TurnOrderStepHelper.Flag(data.Hidden),
                    };
                    if (entry.ElementId == null && entry.Name == null)
                        throw new ActionProcessException($"{Step}: give an 'ElementId' (a token) or a 'Name' (a free entry).");

                    var notice = await Change(new TurnOrderCommand { Operation = TurnOrderOperation.Add, Entries = new() { entry } });
                    if (!string.IsNullOrWhiteSpace(data.Output))
                        variables[data.Output] = notice.AddedEntryIds.FirstOrDefault().ToString();
                    break;
                }
                case "Remove":
                {
                    var (entryId, elementId) = TurnOrderStepHelper.EntryOrToken(Step, data.EntryId, data.ElementId);
                    await Change(new TurnOrderCommand
                    {
                        Operation = TurnOrderOperation.Remove,
                        EntryIds = entryId.HasValue ? new() { entryId.Value } : null,
                        ElementIds = elementId.HasValue ? new() { elementId.Value } : null,
                    });
                    break;
                }
                case "Initiative":
                {
                    var (entryId, elementId) = TurnOrderStepHelper.EntryOrToken(Step, data.EntryId, data.ElementId);
                    var initiative = TurnOrderStepHelper.OptionalNumber(Step, nameof(data.Initiative), data.Initiative);
                    await Change(new TurnOrderCommand
                    {
                        Operation = TurnOrderOperation.Update,
                        EntryId = entryId,
                        ElementId = elementId,
                        Initiative = initiative,
                        ClearInitiative = initiative == null,
                        SortAfter = TurnOrderStepHelper.Flag(data.Sort) == true,
                    });
                    break;
                }
                case "Next":
                    await Change(new TurnOrderCommand { Operation = TurnOrderOperation.Advance, Direction = 1 });
                    break;
                case "Previous":
                    await Change(new TurnOrderCommand { Operation = TurnOrderOperation.Advance, Direction = -1 });
                    break;
                case "Sort":
                    await Change(new TurnOrderCommand { Operation = TurnOrderOperation.Sort });
                    break;
                case "Reset":
                    await Change(new TurnOrderCommand { Operation = TurnOrderOperation.Reset, Clear = TurnOrderStepHelper.Flag(data.Clear) == true });
                    break;
                default: // Get
                {
                    if (string.IsNullOrWhiteSpace(data.Result))
                        throw new ActionProcessException($"{Step}: 'Result' is required.");
                    var mapId = await ActiveMap.MapIdAsync(mediator, gameLobby, variables, Step, data.MapId);
                    variables[data.Result] = await mediator.Send(new GetTurnOrderCommand
                    {
                        GameId = gameLobby.GameId,
                        MapId = mapId,
                        Player = gameLobby.SystemPlayer,
                    });
                    break;
                }
            }

            Task<TurnOrderNotice> Change(TurnOrderCommand command) =>
                TurnOrderStepHelper.RunAsync(turnOrder, mediator, gameLobby, variables, Step, data.MapId, command);
        }
    }

    internal static class TurnOrderStepHelper
    {
        /// <summary>Changes the turn order of the map given (else the shown one) as the System player (ITurnOrderService).</summary>
        public static async Task<TurnOrderNotice> RunAsync(ITurnOrderService turnOrder, IMediator mediator, GameLobby gameLobby, Dictionary<string, object> variables, string step, string? mapIdText, TurnOrderCommand command)
        {
            var mapId = await ActiveMap.MapIdAsync(mediator, gameLobby, variables, step, mapIdText);
            return await turnOrder.ChangeAsync(GameCall.AsSystem(mediator, gameLobby), mapId, command);
        }

        public static Guid? OptionalGuid(string step, string argument, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : ElementStepHelper.ParseGuid(step, argument, value);

        public static double? OptionalNumber(string step, string argument, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : ElementStepHelper.ParseNumber(step, argument, value);

        public static bool? Flag(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : bool.TryParse(value.Trim(), out var flag) ? flag : value.Trim() == "1";

        public static (Guid? EntryId, Guid? ElementId) EntryOrToken(string step, string? entryId, string? elementId)
        {
            var entry = OptionalGuid(step, "EntryId", entryId);
            var token = entry == null ? OptionalGuid(step, "ElementId", elementId) : null;
            if (entry == null && token == null)
                throw new ActionProcessException($"{step}: give an 'EntryId' or an 'ElementId'.");
            return (entry, token);
        }
    }
}
