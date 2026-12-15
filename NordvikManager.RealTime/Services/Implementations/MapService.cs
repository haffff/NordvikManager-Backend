using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Resources;
using NordvikManager.Application.Commands.TreeEntry.EnsureFolderPath;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.Helpers;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>
    /// Maps and battle map views (<see cref="IMapService"/>): what the Map and Battle Map View steps and the AI's map tools do.
    /// </summary>
    public sealed class MapService : IMapService
    {
        /// <summary>The Maps panel's folder tree.</summary>
        public const string TreeEntryType = "MapModel";

        public const int MinGridSize = 5, MaxGridSize = 1000;
        public const int MinSize = 100, MaxSize = 20000;
        public const int MaxNameLength = 100;
        /// <summary>A map from an image whose size can't be read, and none given.</summary>
        public const int FallbackWidth = 1920, FallbackHeight = 1080;
        /// <summary>The map layer: the background, under the grid and the tokens.</summary>
        public const int MapLayer = -100;

        /// <summary>The settings, checked: a name trimmed, numbers in range.</summary>
        public static MapSettings Check(MapSettings settings)
        {
            if (settings.Name != null)
            {
                settings.Name = settings.Name.Trim();
                if (settings.Name.Length is 0 or > MaxNameLength)
                    throw new GameRefusedException($"The map's name is 1 to {MaxNameLength} characters.");
            }
            InRange(settings.GridSize, MinGridSize, MaxGridSize, "grid size");
            InRange(settings.Width, MinSize, MaxSize, "width");
            InRange(settings.Height, MinSize, MaxSize, "height");
            if (settings.GridColor != null)
                settings.GridColor = settings.GridColor.Trim();
            return settings;
        }

        private static void InRange(int? value, int min, int max, string what)
        {
            if (value != null && (value < min || value > max))
                throw new GameRefusedException($"The map's {what} is from {min} to {max}.");
        }

        /// <summary>
        /// Adds a map, in a folder of the Maps panel if one is given (made where missing). With an
        /// image (a material's id), the image is the map's background, on the map layer, and the map
        /// takes its size unless one is given.
        /// </summary>
        public async Task<(Guid Id, string? Name)> CreateAsync(GameCall call, MapSettings settings, string? folder = null, Guid? imageId = null)
        {
            Check(settings);
            BackgroundImage? image = imageId != null ? await ReadImageAsync(call, imageId.Value, settings) : null;

            Guid? folderId = null;
            var newFolders = new List<TreeEntryDto>();
            if (!string.IsNullOrWhiteSpace(folder))
            {
                (folderId, newFolders) = await call.Mediator.Send(new EnsureFolderPathCommand
                {
                    GameID = call.GameId,
                    Player = call.Player,
                    EntryType = TreeEntryType,
                    Path = folder,
                });
            }

            var data = new JObject();
            if (folderId != null)
                data["treeParentId"] = folderId;
            var processed = await call.RunAsync(WebSocketCommandNames.MapAdd, data);
            var map = processed.Data as JObject;
            if (!Guid.TryParse((map?["Id"] ?? map?["id"])?.ToString(), out var id))
                throw new GameRefusedException("The map was added, but its id didn't come back.");

            if (newFolders.Count > 0)
                await call.AnnounceFoldersAsync(newFolders, TreeEntryType);

            if (image != null)
                await AddBackgroundAsync(call, id, imageId!.Value, image.Value);

            if (!settings.IsEmpty)
                await UpdateAsync(call, id, settings);
            return (id, settings.Name ?? (map?["Name"] ?? map?["name"])?.ToString());
        }

        public async Task UpdateAsync(GameCall call, Guid mapId, MapSettings settings)
        {
            Check(settings);
            if (settings.IsEmpty)
                throw new GameRefusedException("Nothing to change: give a name, grid size, grid visibility, grid color, width or height.");

            var changes = new JObject { ["id"] = mapId };
            if (settings.Name != null) changes["name"] = settings.Name;
            if (settings.GridSize != null) changes["gridSize"] = settings.GridSize;
            if (settings.GridVisible != null) changes["gridVisible"] = settings.GridVisible;
            if (settings.GridColor != null) changes["gridColor"] = settings.GridColor;
            if (settings.Width != null) changes["width"] = settings.Width;
            if (settings.Height != null) changes["height"] = settings.Height;
            await call.RunAsync(WebSocketCommandNames.SettingsMap, changes);
        }

        public Task DeleteAsync(GameCall call, Guid mapId) =>
            call.RunAsync(WebSocketCommandNames.MapRemove, new JValue(mapId.ToString()));

        /// <summary>Switches a battle map view to the map, for everyone.</summary>
        public Task ShowAsync(GameCall call, Guid viewId, Guid mapId) =>
            call.RunAsync(WebSocketCommandNames.MapChange, new JObject { ["id"] = viewId, ["mapId"] = mapId });

        public async Task<Guid> CreateViewAsync(GameCall call, string name, Guid mapId)
        {
            name = CheckViewName(name);
            var processed = await call.RunAsync(WebSocketCommandNames.BattleMapAdd, new JObject { ["name"] = name, ["mapId"] = mapId });
            if (!Guid.TryParse(processed.Data?["id"]?.ToString(), out var id))
                throw new GameRefusedException("The battle map view was added, but its id didn't come back.");
            return id;
        }

        public Task RenameViewAsync(GameCall call, Guid viewId, string name) =>
            call.RunAsync(WebSocketCommandNames.BattleMapRename, new JObject { ["id"] = viewId, ["name"] = CheckViewName(name) });

        public Task DeleteViewAsync(GameCall call, Guid viewId) =>
            call.RunAsync(WebSocketCommandNames.BattleMapRemove, new JValue(viewId.ToString()));

        private static string CheckViewName(string? name)
        {
            name = name?.Trim() ?? string.Empty;
            if (name.Length is 0 or > MaxNameLength)
                throw new GameRefusedException($"The battle map view's name is 1 to {MaxNameLength} characters.");
            return name;
        }

        private readonly record struct BackgroundImage(int ImageWidth, int ImageHeight, int MapWidth, int MapHeight);

        /// <summary>
        /// The image's own size and the map's: the one given, else the image's (kept in range; one
        /// side given, the other follows the image's proportions). Sets the map's size in the settings.
        /// </summary>
        private static async Task<BackgroundImage> ReadImageAsync(GameCall call, Guid imageId, MapSettings settings)
        {
            var (bytes, _) = await call.Mediator.Send(new GetResourceDataCommand { GameID = call.GameId, Player = call.Player, ID = imageId });
            if (bytes == null || bytes.Length == 0)
                throw new GameRefusedException("There is no material with that image id, or it's empty.");

            if (!ImageSize.TryRead(bytes, out var imageWidth, out var imageHeight))
            {
                if (settings.Width == null && settings.Height == null)
                    throw new GameRefusedException("The material isn't a PNG, JPEG, GIF, WebP or BMP image whose size can be read: give the map's width and height to use it anyway.");
                imageWidth = settings.Width ?? FallbackWidth;
                imageHeight = settings.Height ?? FallbackHeight;
            }

            int mapWidth, mapHeight;
            if (settings.Width != null && settings.Height != null)
                (mapWidth, mapHeight) = (settings.Width.Value, settings.Height.Value);
            else if (settings.Width != null)
                (mapWidth, mapHeight) = (settings.Width.Value, Clamp(Math.Round(imageHeight * (double)settings.Width.Value / imageWidth)));
            else if (settings.Height != null)
                (mapWidth, mapHeight) = (Clamp(Math.Round(imageWidth * (double)settings.Height.Value / imageHeight)), settings.Height.Value);
            else
            {
                // Too big or too small: scaled into range, keeping its proportions where it can.
                var longest = Math.Max(imageWidth, imageHeight);
                var shortest = Math.Min(imageWidth, imageHeight);
                var scale = longest > MaxSize ? MaxSize / (double)longest
                    : shortest < MinSize ? MinSize / (double)shortest
                    : 1.0;
                (mapWidth, mapHeight) = (Clamp(Math.Round(imageWidth * scale)), Clamp(Math.Round(imageHeight * scale)));
            }

            settings.Width = mapWidth;
            settings.Height = mapHeight;
            return new BackgroundImage(imageWidth, imageHeight, mapWidth, mapHeight);
        }

        private static int Clamp(double value) => (int)Math.Clamp(value, MinSize, MaxSize);

        /// <summary>The image as a fabric image filling the map, as one dropped from the Materials panel is
        /// saved: the client finds its picture by resourceId.</summary>
        private static Task AddBackgroundAsync(GameCall call, Guid mapId, Guid imageId, BackgroundImage image)
        {
            var obj = new JObject
            {
                ["type"] = "image",
                ["left"] = 0,
                ["top"] = 0,
                ["originX"] = "left",
                ["originY"] = "top",
                ["width"] = image.ImageWidth,
                ["height"] = image.ImageHeight,
                ["scaleX"] = image.MapWidth / (double)image.ImageWidth,
                ["scaleY"] = image.MapHeight / (double)image.ImageHeight,
                ["resourceId"] = imageId,
                ["mapId"] = mapId,
                ["layer"] = MapLayer,
            };
            return call.RunAsync(WebSocketCommandNames.ElementAdd, new JObject
            {
                ["object"] = obj.ToString(Formatting.None),
                ["mapId"] = mapId,
                ["layer"] = MapLayer,
            });
        }
    }
}
