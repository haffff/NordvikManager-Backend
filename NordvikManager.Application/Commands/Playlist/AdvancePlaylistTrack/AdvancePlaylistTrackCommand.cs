using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.Playlist.AdvancePlaylistTrack
{
    public class AdvancePlaylistTrackCommand : CommandBase<AdvancePlaylistTrackResult>
    {
        public Guid GameId { get; set; }
        public PlayerDTO Player { get; set; }
        public Guid PlaylistId { get; set; }
        public List<Guid> CurrentTrackOrder { get; set; } = new();
        public int CurrentTrackIndex { get; set; }
        public bool Shuffle { get; set; }
        public bool Repeat { get; set; }

        /// <summary>Goes to the previous track instead of the next.</summary>
        public bool Back { get; set; }
    }

    public class AdvancePlaylistTrackResult
    {
        public CommandResponse Response { get; set; }
        public bool Ended { get; set; }
        /// <summary>Nothing to move to (going back with no order): the playback stays as it is.</summary>
        public bool Unchanged { get; set; }
        public List<Guid> NextTrackOrder { get; set; } = new();
        public int NextTrackIndex { get; set; }
        public Guid? NextTrackId { get; set; }

        /// <summary>Null when the track is no longer in the playlist.</summary>
        public string? NextTrackName { get; set; }
    }
}
