using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Application.Commands.Card.PropertyPacks
{
    /// <summary>A pack of these cards, in this order: what differs from their template, which must be the same one and have a key.</summary>
    public class MakePropertyPackCommand : CommandBase<MakePropertyPackResult>
    {
        public Guid GameId { get; set; }
        public PlayerDTO Player { get; set; }
        public IReadOnlyList<Guid> CardIds { get; set; } = Array.Empty<Guid>();
    }

    /// <summary>LeftOut: the names of properties that point at something of this game (a picture, another card), or are secret.</summary>
    public sealed record MakePropertyPackResult(PropertyPack Pack, string TemplateName, IReadOnlyList<string> LeftOut);
}
