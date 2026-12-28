using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Services.Implementations.HookArgs
{
    /// <summary>
    /// Args for Hook.ChatCommand. For "/cast fireball 3": ChatCommand = "cast",
    /// ChatArgs = "fireball 3", ChatText = "/cast fireball 3".
    /// </summary>
    public class ChatCommandHookArgs : HookArgs
    {
        public PlayerDTO Player { get; set; }
        public string ChatCommand { get; set; }
        public string ChatArgs { get; set; }
        public string ChatText { get; set; }

        /// <summary>The battle map view the player was looking at and its map, under the names every
        /// action started from a screen has them (see ActiveMap); null from an app that doesn't say.</summary>
        public string? battleMapId { get; set; }
        public string? mapId { get; set; }
    }
}
