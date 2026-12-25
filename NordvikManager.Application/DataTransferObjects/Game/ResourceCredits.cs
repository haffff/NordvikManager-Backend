using NordvikManager.Domain.Entities.Resources;

namespace NordvikManager.Application.DataTransferObjects.Game
{
    /// <summary>Who made a material, under which licence, and where it's from: kept with one added from Central's shared content.</summary>
    public sealed class ResourceCredits
    {
        public string? Author { get; set; }
        /// <summary>Central's key for it, e.g. "cc-by-4.0".</summary>
        public string? Licence { get; set; }
        public string? SourceUrl { get; set; }
        /// <summary>The item's id on Central.</summary>
        public string? CentralContentId { get; set; }

        /// <summary>Null when there is nothing to credit.</summary>
        public static ResourceCredits? Of(ResourceModel model) =>
            (model.Author ?? model.Licence ?? model.SourceUrl ?? model.CentralContentId) == null ? null : new ResourceCredits
            {
                Author = model.Author,
                Licence = model.Licence,
                SourceUrl = model.SourceUrl,
                CentralContentId = model.CentralContentId,
            };

        /// <summary>
        /// Sets a material's credits; null clears them, as when its file is replaced by another.
        /// They may come from an imported file, so texts are cut and the link, which people
        /// click, is a web address or nothing.
        /// </summary>
        public static void Set(ResourceModel model, ResourceCredits? credits)
        {
            model.Author = Text(credits?.Author, 200);
            model.Licence = Text(credits?.Licence, 50);
            model.CentralContentId = Text(credits?.CentralContentId, 50);
            var link = Text(credits?.SourceUrl, 500);
            model.SourceUrl = Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? link : null;
        }

        private static string? Text(string? value, int max)
        {
            value = value?.Trim();
            return string.IsNullOrEmpty(value) ? null : value.Length > max ? value[..max] : value;
        }
    }
}
