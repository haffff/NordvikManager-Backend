using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.Chat.AddMessage
{
    public class AddMessageCommand : CommandBase<(CommandResponse, Guid)>
    {
        public Guid PlayerId { get; set; }
        public string Message { get; set; }
        public Guid GameID { get; set; }
        /// <summary>Whisper / GM roll recipient.</summary>
        public Guid? RecipientId { get; set; }
        /// <summary>Players who may read it; null = everyone.</summary>
        public List<Guid>? VisibleTo { get; set; }
        /// <summary>Message is a server-made chat template, not player text.</summary>
        public bool IsTemplate { get; set; }
        /// <summary>Sent by an AI on its player's behalf.</summary>
        public bool ViaAgent { get; set; }
    }
}
