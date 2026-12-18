using System;
using System.Collections.Generic;
using System.Linq;

namespace NordvikManager.WebRTC.Traffic
{
    /// <summary>
    /// A game's data channel traffic while a GM records it: messages and bytes per kind (a game
    /// command by name, a tunnelled REST route, heartbeats) and per player, in each direction, and
    /// the busiest 1 and 5 seconds. Only names and sizes, never what a message says. Off until
    /// <see cref="Start"/>: then <see cref="IsRecording"/> is the only cost per message. Kept in
    /// memory only (lost on restart), to find what uses the bandwidth before limiting TURN.
    /// Sizes are the message's JSON in UTF-8, before chunking: not counting the data channel's
    /// own overhead.
    /// </summary>
    public sealed class TrafficMeter
    {
        public const string In = "in";
        public const string Out = "out";

        /// <summary>More kinds than this are counted as <see cref="OtherKind"/>: a bound on memory.</summary>
        public const int MaxKinds = 500;
        public const string OtherKind = "(other)";

        private const int PeakWindow = 5; // seconds

        private readonly Func<DateTime> _now;
        private readonly object _lock = new();

        private volatile bool _recording;
        private DateTime? _startedAt;
        private TimeSpan _recordedBefore; // earlier recordings since the last reset
        private readonly Dictionary<(string Direction, string Kind), KindCount> _kinds = new();
        private readonly Dictionary<Guid, PlayerCount> _players = new();
        private readonly Direction _in = new(), _out = new();

        public TrafficMeter(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

        public bool IsRecording => _recording;

        public void Start()
        {
            lock (_lock)
            {
                if (_recording) return;
                _startedAt = _now();
                _recording = true;
            }
        }

        public void Stop()
        {
            lock (_lock)
            {
                if (!_recording) return;
                _recording = false;
                _recordedBefore += _now() - _startedAt!.Value;
                _startedAt = null;
            }
        }

        /// <summary>Forgets what was counted; a recording goes on from now.</summary>
        public void Reset()
        {
            lock (_lock)
            {
                _kinds.Clear();
                _players.Clear();
                _in.Clear();
                _out.Clear();
                _recordedBefore = TimeSpan.Zero;
                if (_recording) _startedAt = _now();
            }
        }

        public void Record(string direction, string kind, Guid? playerId, string? playerName, long bytes, int chunks = 1)
        {
            if (!_recording) return;
            lock (_lock)
            {
                if (!_recording) return;
                var key = (direction, kind);
                if (!_kinds.TryGetValue(key, out var count))
                {
                    if (_kinds.Count >= MaxKinds)
                        key = (direction, OtherKind);
                    if (!_kinds.TryGetValue(key, out count))
                        _kinds[key] = count = new KindCount();
                }
                count.Add(bytes, chunks);

                if (playerId is Guid id)
                {
                    if (!_players.TryGetValue(id, out var player))
                        _players[id] = player = new PlayerCount();
                    player.Name = playerName ?? player.Name;
                    (direction == In ? player.In : player.Out).Add(bytes);
                }

                (direction == In ? _in : _out).Add(bytes, _now());
            }
        }

        public TrafficSnapshot Snapshot()
        {
            lock (_lock)
            {
                var recorded = _recordedBefore + (_recording ? _now() - _startedAt!.Value : TimeSpan.Zero);
                return new TrafficSnapshot
                {
                    Recording = _recording,
                    RecordingSince = _startedAt,
                    Seconds = Math.Round(recorded.TotalSeconds, 1),
                    In = _in.Totals(),
                    Out = _out.Totals(),
                    Kinds = _kinds
                        .Select(k => new TrafficSnapshot.KindTotals
                        {
                            Direction = k.Key.Direction,
                            Kind = k.Key.Kind,
                            Messages = k.Value.Messages,
                            Bytes = k.Value.Bytes,
                            Chunks = k.Value.Chunks,
                            Largest = k.Value.Largest,
                        })
                        .OrderByDescending(k => k.Bytes).ThenBy(k => k.Kind)
                        .ToList(),
                    Players = _players
                        .Select(p => new TrafficSnapshot.PlayerTotals
                        {
                            PlayerId = p.Key,
                            Name = p.Value.Name,
                            In = p.Value.In.Totals(),
                            Out = p.Value.Out.Totals(),
                        })
                        .OrderByDescending(p => p.In.Bytes + p.Out.Bytes)
                        .ToList(),
                };
            }
        }

        private sealed class KindCount
        {
            public long Messages, Bytes, Chunks, Largest;

            public void Add(long bytes, int chunks)
            {
                Messages++;
                Bytes += bytes;
                Chunks += chunks;
                if (bytes > Largest) Largest = bytes;
            }
        }

        private sealed class Count
        {
            public long Messages, Bytes;

            public void Add(long bytes) { Messages++; Bytes += bytes; }

            public TrafficSnapshot.Totals Totals() => new() { Messages = Messages, Bytes = Bytes };
        }

        private sealed class PlayerCount
        {
            public string? Name;
            public readonly Count In = new(), Out = new();
        }

        // One direction's totals and its busiest second and PeakWindow seconds, from a ring of
        // the last PeakWindow seconds' bytes.
        private sealed class Direction
        {
            private readonly Count _count = new();
            private readonly long[] _ringBytes = new long[PeakWindow];
            private readonly long[] _ringSecond = new long[PeakWindow];
            private long _peak1s, _peak5s;
            private DateTime? _peak1sAt, _peak5sAt;

            public void Add(long bytes, DateTime now)
            {
                _count.Add(bytes);

                var second = now.Ticks / TimeSpan.TicksPerSecond;
                var slot = (int)(second % PeakWindow);
                if (_ringSecond[slot] != second)
                {
                    _ringSecond[slot] = second;
                    _ringBytes[slot] = 0;
                }
                _ringBytes[slot] += bytes;

                if (_ringBytes[slot] > _peak1s)
                {
                    _peak1s = _ringBytes[slot];
                    _peak1sAt = now;
                }

                long window = 0;
                for (var i = 0; i < PeakWindow; i++)
                    if (_ringSecond[i] > second - PeakWindow)
                        window += _ringBytes[i];
                if (window > _peak5s)
                {
                    _peak5s = window;
                    _peak5sAt = now;
                }
            }

            public void Clear()
            {
                _count.Messages = _count.Bytes = 0;
                Array.Clear(_ringBytes);
                Array.Clear(_ringSecond);
                _peak1s = _peak5s = 0;
                _peak1sAt = _peak5sAt = null;
            }

            public TrafficSnapshot.DirectionTotals Totals() => new()
            {
                Messages = _count.Messages,
                Bytes = _count.Bytes,
                PeakBytes1s = _peak1s,
                PeakBytes1sAt = _peak1sAt,
                PeakBytes5s = _peak5s,
                PeakBytes5sAt = _peak5sAt,
            };
        }
    }

    /// <summary>What <see cref="TrafficMeter.Snapshot"/> gives: the GM's Traffic panel and its JSON export.</summary>
    public sealed class TrafficSnapshot
    {
        public bool Recording { get; init; }
        public DateTime? RecordingSince { get; init; }
        /// <summary>How long it recorded since the last reset.</summary>
        public double Seconds { get; init; }
        public DirectionTotals In { get; init; } = new();
        public DirectionTotals Out { get; init; } = new();
        public List<KindTotals> Kinds { get; init; } = new();
        public List<PlayerTotals> Players { get; init; } = new();

        public class Totals
        {
            public long Messages { get; init; }
            public long Bytes { get; init; }
        }

        public sealed class DirectionTotals : Totals
        {
            /// <summary>The most bytes in one second, and in <c>5</c> seconds, while recording.</summary>
            public long PeakBytes1s { get; init; }
            public DateTime? PeakBytes1sAt { get; init; }
            public long PeakBytes5s { get; init; }
            public DateTime? PeakBytes5sAt { get; init; }
        }

        public sealed class KindTotals
        {
            public string Direction { get; init; } = TrafficMeter.In;
            public string Kind { get; init; } = string.Empty;
            public long Messages { get; init; }
            public long Bytes { get; init; }
            /// <summary>Data channel messages: a message over 15 000 characters goes in several.</summary>
            public long Chunks { get; init; }
            public long Largest { get; init; }
        }

        public sealed class PlayerTotals
        {
            public Guid PlayerId { get; init; }
            public string? Name { get; init; }
            public Totals In { get; init; } = new();
            public Totals Out { get; init; } = new();
        }
    }
}
