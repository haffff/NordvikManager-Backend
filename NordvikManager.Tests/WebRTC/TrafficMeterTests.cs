using MediatR;
using Moq;
using NordvikManager.Api;
using NordvikManager.Api.Endpoints;
using NordvikManager.Application.Commands.Game.Player.GetPlayer;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Domain.Enums;
using NordvikManager.WebRTC;
using NordvikManager.WebRTC.Traffic;
using NordvikManager.WebSockets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.WebRTC
{
    // What a GM's traffic recording counts: names and sizes per kind and player, the busiest
    // seconds, and nothing at all while not recording.
    public class TrafficMeterTests
    {
        private DateTime _now = new(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);
        private TrafficMeter NewMeter() => new(() => _now);
        private static readonly Guid Alice = Guid.NewGuid();

        private static TrafficSnapshot.KindTotals Kind(TrafficSnapshot s, string direction, string kind) =>
            s.Kinds.Single(k => k.Direction == direction && k.Kind == kind);

        [Fact]
        public void Record_CountsNothing_UntilStarted()
        {
            var meter = NewMeter();
            meter.Record(TrafficMeter.In, "chat_push", Alice, "Alice", 100);

            var snapshot = meter.Snapshot();
            Assert.False(snapshot.Recording);
            Assert.Empty(snapshot.Kinds);
            Assert.Equal(0, snapshot.In.Bytes);
        }

        [Fact]
        public void Record_CountsPerKindAndPlayer_LargestFirst()
        {
            var meter = NewMeter();
            meter.Start();
            meter.Record(TrafficMeter.In, "chat_push", Alice, "Alice", 100);
            meter.Record(TrafficMeter.In, "chat_push", Alice, "Alice", 300);
            meter.Record(TrafficMeter.Out, "GET api/materials/resourcewebrtc", Alice, "Alice", 50_000, chunks: 4);

            var s = meter.Snapshot();
            Assert.Equal("GET api/materials/resourcewebrtc", s.Kinds[0].Kind);
            var chat = Kind(s, TrafficMeter.In, "chat_push");
            Assert.Equal((2, 400, 2, 300), (chat.Messages, chat.Bytes, chat.Chunks, chat.Largest));
            Assert.Equal(4, Kind(s, TrafficMeter.Out, "GET api/materials/resourcewebrtc").Chunks);
            var alice = Assert.Single(s.Players);
            Assert.Equal(("Alice", 400L, 50_000L), (alice.Name, alice.In.Bytes, alice.Out.Bytes));
            Assert.Equal(400, s.In.Bytes);
            Assert.Equal(1, s.Out.Messages);
        }

        [Fact]
        public void Peaks_AreTheBusiestSecond_AndTheBusiestFiveSeconds()
        {
            var meter = NewMeter();
            meter.Start();
            foreach (var bytes in new[] { 100, 200, 300, 400, 500 })
            {
                meter.Record(TrafficMeter.Out, "a", null, null, bytes);
                _now = _now.AddSeconds(1);
            }
            _now = _now.AddSeconds(10); // the earlier seconds leave the window
            meter.Record(TrafficMeter.Out, "a", null, null, 450);
            meter.Record(TrafficMeter.Out, "a", null, null, 450);

            var outgoing = meter.Snapshot().Out;
            Assert.Equal(900, outgoing.PeakBytes1s);   // the last second, 450 + 450
            Assert.Equal(1500, outgoing.PeakBytes5s);  // 100..500 within five seconds
            Assert.Equal(0, meter.Snapshot().In.PeakBytes1s);
        }

        [Fact]
        public void StopAndStart_KeepCounting_ResetForgets()
        {
            var meter = NewMeter();
            meter.Start();
            meter.Record(TrafficMeter.In, "a", null, null, 10);
            _now = _now.AddSeconds(30);
            meter.Stop();
            meter.Record(TrafficMeter.In, "a", null, null, 1000); // not recording
            _now = _now.AddSeconds(100);
            meter.Start();
            _now = _now.AddSeconds(5);

            var s = meter.Snapshot();
            Assert.Equal(10, s.In.Bytes);
            Assert.Equal(35, s.Seconds);

            meter.Reset();
            s = meter.Snapshot();
            Assert.True(s.Recording);
            Assert.Empty(s.Kinds);
            Assert.Equal(0, s.Seconds);
        }

        [Fact]
        public void Kinds_AreBounded()
        {
            var meter = NewMeter();
            meter.Start();
            for (var i = 0; i < TrafficMeter.MaxKinds + 10; i++)
                meter.Record(TrafficMeter.In, "kind" + i, null, null, 1);

            var kinds = meter.Snapshot().Kinds;
            Assert.Equal(TrafficMeter.MaxKinds + 1, kinds.Count);
            Assert.Equal(10, kinds.Single(k => k.Kind == TrafficMeter.OtherKind).Messages);
        }

        // ── TrafficTap: what each message is ────────────────────────────────────────────

        private static (TrafficMeter Meter, TrafficTap Tap) RecordingTap()
        {
            var meter = new TrafficMeter();
            meter.Start();
            return (meter, new TrafficTap(meter, Alice, "Alice"));
        }

        private static WebRTCApiRequest Request(string id, string path, Dictionary<string, string>? query = null) =>
            new() { Id = id, Method = "get", Path = path, Query = query };

        [Fact]
        public void RouteKind_HidesIds_AndKeepsThumbnailsApart()
        {
            Assert.Equal("GET api/materials/resourcewebrtc",
                TrafficTap.RouteKind(Request("1", "/api/Materials/ResourceWebRTC", new() { ["id"] = Guid.NewGuid().ToString() })));
            Assert.Equal("GET api/materials/resourcewebrtc (thumbnail)",
                TrafficTap.RouteKind(Request("1", "/api/Materials/ResourceWebRTC", new() { ["thumbnail"] = "true" })));
            Assert.Equal("GET api/map/{id}/elements", TrafficTap.RouteKind(Request("1", $"/api/Map/{Guid.NewGuid()}/elements")));
        }

        [Fact]
        public void Tap_CountsAResponse_UnderItsRequestsRoute()
        {
            var (meter, tap) = RecordingTap();
            var request = Request("r1", "/api/BattleMap/GetFullGame");
            tap.IncomingApi(request, """{"type":"api-request","id":"r1"}""", 1);
            var response = new { type = "api-response", id = "r1", status = 200, body = new { big = new string('x', 40_000) } };
            tap.Outgoing(response, Newtonsoft.Json.JsonConvert.SerializeObject(response));

            var s = meter.Snapshot();
            var outgoing = Kind(s, TrafficMeter.Out, "GET api/battlemap/getfullgame");
            Assert.Equal(1, outgoing.Messages);
            Assert.Equal(3, outgoing.Chunks); // over 30 000 characters
            Assert.Equal(1, Kind(s, TrafficMeter.In, "GET api/battlemap/getfullgame").Messages);
        }

        [Fact]
        public void Tap_NamesCommands_AndHeartbeats()
        {
            var (meter, tap) = RecordingTap();
            tap.IncomingCommand("""{"command":"element_update","data":{"id":"x"}}""", 1);
            tap.Outgoing(new WebSocketCommand { Command = "element_update" }, """{"command":"element_update"}""");
            tap.IncomingApi(Request("h1", WebRTCHeartbeat.Path), "{}", 1);
            tap.OutgoingRaw(TrafficTap.HeartbeatKind, """{"type":"api-response","id":"h1","status":200}""");

            var s = meter.Snapshot();
            Assert.Equal(1, Kind(s, TrafficMeter.In, "element_update").Messages);
            Assert.Equal(1, Kind(s, TrafficMeter.Out, "element_update").Messages);
            Assert.Equal(1, Kind(s, TrafficMeter.In, TrafficTap.HeartbeatKind).Messages);
            Assert.Equal(1, Kind(s, TrafficMeter.Out, TrafficTap.HeartbeatKind).Messages);
        }

        [Fact]
        public void Tap_SizesAreUtf8Bytes()
        {
            var (meter, tap) = RecordingTap();
            tap.IncomingCommand("""{"command":"chat_push","data":"żółw"}""", 1);
            var expected = Encoding.UTF8.GetByteCount("""{"command":"chat_push","data":"żółw"}""");
            Assert.Equal(expected, meter.Snapshot().In.Bytes);
        }

        [Fact]
        public async Task PlayerConnection_CountsWhatItSends_WithItsTap()
        {
            var (meter, tap) = RecordingTap();
            var channel = new Mock<IDataChannelSender>();
            channel.SetupGet(c => c.IsOpen).Returns(true);
            var connection = new WebRTCPlayerConnection(channel.Object) { Tap = tap };

            Assert.True(await connection.SendMessageToPlayer(new WebSocketCommand { Command = "chat_push", Data = "hi" }));

            Assert.Equal(1, Kind(meter.Snapshot(), TrafficMeter.Out, "chat_push").Messages);
        }

        // ── api/Traffic: who runs the game only ─────────────────────────────────────────

        private static TrafficEndpoints Endpoints(PlayerDTO? player, ITrafficMeters meters)
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<GetPlayerCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GetPlayerCommandResponse { Player = player });
            return new TrafficEndpoints(mediator.Object, meters);
        }

        [Fact]
        public async Task Endpoints_StartAndRead_ForWhoRunsTheGame()
        {
            var meters = new TrafficMeters();
            var gameId = Guid.NewGuid();
            var endpoints = Endpoints(new PlayerDTO { Id = Guid.NewGuid(), IsOwner = true }, meters);
            var user = new User { Id = "gm", UserName = "gm" };

            var started = await endpoints.Start(user, gameId);
            Assert.Equal(200, started.StatusCode);
            Assert.True(meters.For(gameId).IsRecording);
            Assert.False(meters.For(Guid.NewGuid()).IsRecording); // per game

            Assert.True(((TrafficSnapshot)(await endpoints.Get(user, gameId)).Body!).Recording);
            await endpoints.Stop(user, gameId);
            Assert.False(meters.For(gameId).IsRecording);
        }

        [Fact]
        public async Task Endpoints_RefuseOtherPlayers()
        {
            var meters = new TrafficMeters();
            var gameId = Guid.NewGuid();
            var endpoints = Endpoints(new PlayerDTO { Id = Guid.NewGuid(), IsOwner = false, Permission = Permission.Read }, meters);

            var result = await endpoints.Start(new User { Id = "p", UserName = "p" }, gameId);

            Assert.Equal(403, result.StatusCode);
            Assert.False(meters.For(gameId).IsRecording);
        }
    }
}
