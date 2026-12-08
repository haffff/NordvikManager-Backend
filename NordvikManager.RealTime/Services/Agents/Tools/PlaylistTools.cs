using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NordvikManager.Application.Commands.Playlist.GetPlaylists;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Services;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Interfaces;

namespace NordvikManager.Services.Agents.Tools
{
    // The game's playlists (music) and soundboards for AIs: what's there, in which folder, and
    // what's playing; playing, pausing and skipping music, and playing sounds. Those panels are
    // the GM's, so only who runs the game sees and plays them. Playing goes through the same
    // playback service as the panels and the Play Playlist steps, so everyone hears it alike.

    public sealed class ListPlaylistsTool : IAgentTool
    {
        public const int MaxTracksListed = 100;

        public string Name => "list_playlists";
        public string Description =>
            "The game's playlists (music) and soundboards (sound effects), as in the Playlists and Soundboard panels: " +
            "each with its tracks, the folder it's in, and whether it's playing now. Only who runs the game sees them. " +
            "kind narrows it: \"music\" or \"soundboard\"; folder to one folder (the answer lists every folder of each). " +
            "Play music with control_playlist, a sound with play_sound.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("kind", "string", "music, soundboard, or any (default).", false),
            (AgentFolders.ArgName, "string", AgentFolders.ArgHelp, false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var kind = (AgentArgs.String(args, "kind") ?? "any").Trim().ToLowerInvariant();
            var kinds = kind switch
            {
                "any" => new[] { PlaylistKind.Music, PlaylistKind.Soundboard },
                "music" => new[] { PlaylistKind.Music },
                "soundboard" => new[] { PlaylistKind.Soundboard },
                _ => throw new AgentToolException("\"kind\" is one of: music, soundboard, any."),
            };

            var result = new Dictionary<string, object>();
            foreach (var k in kinds)
            {
                var playlists = await AgentPlaylists.LoadAsync(context, k);
                var folders = await AgentFolders.LoadAsync(context, TreeEntryTypes.ForPlaylist(k));
                var inFolder = folders.Filter(args);
                result[k == PlaylistKind.Music ? "playlists" : "soundboards"] = new
                {
                    items = playlists
                        .Where(p => inFolder(p.Id))
                        .OrderBy(p => folders.Of(p.Id) ?? "", StringComparer.OrdinalIgnoreCase)
                        .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(p => AgentPlaylists.Describe(context, p, folders.Of(p.Id))),
                    folders = folders.Folders,
                };
            }
            return AgentToolResult.Json(result);
        }
    }

    public sealed class ControlPlaylistTool : IAgentTool
    {
        private readonly IPlaybackService playback;

        public ControlPlaylistTool(IPlaybackService playback) => this.playback = playback;
        public bool ReadOnly => false;

        public string Name => "control_playlist";
        public string Description =>
            "Plays, pauses, stops or skips a music playlist for everyone in the game, as the Playlists panel does: " +
            "action \"play\" (resumes a paused one), \"pause\", \"stop\", \"next\" or \"previous\" (track). Name the " +
            "playlist by id or name (list_playlists). Only who runs the game; the game must be running.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("action", "string", "play, pause, stop, next or previous.", true),
            ("playlistId", "string", "The playlist's id (list_playlists).", false),
            ("name", "string", "Or its name.", false));

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var action = (AgentArgs.String(args, "action") ?? "").Trim().ToLowerInvariant();
            if (action is not ("play" or "pause" or "stop" or "next" or "previous"))
                throw new AgentToolException("\"action\" is one of: play, pause, stop, next, previous.");
            var lobby = context.Lobby ?? throw new AgentToolException("The game isn't running: music plays only in a running game.");

            var playlists = await AgentPlaylists.LoadAsync(context, PlaylistKind.Music);
            var playlist = AgentPlaylists.Pick(playlists, AgentArgs.Guid(args, "playlistId"), AgentArgs.String(args, "name"), "playlist");
            var id = playlist.Id;
            var player = context.Call.Actor;

            switch (action)
            {
                case "play":
                    if (playlist.Resources.Count == 0)
                        throw new AgentToolException($"\"{playlist.Name}\" has no tracks to play.");
                    AgentPlaylists.Check(await playback.PlayPlaylistAsync(context.Mediator, lobby, player, id));
                    break;
                case "pause":
                    if (!lobby.ActivePlaylistPlaybacks.ContainsKey(id))
                        throw new AgentToolException($"\"{playlist.Name}\" isn't playing.");
                    AgentPlaylists.Check(await playback.PausePlaylistAsync(context.Mediator, lobby, player, id));
                    break;
                case "stop":
                    AgentPlaylists.Check(await playback.StopPlaylistAsync(context.Mediator, lobby, player, id));
                    break;
                default:
                    if (!lobby.ActivePlaylistPlaybacks.ContainsKey(id))
                        throw new AgentToolException($"\"{playlist.Name}\" isn't playing: play it first.");
                    var change = await playback.ChangeTrackAsync(context.Mediator, lobby, player, id, back: action == "previous");
                    AgentPlaylists.Check(change.Response);
                    if (change.Skipped)
                        throw new AgentToolException($"\"{playlist.Name}\" plays its tracks together: it has no next or previous track.");
                    break;
            }

            return AgentToolResult.Json(AgentPlaylists.Describe(context, playlist, null));
        }
    }

    public sealed class PlaySoundTool : IAgentTool
    {
        private readonly IPlaybackService playback;

        public PlaySoundTool(IPlaybackService playback) => this.playback = playback;
        public bool ReadOnly => false;

        public string Name => "play_sound";
        public string Description =>
            "Plays a sound from a soundboard for everyone in the game (a door creaking, thunder...), at the volume the GM " +
            "set, as the Soundboard panel does. Name it by its id or name (list_playlists, kind soundboard); a name found " +
            "on several soundboards needs soundboardId. Only who runs the game; the game must be running. Stop it with stop_sound.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("soundId", "string", "The sound's id (a track of a soundboard in list_playlists).", false),
            ("name", "string", "Or its name.", false),
            ("soundboardId", "string", "The soundboard it's on, when the name is on several.", false));

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var lobby = context.Lobby ?? throw new AgentToolException("The game isn't running: sounds play only in a running game.");
            var (board, sound) = await AgentPlaylists.FindSoundAsync(context, args);
            AgentPlaylists.Check(await playback.PlaySoundAsync(context.Mediator, context.GameId, lobby, context.Call.Actor, sound.Id!.Value, board.Id));
            return AgentToolResult.Json(new { played = sound.Name, soundboard = board.Name });
        }
    }

    public sealed class StopSoundTool : IAgentTool
    {
        private readonly IPlaybackService playback;

        public StopSoundTool(IPlaybackService playback) => this.playback = playback;
        public bool ReadOnly => false;

        public string Name => "stop_sound";
        public string Description =>
            "Stops a soundboard sound for everyone (by id or name, as play_sound), or every sound playing when none is " +
            "named. Music playlists stop with control_playlist. Only who runs the game; the game must be running.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("soundId", "string", "The sound's id.", false),
            ("name", "string", "Or its name. Neither: every sound stops.", false),
            ("soundboardId", "string", "The soundboard it's on, when the name is on several.", false));

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var lobby = context.Lobby ?? throw new AgentToolException("The game isn't running: no sound is playing.");
            if (AgentArgs.Guid(args, "soundId") == null && string.IsNullOrWhiteSpace(AgentArgs.String(args, "name")))
            {
                AgentPlaylists.Check(await playback.StopSoundAsync(context.Mediator, context.GameId, lobby, context.Call.Actor, null));
                return AgentToolResult.Json(new { stopped = "every sound" });
            }
            var (_, sound) = await AgentPlaylists.FindSoundAsync(context, args);
            AgentPlaylists.Check(await playback.StopSoundAsync(context.Mediator, context.GameId, lobby, context.Call.Actor, sound.Id));
            return AgentToolResult.Json(new { stopped = sound.Name });
        }
    }

    internal static class AgentPlaylists
    {
        public const string GmOnly = "Only who runs the game (the GM, co-GMs) sees and plays the playlists and soundboards.";

        public static async Task<List<PlaylistDTO>> LoadAsync(AgentToolContext context, PlaylistKind kind)
        {
            try
            {
                return await context.Mediator.Send(new GetPlaylistsCommand
                {
                    GameId = context.GameId,
                    Player = context.Call.Actor,
                    Kind = kind,
                }) ?? new List<PlaylistDTO>();
            }
            catch (PermissionException)
            {
                throw new AgentToolException(GmOnly);
            }
        }

        /// <summary>One playlist by id, else by name (case ignored); a clear error otherwise.</summary>
        public static PlaylistDTO Pick(List<PlaylistDTO> playlists, Guid? id, string? name, string what)
        {
            if (id is { } wanted)
                return playlists.FirstOrDefault(p => p.Id == wanted)
                    ?? throw new AgentToolException($"There is no {what} with id '{wanted}' (list_playlists).");
            name = name?.Trim();
            if (string.IsNullOrEmpty(name))
                throw new AgentToolException($"Name the {what}: its \"{what}Id\" or \"name\" (list_playlists).");
            var named = playlists.Where(p => string.Equals(p.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToList();
            return named.Count switch
            {
                1 => named[0],
                0 => throw new AgentToolException($"There is no {what} named \"{AgentJson.Clip(name, 100)}\". The {what}s: " +
                    $"{AgentJson.Clip(string.Join(", ", playlists.Select(p => p.Name)), 1000)}."),
                _ => throw new AgentToolException($"{named.Count} {what}s are named \"{AgentJson.Clip(name, 100)}\": give its {what}Id."),
            };
        }

        /// <summary>A sound (a soundboard's track) by id or name, with the soundboard it's played from.</summary>
        public static async Task<(PlaylistDTO Board, ResourceDTO Sound)> FindSoundAsync(AgentToolContext context, JsonElement args)
        {
            var boards = await LoadAsync(context, PlaylistKind.Soundboard);
            var boardId = AgentArgs.Guid(args, "soundboardId");
            if (boardId != null)
                boards = new List<PlaylistDTO> { Pick(boards, boardId, null, "soundboard") };

            var id = AgentArgs.Guid(args, "soundId");
            var name = AgentArgs.String(args, "name")?.Trim();
            if (id == null && string.IsNullOrEmpty(name))
                throw new AgentToolException("Name the sound: its \"soundId\" or \"name\" (list_playlists, kind soundboard).");

            var found = boards
                .SelectMany(b => (b.Resources ?? new()).Select(s => (Board: b, Sound: s)))
                .Where(x => id != null ? x.Sound.Id == id : string.Equals(x.Sound.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (found.Count == 0)
                throw new AgentToolException(id != null
                    ? $"No soundboard has a sound with id '{id}' (list_playlists, kind soundboard)."
                    : $"No soundboard has a sound named \"{AgentJson.Clip(name, 100)}\" (list_playlists, kind soundboard).");
            // The same file on several soundboards plays at each one's volume: which one, when asked by name.
            if (found.Select(x => x.Board.Id).Distinct().Count() > 1 && id == null)
                throw new AgentToolException($"\"{AgentJson.Clip(name, 100)}\" is on several soundboards " +
                    $"({string.Join(", ", found.Select(x => x.Board.Name))}): give soundboardId.");
            return found[0];
        }

        public static void Check(CommandResponse response)
        {
            switch (response)
            {
                case CommandResponse.Ok:
                case CommandResponse.NoChange:
                    return;
                case CommandResponse.NoPermission:
                    throw new AgentToolException(GmOnly);
                default:
                    throw new AgentToolException($"That didn't work ({response}).");
            }
        }

        public static object Describe(AgentToolContext context, PlaylistDTO playlist, string? folder)
        {
            var playback = context.Lobby != null && context.Lobby.ActivePlaylistPlaybacks.TryGetValue(playlist.Id, out var state) ? state : null;
            var tracks = playlist.Resources ?? new();
            var current = playback != null && playback.CurrentTrackIndex >= 0 && playback.CurrentTrackIndex < playback.TrackOrder.Count
                ? playback.TrackOrder[playback.CurrentTrackIndex]
                : (Guid?)null;
            return new
            {
                id = playlist.Id,
                name = playlist.Name,
                description = string.IsNullOrWhiteSpace(playlist.Description) ? null : AgentJson.Clip(playlist.Description, 200),
                folder,
                mode = playlist.Mode == PlaybackMode.Concurrent ? "together" : "one after another",
                shuffle = playlist.Shuffle ? true : (bool?)null,
                repeat = playlist.Repeat ? true : (bool?)null,
                state = playback == null ? "stopped" : playback.IsPaused ? "paused" : "playing",
                currentTrack = current is { } id ? tracks.FirstOrDefault(t => t.Id == id)?.Name : null,
                trackCount = tracks.Count,
                tracks = tracks.Take(ListPlaylistsTool.MaxTracksListed).Select(t => new { id = t.Id, name = t.Name }),
            };
        }
    }
}
