using NordvikManager.Domain.Enums;
using NordvikManager.WebSockets.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.ActionScenarios
{
    // Music and sounds: the GM's AI plays, pauses, skips and stops playlists and plays soundboard
    // sounds, for everyone in the game, through the same playback service as the panels.
    public partial class AgentToolsScenarioTests
    {
        private bool Heard(string command) => sent.Any(s => s.To.Id == player.Id && s.Command.Command == command);

        [Fact]
        public async Task ControlPlaylist_PlaysPausesSkipsAndStops_ForEveryone()
        {
            var rain = AddMaterial(gm.Id!.Value, "rain.mp3", new byte[] { 1 }, MimeType.MP3);
            var tavern = AddMaterial(gm.Id!.Value, "tavern.mp3", new byte[] { 1 }, MimeType.MP3);
            var calm = AddPlaylist("Calm", PlaylistKind.Music, rain, tavern);

            var played = await RunOk(gm, "control_playlist", new { action = "play", name = "calm" });
            Assert.Equal("playing", played["state"]!.ToString());
            Assert.True(lobby.ActivePlaylistPlaybacks.ContainsKey(calm));
            Assert.True(Heard(WebSocketCommandNames.PlaylistPlay));
            var first = played["currentTrack"]!.ToString();

            var next = await RunOk(gm, "control_playlist", new { action = "next", playlistId = calm });
            Assert.NotEqual(first, next["currentTrack"]!.ToString());
            Assert.True(Heard(WebSocketCommandNames.PlaylistTrackChange));

            Assert.Equal("paused", (await RunOk(gm, "control_playlist", new { action = "pause", playlistId = calm }))["state"]!.ToString());
            Assert.Equal("playing", (await RunOk(gm, "control_playlist", new { action = "play", playlistId = calm }))["state"]!.ToString());

            var listed = await RunOk(gm, "list_playlists", new { kind = "music" });
            Assert.Equal("playing", listed["playlists"]!["items"]!.Single()["state"]!.ToString());

            Assert.Equal("stopped", (await RunOk(gm, "control_playlist", new { action = "stop", playlistId = calm }))["state"]!.ToString());
            Assert.False(lobby.ActivePlaylistPlaybacks.ContainsKey(calm));
            Assert.True(Heard(WebSocketCommandNames.PlaylistStop));
        }

        [Fact]
        public async Task ControlPlaylist_SaysWhatsWrong()
        {
            AddPlaylist("Empty", PlaylistKind.Music);
            var rain = AddMaterial(gm.Id!.Value, "rain.mp3", new byte[] { 1 }, MimeType.MP3);
            AddPlaylist("Calm", PlaylistKind.Music, rain);

            Assert.Contains("no tracks", (await Run(gm, "control_playlist", new { action = "play", name = "Empty" })).Text);
            Assert.Contains("isn't playing", (await Run(gm, "control_playlist", new { action = "next", name = "Calm" })).Text);
            Assert.Contains("Calm", (await Run(gm, "control_playlist", new { action = "play", name = "Battle" })).Text);
            Assert.Contains("\"action\"", (await Run(gm, "control_playlist", new { action = "louder", name = "Calm" })).Text);

            // The playlists are the GM's: a player's AI is refused, and nothing plays.
            var refused = await Run(player, "control_playlist", new { action = "play", name = "Calm" });
            Assert.True(refused.IsError);
            Assert.Contains("runs the game", refused.Text);
            Assert.Empty(lobby.ActivePlaylistPlaybacks);
        }

        [Fact]
        public async Task PlaySound_PlaysASoundboardSound_AndStopSound_StopsOneOrAll()
        {
            var door = AddMaterial(gm.Id!.Value, "door.mp3", new byte[] { 1 }, MimeType.MP3);
            var thunder = AddMaterial(gm.Id!.Value, "thunder.mp3", new byte[] { 1 }, MimeType.MP3);
            AddPlaylist("Effects", PlaylistKind.Soundboard, door, thunder);

            var played = await RunOk(gm, "play_sound", new { name = "Door.mp3" });
            Assert.Equal("door.mp3", played["played"]!.ToString());
            var play = sent.Last(s => s.To.Id == player.Id && s.Command.Command == WebSocketCommandNames.SoundPlay).Command;
            Assert.Equal(door.ToString(), ((JToken)play.Data!)["resourceId"]!.ToString());

            await RunOk(gm, "stop_sound", new { soundId = door });
            Assert.True(Heard(WebSocketCommandNames.SoundStop));
            await RunOk(gm, "stop_sound");
            Assert.True(Heard(WebSocketCommandNames.SoundStopAll));

            Assert.Contains("No soundboard", (await Run(gm, "play_sound", new { name = "bell.mp3" })).Text);
            Assert.True((await Run(player, "play_sound", new { name = "door.mp3" })).IsError);
        }

        [Fact]
        public async Task PlaySound_AsksWhichSoundboard_WhenTheNameIsOnSeveral()
        {
            var door = AddMaterial(gm.Id!.Value, "door.mp3", new byte[] { 1 }, MimeType.MP3);
            var tavern = AddPlaylist("Tavern", PlaylistKind.Soundboard, door);
            AddPlaylist("Dungeon", PlaylistKind.Soundboard, door);

            Assert.Contains("soundboardId", (await Run(gm, "play_sound", new { name = "door.mp3" })).Text);
            Assert.Equal("Tavern", (await RunOk(gm, "play_sound", new { name = "door.mp3", soundboardId = tavern }))["soundboard"]!.ToString());
        }
    }
}
