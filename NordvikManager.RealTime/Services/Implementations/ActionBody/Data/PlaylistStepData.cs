using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Playlist step. Old PlayPlaylist, PausePlaylist and StopPlaylist steps run as it (StepAliases).
    public class PlaylistStepData
    {
        [Options("Play", "Pause", "Stop", "Next", "Previous")]
        [DefaultValue("Play")]
        [Description("Play (or resume, if paused), Pause or Stop the playlist for everyone; or move a playing one to its Next or Previous track.")]
        public string? Operation { get; set; }

        [UIType("playlistid")]
        [Description("Music playlist. Pick one from the list, or type a playlist ID / %variable%.")]
        public string? PlaylistId { get; set; }
    }
}
