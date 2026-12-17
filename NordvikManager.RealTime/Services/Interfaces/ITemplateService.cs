using System;
using System.Threading.Tasks;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>A new card template; its properties are set after (IPropertyService).</summary>
    public sealed class NewTemplate
    {
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        /// <summary>The HTML material that shows cards made from it.</summary>
        public Guid? PageId { get; set; }
        /// <summary>A folder of the Templates panel, as a path; made where missing.</summary>
        public string? Folder { get; set; }
    }

    /// <summary>What changes in a template; only what's given.</summary>
    public sealed class TemplateChanges
    {
        public string? Name { get; set; }
        public string? Description { get; set; }
        public Guid? PageId { get; set; }
        /// <summary>Takes the page away (PageId is then ignored).</summary>
        public bool RemovePage { get; set; }

        public bool IsEmpty => string.IsNullOrEmpty(Name) && Description == null && PageId == null && !RemovePage;
    }

    /// <summary>
    /// Card templates, shared by the Template action step and the AI's template tools: made, changed
    /// and deleted as the Templates panel does (template_* commands), and a card switched to a
    /// template or updated from its own, as the card's Template tab does. As the call's player
    /// (<see cref="GameCall"/>); a wrong input or a refusal throws <see cref="GameRefusedException"/>.
    /// </summary>
    public interface ITemplateService
    {
        Task<Guid> CreateAsync(GameCall call, NewTemplate template);

        Task UpdateAsync(GameCall call, Guid templateId, TemplateChanges changes);

        /// <summary>Deletes a template; its name. Cards made from it stay.</summary>
        Task<string> DeleteAsync(GameCall call, Guid templateId);

        /// <summary>
        /// Switches a card to a template, or (no template) updates it from its own: it takes the
        /// template's page and token; the card's own values stay. The card's and the template's names.
        /// </summary>
        Task<(string Card, string Template, bool Switched)> ApplyAsync(GameCall call, Guid cardId, Guid? templateId);

        /// <summary>The template with that id, among those the call's player sees.</summary>
        Task<CardDto> RequireAsync(GameCall call, Guid templateId);

        /// <summary>A material by id or key, among those the call's player sees: its id.</summary>
        Task<Guid> MaterialIdAsync(GameCall call, string idOrKey);
    }
}
