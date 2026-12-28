using NordvikManager.Application.Commands.Resources;
using NordvikManager.Application.Commands.Resources.SetResource;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using MediatR;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Saves, updates, reads or deletes a text material by key (or id), as the System player.</summary>
    public class MaterialStepDefinition : IActionStepDefinition
    {
        public const string Step = "Material";

        public string Name => "Material";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "resource", "text", "file", "save", "store", "config", "json", "read material", "delete material" };
        public string Category => StepCategories.Data;
        public string Description => "Saves text as a material under a unique key (overwriting it if the key exists), updates a material's text, " +
            "reads one (by key or ID) into a variable, or permanently deletes one with its tree entries.";
        public string? Summary => "{Operation} material[ {Key}][ {ResourceId}][ → {OutputVariable}]";
        public Type DataType => typeof(MaterialStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<MaterialStepData>() ?? new MaterialStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Save", "Update", "Read", "Delete");
            var system = new PlayerDTO { Id = gameLobby.SystemPlayer.Id, Name = gameLobby.SystemPlayer.Name };

            if (operation == "Save")
            {
                if (string.IsNullOrWhiteSpace(data.Key))
                    throw new ActionProcessException($"{Step}: 'Key' is required.");

                var id = await mediator.Send(new SetResourceCommand
                {
                    GameId = gameLobby.GameId,
                    Player = system,
                    Key = data.Key,
                    Name = data.Name ?? data.Key,
                    Data = Encoding.UTF8.GetBytes(data.Content ?? string.Empty),
                    MimeType = data.MimeType,
                    ParentFolder = data.FolderId,
                });

                if (!string.IsNullOrWhiteSpace(data.OutputVariable))
                    variables[data.OutputVariable] = id.ToString();
                return;
            }

            if (string.IsNullOrWhiteSpace(data.Key) && string.IsNullOrWhiteSpace(data.ResourceId))
                throw new ActionProcessException($"{Step}: 'Key' or 'ResourceId' is required.");
            Guid.TryParse(data.ResourceId, out var resourceId);

            switch (operation)
            {
                case "Update":
                {
                    // As Update Resource always did: without a Key, the ResourceId is the key.
                    var key = !string.IsNullOrWhiteSpace(data.Key) ? data.Key : data.ResourceId;
                    await mediator.Send(new SetResourceCommand
                    {
                        GameId = gameLobby.GameId,
                        Player = system,
                        Key = key,
                        Name = key,
                        Data = Encoding.UTF8.GetBytes(data.Content ?? string.Empty),
                        MimeType = data.MimeType,
                    });
                    break;
                }
                case "Read":
                {
                    if (string.IsNullOrWhiteSpace(data.OutputVariable))
                        throw new ActionProcessException($"{Step}: 'OutputVariable' is required.");

                    var (bytes, _) = await mediator.Send(new GetResourceDataCommand
                    {
                        GameID = gameLobby.GameId,
                        Player = system,
                        Key = data.Key,
                        ID = resourceId == Guid.Empty ? null : resourceId,
                    });
                    if (bytes == null)
                        throw new ActionProcessException($"{Step}: no material found with key='{data.Key}' id='{data.ResourceId}'.");

                    variables[data.OutputVariable] = Encoding.UTF8.GetString(bytes);
                    break;
                }
                default: // Delete
                    await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, "a material");
                    await mediator.Send(new RemoveResourceCommand
                    {
                        GameId = gameLobby.GameId,
                        Player = system,
                        System = true,
                        Key = data.Key,
                        ID = resourceId == Guid.Empty ? null : resourceId,
                    });
                    break;
            }
        }
    }
}
