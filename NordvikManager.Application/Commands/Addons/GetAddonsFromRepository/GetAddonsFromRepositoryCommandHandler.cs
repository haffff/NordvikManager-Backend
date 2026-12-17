using NordvikManager.Application.Mapping;
using NordvikManager.Application.DataTransferObjects;
using NordvikManager.Application.Services;
using NordvikManager.Infrastructure.Interfaces;
using MediatR;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NordvikManager.Application.Commands.Addons.GetAddonsFromRepository
{
    internal class GetAddonsFromRepositoryCommandHandler : IRequestHandler<GetAddonsFromRepositoryCommand, List<RegistryAddonDto>>
    {
        private readonly IMapper mapper;
        private readonly IAddonRepositoryService addonRepository;
        private readonly IBuiltInAddons builtInAddons;

        public GetAddonsFromRepositoryCommandHandler(IMapper mapper, IAddonRepositoryService addonRepository, IBuiltInAddons builtInAddons)
        {
            this.mapper = mapper;
            this.addonRepository = addonRepository;
            this.builtInAddons = builtInAddons;
        }
        public async Task<List<RegistryAddonDto>> Handle(GetAddonsFromRepositoryCommand request, CancellationToken cancellationToken)
        {
            var repoString = await addonRepository.GetRepository();

            JObject repo = JObject.Parse(repoString);
            if (repo == null || repo["repository"] == null)
            {
                throw new Exception("Repository is not valid");
            }
            var repoToken = repo["repository"]
                ?? throw new Exception("Repository JSON is missing the 'repository' array.");
            var registry = repoToken.ToObject<List<RegistryAddonDto>>() ?? new List<RegistryAddonDto>();

            // The built-in addons (e.g. basics) aren't in the registry, but they're addons a game
            // has or can get: listed first, so the Addons panel shows them installed, or with an
            // update when the server ships a newer copy. A registry entry with the same key loses.
            var builtIns = builtInAddons.GetAll()
                .Select(b => new RegistryAddonDto { Key = b.Key, Name = b.Name ?? b.Key, Description = b.Description, Version = b.Version, BuiltIn = true })
                .ToList();
            return builtIns.Concat(registry.Where(r => builtIns.All(b => b.Key != r.Key))).ToList();
        }
    }
}

