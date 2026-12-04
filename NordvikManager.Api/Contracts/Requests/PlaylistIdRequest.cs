using System;

namespace NordvikManager.Controllers.Requests
{
    public class PlaylistIdRequest
    {
        public Guid PlaylistId { get; set; }

        // Only used by AdvanceTrack/PreviousTrack: the track index the caller believes it's moving
        // from. Lets the controller no-op a stale/duplicate advance call (e.g. two GM
        // tabs open) instead of double-skipping a track. Null skips the check.
        public int? FromTrackIndex { get; set; }
    }
}
