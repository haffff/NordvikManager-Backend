using System.Text.Json.Nodes;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Assistant;
using NordvikManager.Infrastructure.Services.Settings;

namespace NordvikManager.Application.Commands.ServerSettings
{
    internal class TestAssistantConnectionCommandHandler : HandlerBase<TestAssistantConnectionCommand, string>
    {
        private readonly IServerSettingsStore store;
        private readonly IChatModelClient client;

        public TestAssistantConnectionCommandHandler(IDbContext dbContext, IMapper mapper, IServerSettingsStore store, IChatModelClient client) : base(dbContext, mapper)
        {
            this.store = store;
            this.client = client;
        }

        public override async Task<string> Handle(TestAssistantConnectionCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var assistant = store.Load().Assistant;
            if (!assistant.IsConfigured)
                throw new ServerSettingsException("Set the provider's address and model first.");

            var reply = await client.CompleteAsync(
                NordvikManager.Application.Commands.Assistant.GetAssistantRunConfigCommandHandler.EndpointOf(assistant),
                new[] { new JsonObject { ["role"] = "user", ["content"] = "Reply with the single word OK." } },
                null,
                cancellationToken);
            return string.IsNullOrWhiteSpace(reply.Content) ? "(an empty answer)" : reply.Content.Trim();
        }
    }
}
