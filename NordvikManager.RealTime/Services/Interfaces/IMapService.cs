using System;
using System.Threading.Tasks;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>What a map is set to; only the fields given change.</summary>
    public sealed class MapSettings
    {
        public string? Name { get; set; }
        public int? GridSize { get; set; }
        public bool? GridVisible { get; set; }
        public string? GridColor { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }

        public bool IsEmpty => Name == null && GridSize == null && GridVisible == null && GridColor == null && Width == null && Height == null;
    }

    /// <summary>
    /// Maps and battle map views, shared by the Map and Battle Map View action steps and the AI's map
    /// tools. Every change goes through the lobby as the call's player (<see cref="GameCall"/>); a
    /// wrong input or a refusal throws <see cref="GameRefusedException"/>.
    /// </summary>
    public interface IMapService
    {
        /// <summary>
        /// Adds a map, in a folder of the Maps panel if one is given (made where missing). With an
        /// image (a material's id), the image is the map's background, on the map layer, and the map
        /// takes its size unless one is given.
        /// </summary>
        Task<(Guid Id, string? Name)> CreateAsync(GameCall call, MapSettings settings, string? folder = null, Guid? imageId = null);

        Task UpdateAsync(GameCall call, Guid mapId, MapSettings settings);

        Task DeleteAsync(GameCall call, Guid mapId);

        /// <summary>Switches a battle map view to the map, for everyone.</summary>
        Task ShowAsync(GameCall call, Guid viewId, Guid mapId);

        Task<Guid> CreateViewAsync(GameCall call, string name, Guid mapId);

        Task RenameViewAsync(GameCall call, Guid viewId, string name);

        Task DeleteViewAsync(GameCall call, Guid viewId);
    }
}
