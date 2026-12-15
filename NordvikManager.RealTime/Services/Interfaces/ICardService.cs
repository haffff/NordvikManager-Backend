using System;
using System.Threading.Tasks;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>A card to make.</summary>
    public sealed class NewCard
    {
        public string? Name { get; set; }
        /// <summary>The template it's made from: its properties are copied.</summary>
        public Guid? TemplateId { get; set; }
        /// <summary>The player it belongs to: they may see and edit it.</summary>
        public Guid? Owner { get; set; }
        public string? Key { get; set; }
        /// <summary>With a key that's taken: the first free "key_2", "key_3", ... instead of a refusal.</summary>
        public bool FreeKey { get; set; }
        /// <summary>A folder path of the Cards (or Templates) panel, made where missing.</summary>
        public string? Folder { get; set; }
        public bool IsTemplate { get; set; }
    }

    /// <summary>
    /// Cards, shared by the card action steps and the AI's card tools, as the call's player
    /// (<see cref="GameCall"/>): the same permission checks, broadcasts and hooks as a player's own change.
    /// </summary>
    public interface ICardService
    {
        /// <summary>Makes a card (or a template) and tells the players who may read it; returns its id.</summary>
        Task<Guid> CreateAsync(GameCall call, NewCard card);

        Task DeleteAsync(GameCall call, Guid cardId);
    }
}
