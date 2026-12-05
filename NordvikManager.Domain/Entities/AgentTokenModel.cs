using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace NordvikManager.Domain.Entities
{
    /// <summary>
    /// A token a user's AI client (Claude, Copilot, Cursor...) connects to this server's MCP
    /// endpoint with, to act in one game as one player: the user's own, or an agent player they
    /// may drive. Only its SHA-256 is stored; the token itself is shown once, when it's made.
    /// </summary>
    public class AgentTokenModel
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public Guid Id { get; set; }

        /// <summary>SHA-256 of the token, lowercase hex.</summary>
        [MaxLength(64)]
        public string TokenHash { get; set; } = string.Empty;

        /// <summary>The user's label for it ("Claude Desktop on my laptop").</summary>
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        /// <summary>The Central user who made it; it stops working when they're banned.</summary>
        public string CentralUserId { get; set; } = string.Empty;

        public Guid GameId { get; set; }

        /// <summary>The player the AI acts as.</summary>
        public Guid ActAsPlayerId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? LastUsedAt { get; set; }
        /// <summary>Null: until revoked.</summary>
        public DateTime? ExpiresAt { get; set; }
        public bool Revoked { get; set; }
    }
}
