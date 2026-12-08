using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NordvikManager.Application.Commands.Resources;
using NordvikManager.Application.Commands.Resoures;
using NordvikManager.Application.Extension;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Services.Agents.Tools
{
    // The game's materials (resources: pictures, sounds, token files, card pages, data) for AIs:
    // what the player may list (their own, or every one for who runs the game), and the text of one.

    public sealed class ListMaterialsTool : IAgentTool
    {
        public const int MaxListed = 200;

        public string Name => "list_materials";
        public string Description =>
            "Lists the game's materials (pictures, sounds, token files, card pages and other files) you can see: " +
            "your own, or all of them if you run the game. Each has an id, a key (the name actions, cards and token " +
            "files refer to it by, when it has one), a name and a type. kind narrows it: \"json\" for token files and " +
            "other data, \"text\", \"image\", \"audio\" or \"video\". Each says the folder it's in (as in the Materials " +
            "panel), and the answer lists every folder: folder narrows it to one. Read one with read_material.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("kind", "string", "json, text, image, audio, video, or any (default).", false),
            ("search", "string", "Only materials whose name or key contains this (case ignored).", false),
            (AgentFolders.ArgName, "string", AgentFolders.ArgHelp, false),
            ("limit", "integer", $"How many to list (1-{MaxListed}, default 50).", false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var kind = (AgentArgs.String(args, "kind") ?? "any").Trim().ToLowerInvariant();
            if (!AgentMaterials.Kinds.Contains(kind))
                throw new AgentToolException($"\"kind\" is one of: {string.Join(", ", AgentMaterials.Kinds)}.");
            var search = AgentArgs.String(args, "search")?.Trim();
            var limit = AgentArgs.Int(args, "limit", 50, 1, MaxListed);

            var (_, resources) = await context.Mediator.Send(new GetResourcesCommand
            {
                GameId = context.GameId,
                Player = context.Call.Actor,
            });
            var folders = await AgentFolders.LoadAsync(context, AgentFolders.Materials);
            var inFolder = folders.Filter(args);

            var matching = resources
                .Where(r => inFolder(r.Id))
                .Where(r => kind == "any" || AgentMaterials.KindOf(r.MimeType, r.Key ?? r.Name) == kind)
                .Where(r => string.IsNullOrEmpty(search)
                    || (r.Name?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (r.Key?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
                .OrderBy(r => r.Key ?? r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return AgentToolResult.Json(new
            {
                total = matching.Count,
                materials = matching.Take(limit).Select(r => new
                {
                    id = r.Id,
                    key = r.Key,
                    name = r.Name,
                    type = AgentMaterials.KindOf(r.MimeType, r.Key ?? r.Name),
                    folder = folders.Of(r.Id),
                    owner = r.PlayerName,
                }),
                folders = folders.Folders,
            });
        }
    }

    public sealed class ReadMaterialTool : IAgentTool
    {
        /// <summary>Characters per call: a longer file is read in parts (offset, nextOffset).</summary>
        public const int PageLength = 30_000;

        public string Name => "read_material";
        public string Description =>
            "Reads a text material (a token file, card page, script or other JSON or text) by id or key, e.g. " +
            "{ key: \"basics_token_generic.json\" }. A long one comes in parts: pass the nextOffset you got as offset " +
            "for the next. Pictures, sounds and videos can't be read.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("id", "string", "The material's id (list_materials).", false),
            ("key", "string", "Or its key.", false),
            ("offset", "integer", "Where to start, in characters (default 0).", false));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "id");
            var key = AgentArgs.String(args, "key")?.Trim();
            if (id == null && string.IsNullOrEmpty(key))
                throw new AgentToolException("Give the material's \"id\" or \"key\" (list_materials).");

            var (bytes, mimeType) = await context.Mediator.Send(new GetResourceDataCommand
            {
                GameID = context.GameId,
                Player = context.Call.Actor,
                ID = id,
                Key = id == null ? key : null,
            });
            if (bytes == null)
                throw new AgentToolException($"No material {(id != null ? $"with id '{id}'" : $"with key '{key}'")} in this game.");

            var kind = AgentMaterials.KindOf(mimeType.GetDescriptionValue(), key);
            if (kind is "image" or "audio" or "video" || mimeType == MimeType.PDF)
                throw new AgentToolException($"That material is {(kind == "other" ? "a PDF" : $"a {kind} file")}: only text can be read.");
            var text = AgentMaterials.AsText(bytes)
                ?? throw new AgentToolException("That material isn't text (it holds binary data): only text can be read.");

            var offset = AgentArgs.Int(args, "offset", 0, 0, int.MaxValue);
            if (offset > text.Length)
                throw new AgentToolException($"\"offset\" is past the end: the material is {text.Length} characters long.");
            var length = Math.Min(PageLength, text.Length - offset);
            var end = offset + length;

            return AgentToolResult.Json(new
            {
                type = kind,
                length = text.Length,
                offset,
                nextOffset = end < text.Length ? end : (int?)null,
                content = text.Substring(offset, length),
            });
        }
    }

    internal static class AgentMaterials
    {
        public static readonly string[] Kinds = { "any", "json", "text", "image", "audio", "video" };

        /// <summary>
        /// A material's kind from its MIME type ("application/json" → json, "image/png" → image),
        /// else from its name's extension (a file stored without a type).
        /// </summary>
        public static string KindOf(string? mimeType, string? name = null)
        {
            var type = (mimeType ?? string.Empty).ToLowerInvariant();
            if (type.Contains("json")) return "json";
            if (type.StartsWith("image/")) return "image";
            if (type.StartsWith("audio/")) return "audio";
            if (type.StartsWith("video/")) return "video";
            if (type.StartsWith("text/")) return "text";
            var extension = System.IO.Path.GetExtension(name ?? string.Empty).ToLowerInvariant();
            return extension switch
            {
                ".json" => "json",
                ".txt" or ".md" or ".html" or ".htm" or ".css" or ".js" or ".csv" or ".svg" => "text",
                _ => "other",
            };
        }

        /// <summary>The bytes as UTF-8 text, or null when they aren't text.</summary>
        public static string? AsText(byte[] bytes)
        {
            try
            {
                var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
                if (text.Length > 0 && text[0] == '﻿')
                    text = text[1..];
                return text.Contains('\0') ? null : text;
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }
    }
}
