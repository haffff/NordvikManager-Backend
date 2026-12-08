using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Generic.Command;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.Card.AddCard
{
    public class AddCardCommand : GenericAddCommand<CardDto>
    {
        public bool IsTemplate { get; set; }
        public bool IsCustomUi { get; set; }

        /// <summary>
        /// The Dto's key is taken in this game: use the first free "&lt;key&gt;_2", "&lt;key&gt;_3", ...
        /// instead of refusing (an action that imports the same thing twice).
        /// </summary>
        public bool FreeKey { get; set; }
    }
}
