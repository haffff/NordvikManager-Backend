using NordvikManager.Domain.Enums;
using System;
using System.Collections.Generic;

namespace NordvikManager.Controllers.Requests
{
    public class UpdatePlaylistRequest
    {
        public Guid Id { get; set; }

        /// <summary>Soundboard: its sounds that repeat until stopped; unchanged when not given.</summary>
        public List<Guid>? LoopedResourceIds { get; set; }

        public string Name { get; set; }
        public string Description { get; set; }
        public PlaybackMode Mode { get; set; } = PlaybackMode.Sequential;
        public bool Shuffle { get; set; } = false;
        public bool Repeat { get; set; } = true;
        public PlaylistKind Kind { get; set; } = PlaylistKind.Music;
        public List<Guid> ResourceIds { get; set; } = new();

        /// <summary>0..1; unchanged when not given. Applied live while it plays.</summary>
        public double? Volume { get; set; }

        /// <summary>Unchanged when not given. Applied live while it plays.</summary>
        public bool? HideTrackNames { get; set; }
    }
}
