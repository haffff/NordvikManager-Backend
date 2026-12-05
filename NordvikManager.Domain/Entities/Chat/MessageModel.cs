using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using NordvikManager.Domain.Entities.Interfaces;

namespace NordvikManager.Domain.Entities.Chat
{
    public class MessageModel : IEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public Guid Id { get; set; }
        public Guid GameId { get; set; }
        public Guid PlayerId { get; set; }
        public string? Content { get; set; }
        public DateTime? Created { get; set; }
        /// <summary>Set on a whisper or GM roll: who it was sent to. Who can read it is in its permissions.</summary>
        public Guid? RecipientId { get; set; }
        /// <summary>Content is a chat template made by the server (roll card, Html...), not player text.</summary>
        public bool IsTemplate { get; set; }
        /// <summary>Sent by an AI on its player's behalf (MCP or the assistant); the client marks it.</summary>
        public bool ViaAgent { get; set; }
    }
}
