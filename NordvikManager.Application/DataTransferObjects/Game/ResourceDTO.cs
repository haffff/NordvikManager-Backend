using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NordvikManager.Application.DataTransferObjects.Game
{
    public class ResourceDTO
    {
        public string Name { get; set; }
        public string? Key { get; set; }
        public string? Path { get; set; }
        public ResourceStorageKind Storage { get; set; }
        public Guid? Id { get; set; }
        public byte[]? Data { get; set; }
        public string MimeType { get; set; }

        /// <summary>For audio: how loud this file plays, 0..1. Null = full (on update: unchanged).</summary>
        public double? Volume { get; set; }
        /// <summary>Credits of a material added from Central's shared content; null for others. Not changed by an update.</summary>
        public string? Author { get; set; }
        public string? Licence { get; set; }
        public string? SourceUrl { get; set; }
        public string? CentralContentId { get; set; }
        public Guid PlayerId { get; set; }
        public string? PlayerName { get; set; }
    }
}
