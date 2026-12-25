using MediatR;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>A panel's folders, through IFolderService (shared with the AI's folders tool).</summary>
    public class FolderStepDefinition : IActionStepDefinition
    {
        public const string Step = "Folder";
        public const int MaxIds = 500;

        private readonly IFolderService folders;

        public FolderStepDefinition(IFolderService folders) => this.folders = folders;

        public string Name => "Folder";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "folder", "organise", "organize", "sort into", "file", "move to folder", "rename folder", "tree" };
        public string Category => StepCategories.Data;
        public string Description => "Makes, renames, moves or deletes a folder of a panel (Cards, Templates, Materials, Maps, Playlists...), " +
            "or files cards, materials, maps... into one, as dragging in the panel does. It runs as the game itself.";
        public string? Summary => "{Operation} {Panel} folder[ {Path}][ {Ids}][ into {Folder}][ → {Name}][ into {MoveTo}][ → {Output}]";
        public Type DataType => typeof(FolderStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<FolderStepData>() ?? new FolderStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Create", "File", "Rename", "Move", "Delete");
            var entryType = FolderPanels.EntryType(string.IsNullOrWhiteSpace(data.Panel) ? "cards" : data.Panel)
                ?? throw new ActionProcessException($"{Step}: 'Panel' is {FolderPanels.Help}");
            var call = GameCall.AsSystem(mediator, gameLobby);

            switch (operation)
            {
                case "Create":
                {
                    var (id, _) = await folders.CreateAsync(call, entryType, Required("Path", data.Path));
                    if (!string.IsNullOrWhiteSpace(data.Output))
                        variables[data.Output] = id.ToString();
                    break;
                }
                case "File":
                    await folders.FileAsync(call, entryType, ParseIds(data.Ids), data.Folder);
                    break;
                case "Rename":
                    await folders.UpdateAsync(call, entryType, Required("Path", data.Path), Required("Name", data.Name), null);
                    break;
                case "Move":
                    await folders.UpdateAsync(call, entryType, Required("Path", data.Path), null,
                        string.IsNullOrWhiteSpace(data.MoveTo) ? "/" : data.MoveTo);
                    break;
                default: // Delete
                {
                    var path = Required("Path", data.Path);
                    await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, $"the folder '{path}'");
                    await folders.DeleteAsync(call, entryType, path);
                    break;
                }
            }
        }

        private static string Required(string field, string? value) =>
            string.IsNullOrWhiteSpace(value) ? throw new ActionProcessException($"{Step}: '{field}' is required.") : value;

        /// <summary>
        /// Ids separated by commas (or spaces, new lines), or a list: a JSON array of ids or of
        /// objects with an id (what Find stores).
        /// </summary>
        public static List<Guid> ParseIds(string? text)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text))
                throw new ActionProcessException($"{Step}: 'Ids' is required.");

            IEnumerable<string> items;
            if (text.StartsWith('[') || text.StartsWith('{'))
            {
                JToken parsed;
                try { parsed = JToken.Parse(text); }
                catch (Newtonsoft.Json.JsonException) { throw new ActionProcessException($"{Step}: 'Ids' is not a valid list."); }
                var list = parsed as JArray ?? new JArray(parsed);
                items = list.Select(item => item is JObject obj
                    ? (obj.Property("id", StringComparison.OrdinalIgnoreCase)?.Value.ToString() ?? "")
                    : item.ToString());
            }
            else
            {
                items = text.Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            }

            var ids = items.Select(item => Guid.TryParse(item.Trim(), out var id)
                ? id
                : throw new ActionProcessException($"{Step}: 'Ids': '{FolderTree.Clip(item, 60)}' is not an id.")).ToList();
            if (ids.Count == 0)
                throw new ActionProcessException($"{Step}: 'Ids' is required.");
            if (ids.Count > MaxIds)
                throw new ActionProcessException($"{Step}: at most {MaxIds} at a time.");
            return ids;
        }
    }
}
