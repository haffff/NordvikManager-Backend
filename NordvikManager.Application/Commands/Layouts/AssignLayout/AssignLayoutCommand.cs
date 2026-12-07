using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using System;

namespace NordvikManager.Application.Commands.Layouts.AssignLayout
{
    /// <summary>Gives a player of the game their own layout, the one they get on joining in place of
    /// the game's default; a null LayoutId puts them back on the default.</summary>
    public class AssignLayoutCommand : CommandBase<CommandResponse>
    {
        public PlayerDTO Player { get; set; }
        public Guid GameID { get; set; }
        public Guid PlayerId { get; set; }
        public Guid? LayoutId { get; set; }
    }
}
