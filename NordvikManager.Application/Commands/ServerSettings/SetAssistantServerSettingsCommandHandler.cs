using NordvikManager.Application.DataTransferObjects.ServerSettings;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Settings;

namespace NordvikManager.Application.Commands.ServerSettings
{
    internal class SetAssistantServerSettingsCommandHandler : HandlerBase<SetAssistantServerSettingsCommand, ServerSettingsDTO>
    {
        public const int MaxRounds = 20;
        public const int MinTimeout = 5, MaxTimeout = 600;
        private readonly ServerSettingsView settings;

        public SetAssistantServerSettingsCommandHandler(IDbContext dbContext, IMapper mapper, ServerSettingsView settings) : base(dbContext, mapper)
        {
            this.settings = settings;
        }

        public override async Task<ServerSettingsDTO> Handle(SetAssistantServerSettingsCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            settings.ThrowIfLocked();

            var baseUrl = Blank(request.BaseUrl)?.TrimEnd('/');
            var model = Blank(request.Model);
            if (baseUrl != null && !(Uri.TryCreate(baseUrl, UriKind.Absolute, out var url) && (url.Scheme == "http" || url.Scheme == "https")))
                throw new ServerSettingsException("The AI provider's address is a web address, e.g. https://api.openai.com/v1.");
            if ((baseUrl == null) != (model == null))
                throw new ServerSettingsException("Set both the provider's address and the model, or neither (no assistant).");
            if (request.MaxToolRounds is < 1 or > MaxRounds)
                throw new ServerSettingsException($"Tool calls per question: 1 to {MaxRounds}.");
            if (request.TimeoutSeconds is < MinTimeout or > MaxTimeout)
                throw new ServerSettingsException($"The time limit is {MinTimeout} to {MaxTimeout} seconds.");

            settings.Store.Update(s =>
            {
                var assistant = s.Assistant;
                var newKey = Blank(request.ApiKey);
                var addressChanged = !string.Equals(assistant.BaseUrl?.TrimEnd('/'), baseUrl, StringComparison.OrdinalIgnoreCase);
                if (newKey != null)
                    assistant.ApiKey = newKey;
                else if (request.ClearApiKey || addressChanged || baseUrl == null)
                    assistant.ApiKey = null;

                assistant.BaseUrl = baseUrl;
                assistant.Model = model;
                assistant.MaxToolRounds = request.MaxToolRounds;
                assistant.TimeoutSeconds = request.TimeoutSeconds;
            });
            return settings.ToDto();
        }

        private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
