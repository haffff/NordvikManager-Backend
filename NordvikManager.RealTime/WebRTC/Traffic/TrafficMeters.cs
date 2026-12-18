using System;
using System.Collections.Concurrent;

namespace NordvikManager.WebRTC.Traffic
{
    /// <summary>Each game's <see cref="TrafficMeter"/>, made when first asked for.</summary>
    public interface ITrafficMeters
    {
        TrafficMeter For(Guid gameId);
    }

    public sealed class TrafficMeters : ITrafficMeters
    {
        private readonly ConcurrentDictionary<Guid, TrafficMeter> _meters = new();

        public TrafficMeter For(Guid gameId) => _meters.GetOrAdd(gameId, _ => new TrafficMeter());
    }
}
