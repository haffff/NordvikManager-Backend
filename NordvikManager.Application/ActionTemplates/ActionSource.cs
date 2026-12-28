namespace NordvikManager.Application.ActionTemplates
{
    /// <summary>An action's Source: which template it was made from.</summary>
    public static class ActionSource
    {
        private const string Addon = "addon:";

        /// <summary>The addon and template of "addon:key/template"; null for any other source.</summary>
        public static (string AddonKey, string TemplateKey)? OfAddon(string? source)
        {
            if (source == null || !source.StartsWith(Addon, StringComparison.Ordinal))
                return null;
            // A template's key has no "/"; an addon's might.
            var slash = source.LastIndexOf('/');
            return slash < Addon.Length ? (source[Addon.Length..], string.Empty) : (source[Addon.Length..slash], source[(slash + 1)..]);
        }
    }
}
