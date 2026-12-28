using NordvikManager.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Linq;

namespace NordvikManager.Services.Implementations
{
    // Ephemeral, per-lobby playback state — never persisted, lives only on the owning
    // GameLobby instance for as long as the playlist is actively playing or paused.
    public class PlaylistPlaybackState
    {
        public Guid PlaylistId { get; set; }
        public PlaybackMode Mode { get; set; }
        public bool Shuffle { get; set; }
        public bool Repeat { get; set; }
        public List<Guid> TrackOrder { get; set; } = new();
        public int CurrentTrackIndex { get; set; }
        public bool IsPaused { get; set; }
        public DateTime CurrentTrackStartedAtUtc { get; set; }

        /// <summary>The playlist's volume (the GM's), 0..1; changes live with playlist_volume.</summary>
        public double Volume { get; set; } = 1;

        /// <summary>Tracks with a volume of their own (file volume), by id.</summary>
        public Dictionary<Guid, double> TrackVolumes { get; set; } = new();

        /// <summary>The tracks' names, by id. Not sent whole: upcoming names could be spoilers.</summary>
        public Dictionary<Guid, string> TrackNames { get; set; } = new();

        /// <summary>
        /// Players see no track names and, in a sequential playlist, not what comes next: they
        /// get the track playing now as the whole order (index 0), which is all their client
        /// plays. GMs (who run the game) keep the names and the order. A track's id is still
        /// needed to play it, so this hides the names from the UI and the upcoming tracks,
        /// not the identity of the track playing now from a player who inspects requests.
        /// </summary>
        public bool HideTrackNames { get; set; }

        private bool HiddenFor(bool runsGame) => HideTrackNames && !runsGame;

        /// <summary>The track a sequential playlist is at; meaningless in a concurrent one, which plays them all.</summary>
        public Guid? CurrentTrackId =>
            CurrentTrackIndex >= 0 && CurrentTrackIndex < TrackOrder.Count ? TrackOrder[CurrentTrackIndex] : null;

        /// <summary>The names of what is heard now: one track, or all of a concurrent playlist's. None for a player when hidden.</summary>
        public List<string> NowPlaying(bool runsGame) =>
            (HiddenFor(runsGame) ? Enumerable.Empty<Guid>()
            : Mode == PlaybackMode.Concurrent ? TrackOrder : TrackOrder.Skip(CurrentTrackIndex).Take(1))
            .Where(TrackNames.ContainsKey)
            .Select(id => TrackNames[id])
            .ToList();

        // Concurrent playlists play every track at once: nothing is upcoming.
        private (List<Guid> Order, int Index) OrderFor(bool runsGame) =>
            HiddenFor(runsGame) && Mode == PlaybackMode.Sequential
                ? (CurrentTrackId is Guid current ? new List<Guid> { current } : new List<Guid>(), 0)
                : (TrackOrder, CurrentTrackIndex);

        /// <summary>What a client gets in playlist_play and on resync (GetCurrentPlayback).</summary>
        public object ToMessage(bool runsGame)
        {
            var (order, index) = OrderFor(runsGame);
            return new
            {
                playlistId = PlaylistId,
                mode = Mode,
                shuffle = Shuffle,
                repeat = Repeat,
                trackOrder = order,
                currentTrackIndex = index,
                currentTrackStartedAtUtc = CurrentTrackStartedAtUtc,
                isPaused = IsPaused,
                volume = Volume,
                trackVolumes = TrackVolumes,
                nowPlaying = NowPlaying(runsGame),
            };
        }

        /// <summary>What a client gets in playlist_track_change.</summary>
        public object TrackChangeMessage(bool runsGame)
        {
            var (order, index) = OrderFor(runsGame);
            return new
            {
                playlistId = PlaylistId,
                trackId = CurrentTrackId,
                trackIndex = index,
                trackOrder = order,
                currentTrackStartedAtUtc = CurrentTrackStartedAtUtc,
                // For clients that joined while it was paused, and so don't hold it yet.
                repeat = Repeat,
                volume = Volume,
                trackVolumes = TrackVolumes,
                nowPlaying = NowPlaying(runsGame),
            };
        }
    }
}
