using System;
using System.Collections.Generic;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>An image or property pack shared on Central (its GET api/content).</summary>
    public class CentralContentItem
    {
        public Guid Id { get; set; }
        /// <summary>map, portrait, token or property_pack.</summary>
        public string? Type { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public List<string> Tags { get; set; } = new();
        public string? Licence { get; set; }
        public string? Author { get; set; }
        public string? SourceUrl { get; set; }
        /// <summary>png, jpeg, webp, or json for a property pack.</summary>
        public string? Format { get; set; }
        public long Size { get; set; }
        /// <summary>An image's, in pixels.</summary>
        public int? Width { get; set; }
        public int? Height { get; set; }
        public string? Sha256 { get; set; }
        /// <summary>A property pack's: the key of the template it's for, and how many cards it has.</summary>
        public string? Template { get; set; }
        public int? Entries { get; set; }
        /// <summary>Set when the file isn't on Central but on its owner's host.</summary>
        public CentralContentLink? Link { get; set; }
        public CentralContentOwner? Owner { get; set; }
        public string? CreatedAt { get; set; }

        /// <summary>The material it is in the game asked about, when it was added there; not from Central.</summary>
        public Guid? MaterialId { get; set; }
    }

    public class CentralContentLink
    {
        public string? Url { get; set; }
        /// <summary>ok or unreachable, when Central last looked (a changed one isn't listed).</summary>
        public string? State { get; set; }
    }

    public class CentralContentOwner
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
    }

    public class CentralContentPage
    {
        public List<CentralContentItem> Data { get; set; } = new();
        public int Page { get; set; }
        public int Total { get; set; }
        public int PageSize { get; set; }
    }

    /// <summary>What to list: words, a type, a tag, a page; all optional.</summary>
    public sealed record CentralContentQuery(string? Search = null, string? Type = null, string? Tag = null, int Page = 1);

    /// <summary>Central's shared content can't be had; the message is for the user.</summary>
    public class CentralContentException : Exception
    {
        /// <summary>The GM server couldn't reach Central, or Central failed.</summary>
        public const string Unreachable = "unreachable";
        /// <summary>A Central without shared content (an older one).</summary>
        public const string Unsupported = "unsupported";
        /// <summary>The user isn't logged in to Central here.</summary>
        public const string LoginNeeded = "central_login";

        public CentralContentException(int status, string message, string? code = null) : base(message)
        {
            Status = status;
            Code = code;
        }

        /// <summary>What to answer the app with; never 401, which would mean its login here.</summary>
        public int Status { get; }

        /// <summary>One of the above, or Central's own (not_trusted, ...).</summary>
        public string? Code { get; }
    }
}
