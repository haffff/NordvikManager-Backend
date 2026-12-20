using Microsoft.Extensions.DependencyInjection;
using NordvikManager.Services;
using NordvikManager.Services.Agents;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets.Handlers;

namespace NordvikManager
{
    /// <summary>
    /// The real-time layer's services, the same in every GM host (the native server and the
    /// browser-wasm host). Each host adds what is its own: the WebRTC stack
    /// (<see cref="IPeerConnectionFactory"/>), how tunnelled REST requests are answered
    /// (<see cref="IWebRTCApiDispatcher"/>) and how Central tokens are refreshed.
    /// </summary>
    public static class RealTimeLayerModule
    {
        public static void Register(IServiceCollection services)
        {
            services.AddScoped<IWebSocketTokenValidator, WebSocketTokenValidator>();
            services.AddScoped<NordvikManager.Application.Interfaces.IGameEventLogger, LobbyGameEventLogger>();
            services.AddScoped<ILobbyService, LobbyService>();
            services.AddSingleton<IPlaybackService, PlaybackService>();
            RegisterGameServices(services);
            services.AddScoped<IActionProcessingService, ActionProcessingService>();
            services.AddSingleton<ILobbyRegistry, LobbyRegistry>();
            services.AddSingleton<ISignalingService, SignalingService>();
            services.AddSingleton<IWebRTCSessionService, WebRTCSessionService>();
            services.AddSingleton<WebRTC.Traffic.ITrafficMeters, WebRTC.Traffic.TrafficMeters>();
            services.AddSingleton<IAgentToolCatalog, AgentToolCatalog>();
            services.AddSingleton<IAssistantService, AssistantService>();

            // WebSocket-command handlers, action steps and AI tools live in this assembly, found by reflection.
            foreach (var type in typeof(RealTimeLayerModule).Assembly.GetTypes())
            {
                if (type.GetInterface(nameof(IWebSocketHandler)) != null)
                    services.AddScoped(typeof(IWebSocketHandler), type);
                if (type.GetInterface(nameof(IActionStepDefinition)) != null)
                    services.AddSingleton(typeof(IActionStepDefinition), type);
                if (type.IsClass && !type.IsAbstract && type.GetInterface(nameof(IAgentTool)) != null)
                    services.AddSingleton(typeof(IAgentTool), type);
            }
        }

        /// <summary>
        /// The game services the action steps and the AI tools share (one per kind of thing, as
        /// <see cref="IPlaybackService"/>): what a step or a tool does to the game is written once.
        /// </summary>
        public static void RegisterGameServices(IServiceCollection services)
        {
            services.AddSingleton<IMapService, MapService>();
            services.AddSingleton<IElementService, ElementService>();
            services.AddSingleton<ICardService, CardService>();
            services.AddSingleton<IPropertyService, PropertyService>();
            services.AddSingleton<ITurnOrderService, TurnOrderService>();
            services.AddSingleton<IFolderService, FolderService>();
            services.AddSingleton<ITemplateService, TemplateService>();
            services.AddSingleton<ILayoutService, LayoutService>();
        }
    }
}
