using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using MediatR;
using Moq;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // What the Map and Battle Map View steps refuse before they reach the game. What they do in
    // one is in ActionScenarios/AgentToolsScenarioTests.MapSteps.cs.
    public class MapStepDefinitionsTests
    {
        private readonly IMediator _mediator = Mock.Of<IMediator>();

        private static readonly IMapService Maps = new MapService();

        // As the action engine runs a step: a map service's refusal reads as the step's error.
        private Task Run(IActionStepDefinition def, object data) =>
            ActionProcessingService.ExecuteStepAsync(def, _mediator, new Dictionary<string, object>(), null!,
                new ActionStep { Type = def.Value, Data = JObject.FromObject(data) });

        private async Task<string> Refused(IActionStepDefinition def, object data) =>
            (await Assert.ThrowsAsync<ActionProcessException>(() => Run(def, data))).Message;

        private const string SomeId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

        public static IEnumerable<object[]> BadMaps => new[]
        {
            new object[] { new { Operation = "Explode" }, "Map: 'Operation' is Create, Update, Delete or Show, not 'Explode'." },
            new object[] { new { Operation = "Delete" }, "Map: 'MapId' is required." },
            new object[] { new { Operation = "show", MapId = "nope" }, "Map: 'MapId' value 'nope' is not a valid GUID." },
            new object[] { new { Operation = "Create", Width = "wide" }, "Map: 'Width' value 'wide' is not a number." },
            new object[] { new { Operation = "Create", GridVisible = "maybe" }, "Map: 'GridVisible' value 'maybe' is not true or false." },
            new object[] { new { Operation = "Create", ImageId = "picture" }, "Map: 'ImageId' value 'picture' is not a valid GUID." },
            new object[] { new { Name = new string('x', 101) }, "Map: The map's name is 1 to 100 characters." },
            new object[] { new { Name = "Cave", Width = "50" }, "Map: The map's width is from 100 to 20000." },
            new object[] { new { Name = "Cave", GridSize = "2000" }, "Map: The map's grid size is from 5 to 1000." },
            new object[] { new { Operation = "Update", MapId = SomeId }, "Map: nothing to change: give Name, Width, Height, GridSize, GridVisible or GridColor." },
        };

        [Theory]
        [MemberData(nameof(BadMaps))]
        public async Task Map_RefusesWhatItCantDo(object data, string expected) =>
            Assert.Equal(expected, await Refused(new MapStepDefinition(Maps), data));

        public static IEnumerable<object[]> BadViews => new[]
        {
            new object[] { new { Operation = "Move" }, "BattleMapView: 'Operation' is Create, Rename or Delete, not 'Move'." },
            new object[] { new { Operation = "Delete" }, "BattleMapView: 'BattleMapId' is required." },
            new object[] { new { Operation = "Rename", BattleMapId = SomeId, Name = " " }, "BattleMapView: The battle map view's name is 1 to 100 characters." },
        };

        [Theory]
        [MemberData(nameof(BadViews))]
        public async Task BattleMapView_RefusesWhatItCantDo(object data, string expected) =>
            Assert.Equal(expected, await Refused(new BattleMapViewStepDefinition(Maps), data));

        [Fact]
        public void Operations_AreOfferedInTheEditor_WithTheirFields()
        {
            var map = StepDefinitionMetadata.Build(new MapStepDefinition(Maps));

            var operation = Assert.Single(map.Arguments, a => a.Name == "Operation");
            Assert.Equal(new[] { "Create", "Update", "Delete", "Show" }, operation.Options);
            Assert.Equal("Create", operation.Default);
            var image = Assert.Single(map.Arguments, a => a.Name == "ImageId");
            Assert.Equal(("Operation", "Create"), (image.ConditionField, image.ConditionValue));
            Assert.Null(Assert.Single(map.Arguments, a => a.Name == "Name").Options);
        }
    }
}
