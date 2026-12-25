using NordvikManager.Application.Commands.Soundboard.GetSoundPlayback;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;
using MediatR;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Plays or stops one-shot soundboard sounds, with the events the soundboard panel's buttons send.</summary>
    public class SoundStepDefinition : IActionStepDefinition
    {
        public const string Step = "Sound";

        public string Name => "Sound";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "sound", "audio", "effect", "soundboard", "play", "stop", "silence" };
        public string Category => StepCategories.Sound;
        public string Description => "Plays a soundboard sound (an audio material) once, stops it, or stops every sound, for a player or for everyone.";
        public string? Summary => "{Operation} sound {ResourceId}[ for {Player}]";
        public Type DataType => typeof(SoundStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<SoundStepData>() ?? new SoundStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Play", "Stop", "StopAll");

            var resourceId = Guid.Empty;
            if (operation != "StopAll" && !Guid.TryParse(data.ResourceId?.Trim(), out resourceId))
                throw new ActionProcessException($"{Step}: 'ResourceId' must be a valid resource ID.");

            // Key the id as "resourceId" (never "id"/"parentId") — HandlePostCommand
            // permission-filters the broadcast on those keys, and a Resource may carry
            // per-entity Read rows; this event must reach everyone connected.
            var (command, payload) = operation switch
            {
                "Stop" => (WebSocketCommandNames.SoundStop, (object)new { resourceId }),
                "StopAll" => (WebSocketCommandNames.SoundStopAll, new { }),
                _ => (WebSocketCommandNames.SoundPlay, new
                {
                    resourceId,
                    playedBy = gameLobby.SystemPlayer?.Id,
                    // The GM's volume for this file (no soundboard here).
                    volume = (await mediator.Send(new GetSoundPlaybackCommand { GameId = gameLobby.GameId, ResourceId = resourceId })).Volume,
                }),
            };

            ClientSend.ToPlayerOrAll(gameLobby, new WebSocketCommand
            {
                Command = command,
                Result = WebSocketCommandNames.ResultOk,
                GameId = gameLobby.GameId,
                Data = JToken.FromObject(payload),
            }, data.Player, Step);
        }
    }
}
