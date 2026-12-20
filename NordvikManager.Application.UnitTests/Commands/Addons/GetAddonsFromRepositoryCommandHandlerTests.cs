using NordvikManager.Application.Commands.Addons.GetAddonsFromRepository;
using NordvikManager.Application.Services;
using NordvikManager.Infrastructure.Interfaces;
using Moq;
using Newtonsoft.Json;

namespace NordvikManager.Application.UnitTests.Commands.Addons
{
    public class GetAddonsFromRepositoryCommandHandlerTests : HandlerTestBase
    {
        private readonly Mock<IAddonRepositoryService> _repository = new();
        private readonly Mock<IBuiltInAddons> _builtIns = new();

        public GetAddonsFromRepositoryCommandHandlerTests() => _builtIns.Setup(b => b.GetAll()).Returns(Array.Empty<BuiltInAddon>());

        private GetAddonsFromRepositoryCommandHandler Handler() => new(Mapper, _repository.Object, _builtIns.Object);

        [Fact]
        public async Task Handle_ListsBuiltInAddonsFirst_AndTheirRegistryEntryIsDropped()
        {
            _builtIns.Setup(b => b.GetAll()).Returns(new[] { new BuiltInAddon("basics", "Basics", "Tokens and notes", "0.1.5", "basics.zip", Array.Empty<byte>()) });
            _repository.Setup(r => r.GetRepository()).ReturnsAsync(
                "{\"repository\":[{\"key\":\"dnd5e\",\"name\":\"DnD 5e\"},{\"key\":\"basics\",\"name\":\"Registry copy\",\"version\":\"0.0.1\"}]}");

            var result = await Handler().Handle(new GetAddonsFromRepositoryCommand(), CancellationToken.None);

            Assert.Equal(new[] { "basics", "dnd5e" }, result.Select(a => a.Key));
            Assert.True(result[0].BuiltIn);
            Assert.Equal("0.1.5", result[0].Version);
            Assert.Equal("Basics", result[0].Name);
            Assert.False(result[1].BuiltIn);
        }

        [Fact]
        public async Task Handle_ValidRepositoryJson_ReturnsAddonList()
        {
            _repository.Setup(r => r.GetRepository()).ReturnsAsync(
                "{\"repository\":[{\"name\":\"DnD 5e\",\"key\":\"dnd5e\",\"version\":\"1.0\"}]}");

            var result = await Handler().Handle(new GetAddonsFromRepositoryCommand(), CancellationToken.None);

            Assert.Single(result);
            Assert.Equal("dnd5e", result[0].Key);
        }

        [Fact]
        public async Task Handle_KeepsCategoriesReadmeAndDependencies()
        {
            _repository.Setup(r => r.GetRepository()).ReturnsAsync(
                "{\"repository\":[{\"key\":\"poll\",\"name\":\"Poll\",\"categories\":[\"tools\"]," +
                "\"readme\":\"https://raw.githubusercontent.com/h/X/poll-0.1.0/poll/README.md\"," +
                "\"dependencies\":[{\"key\":\"basics\",\"version\":\"1.0.0\"}]}]}");

            var result = await Handler().Handle(new GetAddonsFromRepositoryCommand(), CancellationToken.None);

            var poll = Assert.Single(result);
            Assert.Equal(new[] { "tools" }, poll.Categories);
            Assert.Equal("https://raw.githubusercontent.com/h/X/poll-0.1.0/poll/README.md", poll.Readme);
            Assert.Equal("basics", Assert.Single(poll.Dependencies!).Key);
        }

        [Fact]
        public async Task Handle_EmptyRepositoryArray_ReturnsEmptyList()
        {
            _repository.Setup(r => r.GetRepository()).ReturnsAsync("{\"repository\":[]}");

            var result = await Handler().Handle(new GetAddonsFromRepositoryCommand(), CancellationToken.None);

            Assert.Empty(result);
        }

        [Fact]
        public async Task Handle_MissingRepositoryKey_ThrowsException()
        {
            _repository.Setup(r => r.GetRepository()).ReturnsAsync("{\"other\":[]}");

            await Assert.ThrowsAsync<Exception>(() => Handler().Handle(new GetAddonsFromRepositoryCommand(), CancellationToken.None));
        }

        [Fact]
        public async Task Handle_MalformedJson_ThrowsJsonReaderException()
        {
            _repository.Setup(r => r.GetRepository()).ReturnsAsync("not json");

            await Assert.ThrowsAsync<JsonReaderException>(() => Handler().Handle(new GetAddonsFromRepositoryCommand(), CancellationToken.None));
        }
    }
}
