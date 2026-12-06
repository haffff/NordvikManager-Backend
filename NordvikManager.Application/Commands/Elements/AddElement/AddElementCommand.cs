
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Generic.Command;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.Elements
{
    public class AddElementCommand : GenericAddCommand<ElementDTO>
    {
        /// <summary>
        /// Only the GMs see it: everyone else gets no Read, so the element never reaches a
        /// player (map loads and broadcasts skip it) until it's shared. Ignored unless the
        /// player runs the game.
        /// </summary>
        public bool GmOnly { get; set; }
    }
}

