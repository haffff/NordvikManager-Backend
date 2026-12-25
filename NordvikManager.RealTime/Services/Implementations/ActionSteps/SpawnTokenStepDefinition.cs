using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>
    /// Places a token on a map from the server, with nobody's browser involved (hooks, the GM
    /// away): built like the client builds one (BuildTokenCommand), added through element_add
    /// as the system player so everyone sees it and the hooks fire.
    /// </summary>
    public class SpawnTokenStepDefinition : IActionStepDefinition
    {
        private readonly IElementService elements;

        public SpawnTokenStepDefinition(IElementService elements) => this.elements = elements;

        public string Name => "Spawn Token";
        public string Value => "SpawnToken";
        public IReadOnlyList<string> Keywords => new[] { "place", "token", "monster", "summon", "put on map", "creature" };
        public string Category => StepCategories.Map;
        public string Description => "Places a token of a card (or from a token file) on a map. Works from hooks too: no player's browser is needed.";
        public string? Summary => "Place a token[ of {CardId}][ {Token}] at {X}, {Y}[ → {Output}]";
        public Type DataType => typeof(SpawnTokenStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<SpawnTokenStepData>()!;
            var mapId = await ActiveMap.MapIdAsync(mediator, gameLobby, variables, "SpawnToken", data.MapId);

            var source = new TokenSource(
                string.IsNullOrWhiteSpace(data.CardId) ? null : ElementStepHelper.ParseGuid("SpawnToken", "CardId", data.CardId),
                data.Token,
                data.Image,
                MapShape.Number("SpawnToken", data.X, "X", 0),
                MapShape.Number("SpawnToken", data.Y, "Y", 0));
            var (id, _) = await elements.SpawnTokenAsync(GameCall.AsSystem(mediator, gameLobby), mapId, source);

            if (!string.IsNullOrWhiteSpace(data.Output))
                variables[data.Output] = id;
        }
    }
}
