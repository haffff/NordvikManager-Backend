using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.Chat.RemoveMessages
{
    /// <summary>A GM deletes one chat message (MessageId) or the game's whole chat (MessageId null).</summary>
    public class RemoveMessagesCommand : CommandBase<CommandResponse>
    {
        public Guid GameID { get; set; }
        public PlayerDTO? Player { get; set; }
        public Guid? MessageId { get; set; }
    }
}
