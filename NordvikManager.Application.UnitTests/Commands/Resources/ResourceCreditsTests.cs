using MediatR;
using Moq;
using NordvikManager.Application.Commands.Resources.FindContentResources;
using NordvikManager.Application.Commands.Resources.SetResource;
using NordvikManager.Application.Commands.Resources.UpdateResourceData;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Application.Extension;
using NordvikManager.Domain.Entities.Resources;

namespace NordvikManager.Application.UnitTests.Commands.Resources
{
    // The credits of a material added from Central's shared content belong to its file.
    public class ResourceCreditsTests : ResourceDataHandlerTestBase
    {
        private static readonly ResourceCredits Ann = new() { Author = "Ann", Licence = "cc-by-4.0", SourceUrl = "https://example.com/mill", CentralContentId = "item-1" };

        private ResourceModel Credited(NordvikManager.Domain.Entities.BattleMap.GameModel game, byte[] data)
        {
            var resource = SeedResource(game, PlayerId, key: "mill", data: data);
            resource.ContentHash = NordvikManager.Application.Services.ResourceVersions.HashOf(data);
            ResourceCredits.Set(resource, Ann);
            Db.SaveChanges();
            return resource;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ReplacingTheFile_ClearsItsCredits_UnlessItIsTheSame(bool byKey)
        {
            var game = BuildGame();
            var resource = Credited(game, new byte[] { 1 });
            Task Write(byte[] data) => byKey
                ? new SetResourceCommandHandler(Db, Mapper, new Mock<IMediator>().Object, Storage).Handle(new SetResourceCommand { GameId = game.Id, Player = Player(), Key = "mill", Data = data }, CancellationToken.None)
                : new UpdateResourceDataCommandHandler(Db, Mapper, Storage).Handle(new UpdateResourceDataCommand { GameId = game.Id, Player = Player(), Id = resource.Id, Content = Convert.ToBase64String(data) }, CancellationToken.None);

            await Write(new byte[] { 1 });
            Assert.Equal("Ann", resource.Author);

            await Write(new byte[] { 2 });
            Assert.Null(ResourceCredits.Of(resource));
        }

        [Fact]
        public void Listings_HaveTheCredits()
        {
            Credited(BuildGame(), new byte[] { 1 });

            var dto = Mapper.Map<ResourceDTO>(Db.Resources.WithoutFileData().Single());

            Assert.Equal(("Ann", "cc-by-4.0", "https://example.com/mill", "item-1"), (dto.Author, dto.Licence, dto.SourceUrl, dto.CentralContentId));
        }

        [Theory]
        [InlineData("javascript:alert(1)")]
        [InlineData("http://example.com")]
        [InlineData("mill")]
        public void Set_DropsALinkThatIsNotHttps(string link)
        {
            var model = new ResourceModel();

            ResourceCredits.Set(model, new ResourceCredits { Author = new string('a', 300), SourceUrl = link });

            Assert.Null(model.SourceUrl);
            Assert.Equal(200, model.Author!.Length);
        }

        [Fact]
        public async Task FindContentResources_FindsOnlyThisGamesOwn()
        {
            var game = BuildGame();
            var resource = Credited(game, new byte[] { 1 });
            var handler = new FindContentResourcesCommandHandler(Db, Mapper);

            var here = await handler.Handle(new FindContentResourcesCommand { GameId = game.Id, ContentIds = new[] { "item-1", "item-2" } }, CancellationToken.None);
            var elsewhere = await handler.Handle(new FindContentResourcesCommand { GameId = Guid.NewGuid(), ContentIds = new[] { "item-1" } }, CancellationToken.None);

            Assert.Equal(resource.Id, Assert.Single(here).Value);
            Assert.Empty(elsewhere);
        }
    }
}
