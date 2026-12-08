using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NordvikManager.Application.Commands.Playlist.GetPlaylists;
using NordvikManager.Application.Exceptions;
using NordvikManager.Application.Services;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Services.Agents.Tools
{
    // The game's playlists (music) and soundboards for AIs: what's there, in which folder, and
    // what's playing. Those panels are the GM's, so only who runs the game sees them.

    public sealed class ListPlaylistsTool : IAgentTool
    {
        public const int MaxTracksListed = 100;

        public string Name => "list_playlists";
        public string Description =>
            "The game's playlists (music) and soundboards (sound effects), as in the Playlists and Soundboard panels: " +
            "each with its tracks, the folder it's in, and whether it's playing now. Only who runs the game sees them. " +
            "kind narrows it: \"music\" or \"soundboard\"; folder to one folder (the answer lists every folder of each).";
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
                List<NordvikManager.Application.DataTransferObjects.Game.PlaylistDTO> playlists;
                try
                {
                    playlists = await context.Mediator.Send(new GetPlaylistsCommand
                    {
                        GameId = context.GameId,
                        Player = context.Call.Actor,
                        Kind = k,
                    });
                }
                catch (PermissionException)
                {
                    throw new AgentToolException("Only who runs the game (the GM, co-GMs) sees the playlists and soundboards.");
                }

                var folders = await AgentFolders.LoadAsync(context, TreeEntryTypes.ForPlaylist(k));
                var inFolder = folders.Filter(args);
                result[k == PlaylistKind.Music ? "playlists" : "soundboards"] = new
                {
                    items = playlists
                        .Where(p => inFolder(p.Id))
                        .OrderBy(p => folders.Of(p.Id) ?? "", StringComparer.OrdinalIgnoreCase)
                        .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(p => Describe(context, p, folders)),
                    folders = folders.Folders,
                };
            }
            return AgentToolResult.Json(result);
        }

        private static object Describe(AgentToolContext context, NordvikManager.Application.DataTransferObjects.Game.PlaylistDTO playlist, AgentFolders folders)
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
                folder = folders.Of(playlist.Id),
                mode = playlist.Mode == PlaybackMode.Concurrent ? "together" : "one after another",
                shuffle = playlist.Shuffle ? true : (bool?)null,
                repeat = playlist.Repeat ? true : (bool?)null,
                state = playback == null ? "stopped" : playback.IsPaused ? "paused" : "playing",
                currentTrack = current is { } id ? tracks.FirstOrDefault(t => t.Id == id)?.Name : null,
                trackCount = tracks.Count,
                tracks = tracks.Take(MaxTracksListed).Select(t => new { id = t.Id, name = t.Name }),
            };
        }
    }
}
