using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.Playlist.AddPlaylist
{
    public class AddPlaylistCommand : CommandBase<(CommandResponse, Guid)>
    {
        public Guid GameId { get; set; }
        public PlayerDTO Player { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public PlaybackMode Mode { get; set; } = PlaybackMode.Sequential;
        public bool Shuffle { get; set; } = false;
        public bool Repeat { get; set; } = true;
        public PlaylistKind Kind { get; set; } = PlaylistKind.Music;
        public List<Guid> ResourceIds { get; set; } = new();

        /// <summary>0..1; full when not given.</summary>
        public double? Volume { get; set; }

        public bool HideTrackNames { get; set; } = false;

        /// <summary>Soundboard: those of its sounds that loop (others are ignored).</summary>
        public List<Guid> LoopedResourceIds { get; set; } = new();

        /// <summary>The folder (tree entry) it goes into; null for the top level.</summary>
        public Guid? TreeParentId { get; set; }
    }
}
