using System.Globalization;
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

    /// <summary>A change of a number property: plus or minus an amount, within limits.</summary>
    public sealed class PropertyChange
    {
        public decimal Amount { get; init; }
        /// <summary>Taking away stops here; a value already lower stays as it is.</summary>
        public decimal? Min { get; init; }
        /// <summary>Adding stops here; a value already higher (e.g. temporary HP) stays as it is.</summary>
        public decimal? Max { get; init; }
        /// <summary>The value a missing property starts from; null: a missing property is refused.</summary>
        public decimal? Start { get; init; }
        /// <summary>As <see cref="PropertyWrite.EntityName"/>.</summary>
        public string? EntityName { get; init; }

        public decimal Apply(decimal current)
        {
            var value = current + Amount;
            if (Amount < 0 && Min is { } min)
                return Math.Max(value, Math.Min(min, current));
            if (Amount > 0 && Max is { } max)
                return Math.Min(value, Math.Max(max, current));
            return value;
        }

        public static decimal? Number(string? text) =>
            decimal.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;

        /// <summary>As stored: "7", not "7.0".</summary>
        public static string Text(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);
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

        /// <summary>
        /// Adds to a number property and gives the new value. Changes and sets of one property made here
        /// run one after another, so two actions that damage the same token both count.
        /// </summary>
        Task<decimal> ChangeAsync(GameCall call, Guid parentId, string name, PropertyChange change);

        Task RemoveAsync(GameCall call, Guid propertyId);
    }
}
