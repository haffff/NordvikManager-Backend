using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Enums;

namespace NordvikManager.Application.ActionTemplates
{
    /// <summary>The templates that come with NordvikManager: BuiltIn/*.json, embedded, in the format addons use.</summary>
    public static class BuiltInActionTemplates
    {
        private const string Folder = "NordvikManager.ActionTemplates.";

        private static readonly Lazy<IReadOnlyList<ActionTemplateModel>> Loaded = new(() =>
        {
            var assembly = typeof(BuiltInActionTemplates).Assembly;
            return assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith(Folder, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(name =>
                {
                    using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                    return ActionTemplateFile.Parse(reader.ReadToEnd());
                })
                .ToList();
        });

        public static IReadOnlyList<ActionTemplateModel> All => Loaded.Value;
    }
}
