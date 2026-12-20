using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>What an element is changed to; only the fields given change.</summary>
    public sealed class ElementChanges
    {
        public double? Left { get; set; }
        public double? Top { get; set; }
        public double? Angle { get; set; }
        /// <summary>Size factor, both ways: above 0 and at most <see cref="ElementService.MaxScale"/>.</summary>
        public double? Scale { get; set; }
        public string? Fill { get; set; }
        public string? Text { get; set; }
        public bool? Visible { get; set; }
        public bool? IsPublic { get; set; }
        public int? Layer { get; set; }

        public bool IsEmpty => Left == null && Top == null && Angle == null && Scale == null && Fill == null
            && Text == null && Visible == null && IsPublic == null && Layer == null;
    }

    /// <summary>Where a token comes from: a card with a token, or a token file and a picture.</summary>
    public sealed record TokenSource(Guid? CardId, string? Token, string? Image, double X, double Y);

    /// <summary>
    /// Elements on maps (tokens, shapes, pictures, text), shared by the element action steps and the
    /// AI's element tools. Every change goes through the lobby as the call's player
    /// (<see cref="GameCall"/>); a wrong input or a refusal throws <see cref="GameRefusedException"/>.
    /// </summary>
    public interface IElementService
    {
        /// <summary>Adds a fabric object to a map, on a layer; returns the new element's id.</summary>
        Task<string?> AddAsync(GameCall call, Guid mapId, int layer, JObject fabricObject, bool gmOnly = false);

        /// <summary>Puts a token on a map, built as the client builds one when a card is dropped; returns its id and size.</summary>
        Task<(string? Id, int Size)> SpawnTokenAsync(GameCall call, Guid mapId, TokenSource source);

        /// <summary>Changes the fields given; the server merges them into the element.</summary>
        Task UpdateAsync(GameCall call, Guid elementId, ElementChanges changes);

        /// <summary>Moves an element as a drag does: players see it glide.</summary>
        Task MoveAsync(GameCall call, Guid elementId, double left, double top);

        Task DeleteAsync(GameCall call, Guid elementId);
    }
}
