using Newtonsoft.Json.Linq;
using NordvikManager.WebSockets;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace NordvikManager.WebRTC.Traffic
{
    /// <summary>
    /// One player's data channel, as seen by their game's <see cref="TrafficMeter"/>: names what
    /// each message is (its kind) and counts it. A tunnelled REST response doesn't say its route,
    /// so the tap remembers the route of each request until its response goes out. Does nothing
    /// while the meter isn't recording.
    /// </summary>
    public sealed class TrafficTap
    {
        /// <summary>A data channel message carries at most this many characters (WebRTCPlayerConnection, the client).</summary>
        public const int ChunkChars = 15_000;
        public const string HeartbeatKind = "heartbeat";

        // Requests waiting for their response; a client that never gets one can't grow this forever.
        private const int MaxPending = 1000;

        private static readonly Regex IdSegment = new(
            @"(?<=/)([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|\d+)(?=/|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly TrafficMeter _meter;
        private readonly Guid? _playerId;
        private readonly string? _playerName;
        private readonly Dictionary<string, string> _pendingRoutes = new();

        public TrafficTap(TrafficMeter meter, Guid? playerId, string? playerName)
        {
            _meter = meter;
            _playerId = playerId;
            _playerName = playerName;
        }

        public bool IsRecording => _meter.IsRecording;

        /// <summary>A tunnelled REST request, after reassembly: counted under its route.</summary>
        public void IncomingApi(WebRTCApiRequest request, string text, int chunks)
        {
            if (!_meter.IsRecording) return;
            var kind = request.Path == WebRTCHeartbeat.Path ? HeartbeatKind : RouteKind(request);
            if (!string.IsNullOrEmpty(request.Id))
                lock (_pendingRoutes)
                {
                    if (_pendingRoutes.Count >= MaxPending)
                        _pendingRoutes.Clear();
                    _pendingRoutes[request.Id] = kind;
                }
            Count(TrafficMeter.In, kind, text, chunks);
        }

        /// <summary>A game command, after reassembly: counted under its name.</summary>
        public void IncomingCommand(string text, int chunks)
        {
            if (!_meter.IsRecording) return;
            Count(TrafficMeter.In, CommandKind(text), text, chunks);
        }

        /// <summary>A message going to the player, as serialized.</summary>
        public void Outgoing(object message, string json)
        {
            if (!_meter.IsRecording) return;
            Count(TrafficMeter.Out, OutgoingKind(message), json, ChunksFor(json));
        }

        /// <summary>A message sent straight to the channel (a heartbeat's answer), as JSON.</summary>
        public void OutgoingRaw(string kind, string json)
        {
            if (!_meter.IsRecording) return;
            if (kind == HeartbeatKind)
                ForgetRequestOf(json);
            Count(TrafficMeter.Out, kind, json, ChunksFor(json));
        }

        public static int ChunksFor(string json) => json.Length <= ChunkChars ? 1 : (json.Length + ChunkChars - 1) / ChunkChars;

        /// <summary>"GET api/materials/resourcewebrtc", ids in the path as {id}, no query; a thumbnail is a kind of its own.</summary>
        public static string RouteKind(WebRTCApiRequest request)
        {
            var path = IdSegment.Replace(request.Path.Trim('/').ToLowerInvariant(), "{id}");
            var kind = $"{request.Method.ToUpperInvariant()} {path}";
            return request.Query != null && request.Query.TryGetValue("thumbnail", out var thumb)
                && string.Equals(thumb, "true", StringComparison.OrdinalIgnoreCase)
                ? kind + " (thumbnail)"
                : kind;
        }

        private static string CommandKind(string text)
        {
            try
            {
                var command = JObject.Parse(text)["command"]?.ToString();
                return string.IsNullOrEmpty(command) ? "(no command)" : command;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return "(not JSON)";
            }
        }

        private string OutgoingKind(object message)
        {
            if (message is WebSocketCommand command)
                return string.IsNullOrEmpty(command.Command) ? "(no command)" : command.Command;

            // Anonymous objects: api-response { type, id, ... } and a few { command, data }.
            var type = message.GetType();
            if (type.GetProperty("type")?.GetValue(message) as string == "api-response")
            {
                var id = type.GetProperty("id")?.GetValue(message)?.ToString();
                lock (_pendingRoutes)
                    if (id != null && _pendingRoutes.Remove(id, out var route))
                        return route;
                return "api-response (unknown route)";
            }
            return type.GetProperty("command")?.GetValue(message) as string ?? type.Name;
        }

        private void ForgetRequestOf(string json)
        {
            try
            {
                var id = JObject.Parse(json)["id"]?.ToString();
                if (id != null)
                    lock (_pendingRoutes)
                        _pendingRoutes.Remove(id);
            }
            catch (Newtonsoft.Json.JsonException) { }
        }

        private void Count(string direction, string kind, string text, int chunks) =>
            _meter.Record(direction, kind, _playerId, _playerName, Encoding.UTF8.GetByteCount(text), chunks);
    }
}
