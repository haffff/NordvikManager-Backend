namespace NordvikManager.Application.Services
{
    /// <summary>What a material is to people (a picture, a sound...), for Find and the AI tools.</summary>
    public static class MaterialKinds
    {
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
    }
}
