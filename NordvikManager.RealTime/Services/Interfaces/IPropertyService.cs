using System;
using System.Threading.Tasks;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>How a property is set.</summary>
    public sealed class PropertyWrite
    {
        /// <summary>The kind of entity it belongs to (CardModel, ElementModel, MapModel, GameModel), when known.</summary>
        public string? EntityName { get; init; }
        /// <summary>Make it protected: its value never goes out to clients, and only actions change it. A protected one stays so.</summary>
        public bool Protect { get; init; }
        /// <summary>Refuse to change a protected property (a player's or an AI's change: those are the game's actions').</summary>
        public bool RefuseProtected { get; init; }
    }

    /// <summary>
    /// Properties of cards, elements, maps and the game, shared by the property action steps and the
    /// AI's property tools. Changes go through the lobby as the call's player (<see cref="GameCall"/>),
    /// so clients get the broadcast and property hooks fire; a refusal throws <see cref="GameRefusedException"/>.
    /// </summary>
    public interface IPropertyService
    {
        /// <summary>The entity's property of that name, if the call's player can see it.</summary>
        Task<PropertyDTO?> FindAsync(GameCall call, Guid parentId, string name);

        /// <summary>Sets a property, adding it when missing; true when it existed.</summary>
        Task<bool> SetAsync(GameCall call, Guid parentId, string name, string value, PropertyWrite? how = null);

        Task RemoveAsync(GameCall call, Guid propertyId);
    }
}
