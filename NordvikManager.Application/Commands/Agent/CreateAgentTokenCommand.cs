using NordvikManager.Application.DataTransferObjects.Agent;
using NordvikManager.Domain.Entities.Auth;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace NordvikManager.Application.Commands.Agent
{
    /// <summary>
    /// Makes a token for the caller's AI client to connect to this game with, acting as
    /// <see cref="ActAsPlayerId"/>: the caller's own player, or an agent player they may drive.
    /// </summary>
    public class CreateAgentTokenCommand : CommandBase<CreatedAgentTokenDTO>
    {
        [JsonIgnore] public User? User { get; set; }
        [Required] public Guid GameId { get; set; }
        /// <summary>Null: the caller's own player.</summary>
        public Guid? ActAsPlayerId { get; set; }
        public string? Name { get; set; }
        /// <summary>Days until it stops working, 1 to 365; null: until revoked.</summary>
        public int? ExpiresInDays { get; set; }
    }
}
