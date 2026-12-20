using System.Reflection;

namespace NordvikManager.Application.Services
{
    /// <summary>The version of the running app, for addons that need a minimum one.</summary>
    public interface IAppVersion
    {
        /// <summary>Null when the build has none (then nothing is refused).</summary>
        string? Version { get; }
    }

    /// <summary>
    /// The host program's build version. Release builds stamp it; a server run from source and the
    /// browser host have the SDK's default (1.0.0), which is newer than any release so far.
    /// </summary>
    public class EntryAssemblyVersion : IAppVersion
    {
        public string? Version { get; } = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
    }
}
