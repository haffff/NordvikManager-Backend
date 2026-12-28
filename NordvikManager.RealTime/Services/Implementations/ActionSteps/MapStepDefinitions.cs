using MediatR;
using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Interfaces;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>A step that does one of several things to one kind of thing, picked by its Operation.</summary>
    internal static class StepOperation
    {
        /// <summary>The operation, in its own casing; empty is the first (the field's default).</summary>
        public static string Parse(string step, string? given, params string[] operations)
        {
            if (string.IsNullOrWhiteSpace(given))
                return operations[0];
            return operations.FirstOrDefault(o => string.Equals(o, given.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ActionProcessException($"{step}: 'Operation' is {string.Join(", ", operations.Take(operations.Length - 1))} or {operations[^1]}, not '{given}'.");
        }

        public static int? Int(string step, string argument, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : (int)Math.Round(ElementStepHelper.ParseNumber(step, argument, value));

        public static bool? Bool(string step, string argument, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : ElementStepHelper.ParseBool(step, argument, value);

        public static Guid? Guid(string step, string argument, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : ElementStepHelper.ParseGuid(step, argument, value);

        public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public class MapStepDefinition : IActionStepDefinition
    {
        public const string Step = "Map";

        private readonly IMapService maps;

        public MapStepDefinition(IMapService maps) => this.maps = maps;

        public string Name => "Map";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "new map", "scene", "background", "landscape", "battlemap", "show map", "switch map", "change map", "grid", "delete map" };
        public string Category => StepCategories.Map;
        public string Description => "Creates a map (from an image, as its background, if you like), changes its name, size or grid, deletes it, " +
            "or shows it to everyone in a battle map view. It runs as the game itself: put Require Permission before a Delete players can start.";
        public string? Summary => "{Operation} map[ {Name}][ {MapId}][ from {ImageId}][ → {Output}]";
        public Type DataType => typeof(MapStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<MapStepData>() ?? new MapStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Create", "Update", "Delete", "Show");
            var call = GameCall.AsSystem(mediator, gameLobby);

            switch (operation)
            {
                case "Create":
                {
                    var imageId = StepOperation.Guid(Step, "ImageId", data.ImageId);
                    var (id, _) = await maps.CreateAsync(call, Settings(data), StepOperation.Text(data.Folder), imageId);
                    if (!string.IsNullOrWhiteSpace(data.Output))
                        variables[data.Output] = id.ToString();
                    break;
                }
                case "Update":
                {
                    var settings = Settings(data);
                    if (settings.IsEmpty)
                        throw new ActionProcessException($"{Step}: nothing to change: give Name, Width, Height, GridSize, GridVisible or GridColor.");
                    var mapId = await ActiveMap.MapIdAsync(mediator, gameLobby, variables, Step, data.MapId);
                    await maps.UpdateAsync(call, mapId, settings);
                    break;
                }
                case "Delete":
                {
                    var deleted = ElementStepHelper.ParseGuid(Step, "MapId", data.MapId);
                    await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, "a map, with everything on it");
                    await maps.DeleteAsync(call, deleted);
                    break;
                }
                default: // Show
                {
                    var mapId = ElementStepHelper.ParseGuid(Step, "MapId", data.MapId);
                    var viewId = (await ActiveMap.BattleMapAsync(mediator, gameLobby, variables, data.BattleMapId))?.Id
                        ?? throw new ActionProcessException($"{Step}: the game has no battle map view to show the map in.");
                    await maps.ShowAsync(call, viewId, mapId);
                    break;
                }
            }
        }

        private static MapSettings Settings(MapStepData data) => new()
        {
            Name = StepOperation.Text(data.Name),
            Width = StepOperation.Int(Step, "Width", data.Width),
            Height = StepOperation.Int(Step, "Height", data.Height),
            GridSize = StepOperation.Int(Step, "GridSize", data.GridSize),
            GridVisible = StepOperation.Bool(Step, "GridVisible", data.GridVisible),
            GridColor = StepOperation.Text(data.GridColor),
        };
    }

    public class BattleMapViewStepDefinition : IActionStepDefinition
    {
        public const string Step = "BattleMapView";

        private readonly IMapService maps;

        public BattleMapViewStepDefinition(IMapService maps) => this.maps = maps;

        public string Name => "Battle Map View";
        public string Value => Step;
        public IReadOnlyList<string> Keywords => new[] { "battlemap", "view", "battle map panel", "rename view" };
        public string Category => StepCategories.Map;
        public string Description => "Creates, renames or deletes a battle map view: a Battlemap panel in layouts, showing one map at a time. " +
            "Switch the map it shows with the Map step's Show. It runs as the game itself: put Require Permission before a Delete players can start.";
        public string? Summary => "{Operation} battle map view[ {Name}][ {BattleMapId}][ → {Output}]";
        public Type DataType => typeof(BattleMapViewStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var data = step.Data.ToObject<BattleMapViewStepData>() ?? new BattleMapViewStepData();
            var operation = StepOperation.Parse(Step, data.Operation, "Create", "Rename", "Delete");
            var call = GameCall.AsSystem(mediator, gameLobby);

            switch (operation)
            {
                case "Create":
                {
                    var mapId = await ActiveMap.MapIdAsync(mediator, gameLobby, variables, Step, data.MapId);
                    var id = await maps.CreateViewAsync(call, data.Name ?? string.Empty, mapId);
                    if (!string.IsNullOrWhiteSpace(data.Output))
                        variables[data.Output] = id.ToString();
                    break;
                }
                case "Rename":
                {
                    var viewId = StepOperation.Guid(Step, "BattleMapId", data.BattleMapId)
                        ?? (await ActiveMap.BattleMapAsync(mediator, gameLobby, variables, null))?.Id
                        ?? throw new ActionProcessException($"{Step}: the game has no battle map view to rename.");
                    await maps.RenameViewAsync(call, viewId, data.Name ?? string.Empty);
                    break;
                }
                default: // Delete
                {
                    var viewId = ElementStepHelper.ParseGuid(Step, "BattleMapId", data.BattleMapId);
                    await DeleteConfirmation.EnsureAsync(mediator, gameLobby, variables, Step, "a battle map view");
                    await maps.DeleteViewAsync(call, viewId);
                    break;
                }
            }
        }
    }
}
