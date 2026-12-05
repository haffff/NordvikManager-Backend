using NordvikManager.Data.Contexts;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services;
using NordvikManager.Infrastructure.Services.Backup;
using NordvikManager.Infrastructure.Services.Proxy;
using NordvikManager.Infrastructure.Services.Sandbox;
using NordvikManager.Infrastructure.Services.Settings;
using NordvikManager.Infrastructure.Services.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace NordvikManager.Infrastructure
{
    public class InfrastructureLayerModule
    {
        /// <param name="useOtherDatabase">
        /// The database when <c>UseSqlite</c> is off, set up by the host on the options with the
        /// <c>ConnectionStrings:DBData</c> connection string (the native server: MySQL). Infrastructure
        /// itself carries only SQLite.
        /// </param>
        public static void Register(IServiceCollection services, IConfiguration configuration,
            Action<DbContextOptionsBuilder, string?>? useOtherDatabase = null)
        {
            var connectionString = configuration.GetSection("ConnectionStrings")["DBData"];
            var useSqlite = configuration.GetValue<bool>("UseSqlite");

            // Split queries by default: loading several collections of a game in one joined
            // query multiplies their row counts (e.g. resources × tree entries ran into tens of
            // millions of rows and SQLite failed with "disk full" sorting them).
            if (useSqlite)
                services.AddDbContext<IDbContext, DndOneContext>(options => options.UseSqlite(connectionString,
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));
            else if (useOtherDatabase != null)
                services.AddDbContext<IDbContext, DndOneContext>(options => useOtherDatabase(options, connectionString));
            else
                throw new InvalidOperationException("UseSqlite is off, but this host provides no other database.");

            services.AddSingleton<IFileStorageProvider, LocalFileStorageProvider>();
            services.AddSingleton<IUploadStore, LocalUploadStore>();
            services.TryAddSingleton(TimeProvider.System);
            services.AddSingleton(BackupOptions.FromConfiguration(configuration));
            services.AddSingleton<IBackupService>(sp => new BackupService(sp.GetRequiredService<BackupOptions>(), sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IBackupScheduleStore, BackupScheduleStore>();
            services.AddSingleton<ScheduledBackupRunner>();
            services.AddScoped<IAddonRepositoryService, AddonRepositoryService>();
            services.AddScoped<IVersionService, VersionService>();
            services.AddHttpClient();
            // The in-game assistant's model (/ai): its own timeout per request (server setting).
            services.AddHttpClient(NordvikManager.Infrastructure.Services.Assistant.OpenAiCompatibleChatClient.HttpClientName,
                client => client.Timeout = System.Threading.Timeout.InfiniteTimeSpan);
            services.AddSingleton<NordvikManager.Infrastructure.Services.Assistant.IChatModelClient, NordvikManager.Infrastructure.Services.Assistant.OpenAiCompatibleChatClient>();
            services.AddSingleton(ServerSettingsOptions.FromConfiguration(configuration));
            services.AddSingleton<IServerSettingsStore, ServerSettingsStore>();
            // appsettings hosts plus the ones saved from Application Settings, kept current on every save.
            services.AddSingleton(sp =>
            {
                var proxy = ProxyOptions.FromConfiguration(configuration);
                var logger = sp.GetService<ILoggerFactory>()?.CreateLogger<ProxyOptions>();
                foreach (var entry in proxy.Ignored)
                    logger?.LogWarning(ProxyOptions.ConfigKey + ": ignoring \"{Entry}\" — use a host or host:port, e.g. localhost:37840", entry);

                var store = sp.GetRequiredService<IServerSettingsStore>();
                if (store.LoadError != null)
                    logger?.LogWarning("Server settings: {Error}", store.LoadError);
                foreach (var entry in proxy.SetRuntimeHosts(store.Load().Security.ProxyAllowedPrivateHosts))
                    logger?.LogWarning("server-settings.json: ignoring private host \"{Entry}\" — use a host or host:port, e.g. localhost:37840", entry);
                store.Changed += settings => proxy.SetRuntimeHosts(settings.Security.ProxyAllowedPrivateHosts);
                return proxy;
            });
            // appsettings origins (or the defaults) plus the saved ones; the card sandbox CSP follows every save.
            services.AddSingleton(sp =>
            {
                var logger = sp.GetRequiredService<ILogger<SandboxOrigins>>();
                var origins = new SandboxOrigins(configuration, logger);
                var store = sp.GetRequiredService<IServerSettingsStore>();
                foreach (var entry in origins.SetRuntimeOrigins(store.Load().Security.SandboxAllowedOrigins))
                    logger.LogWarning("server-settings.json: ignoring sandbox origin \"{Origin}\" — use an https origin such as https://cdn.example.com", entry);
                store.Changed += settings => origins.SetRuntimeOrigins(settings.Security.SandboxAllowedOrigins);
                return origins;
            });
            // appsettings AddonsConfiguration, replaced by what the local admin saved, per value.
            services.AddSingleton(sp =>
            {
                var registry = AddonRegistryOptions.FromConfiguration(configuration);
                var store = sp.GetRequiredService<IServerSettingsStore>();
                registry.SetRuntime(store.Load().Addons);
                store.Changed += settings => registry.SetRuntime(settings.Addons);
                return registry;
            });
            services.AddProxyHttpClient();
            services.AddScoped<IProxyHttpService, ProxyHttpService>();
        }
    }
}
