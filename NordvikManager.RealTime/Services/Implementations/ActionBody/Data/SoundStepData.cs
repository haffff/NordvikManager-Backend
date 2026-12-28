using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Sound step. Old PlaySound and StopSound steps run as it (StepAliases).
    public class SoundStepData
    {
        [Options("Play", "Stop", "StopAll")]
        [DefaultValue("Play")]
        [Description("Play a sound once, Stop that sound, or StopAll: every soundboard sound. Music is the Playlist step's.")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Play|Stop")]
        [UIType("audioresourceid")]
        [Description("Audio material. Pick one from the list, or type a resource ID / %variable%. " +
                     "You can copy an ID from the Materials panel (the \"Copy ID\" button).")]
        public string? ResourceId { get; set; }

        [UIType("playerid")]
        [Description("Player it is for. Pick one, or type a name / ID / %variable%. Leave empty for everyone connected to the game.")]
        public string? Player { get; set; }
    }
}
