using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using MediatR;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Argument validation for the server-side map steps. The success path runs through
    // GameLobby.HandleCommand (real handlers + DB), which isn't exercised here.
    public class ElementStepDefinitionsTests
    {
        private readonly IMediator _mediator = Mock.Of<IMediator>();

        private static ActionStep MakeStep(object data) => new ActionStep { Type = "x", Data = JObject.FromObject(data) };

        private Task Run(IActionStepDefinition def, object data) =>
            def.Execute(_mediator, new Dictionary<string, object>(), null, MakeStep(data));

        [Theory]
        [InlineData("", "1", "2", "'ElementId' is required")]
        [InlineData("not-a-guid", "1", "2", "not a valid GUID")]
        [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301", "abc", "2", "'X' value 'abc' is not a number")]
        [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301", "1", "1,5", "'Y' value '1,5' is not a number")]
        public async Task MoveElement_InvalidArguments_Throw(string id, string x, string y, string expected)
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new MoveElementStepDefinition(), new { ElementId = id, X = x, Y = y }));
            Assert.Contains(expected, ex.Message);
        }

        private const string SomeId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

        public static IEnumerable<object[]> BadUpdates => new[]
        {
            new object[] { new { ElementId = "" , Angle = "1" }, "'ElementId' is required" },
            new object[] { new { ElementId = "nope", Angle = "1" }, "not a valid GUID" },
            new object[] { new { ElementId = SomeId, Angle = "right" }, "'Angle' value 'right' is not a number" },
            new object[] { new { ElementId = SomeId, X = "1,5" }, "'X' value '1,5' is not a number" },
            new object[] { new { ElementId = SomeId, Scale = "0" }, "'Scale' must be above 0 and at most 50" },
            new object[] { new { ElementId = SomeId, Scale = "60" }, "'Scale' must be above 0 and at most 50" },
            new object[] { new { ElementId = SomeId, Visible = "maybe" }, "'Visible' value 'maybe' is not true or false" },
            new object[] { new { ElementId = SomeId, IsPublic = "yes" }, "'IsPublic' value 'yes' is not true or false" },
            new object[] { new { ElementId = SomeId, Layer = "sky" }, "'Layer' value 'sky' is not map, grid, token or a layer number" },
            new object[] { new { ElementId = SomeId }, "nothing to change" },
            new object[] { new { ElementId = SomeId, Color = "  ", Text = "" }, "nothing to change" },
        };

        [Theory]
        [MemberData(nameof(BadUpdates))]
        public async Task UpdateElement_InvalidArguments_Throw(object data, string expected)
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new UpdateElementStepDefinition(), data));
            Assert.StartsWith("UpdateElement: ", ex.Message);
            Assert.Contains(expected, ex.Message);
        }

        [Theory]
        [InlineData("map", -100)]
        [InlineData("Token", 100)]
        [InlineData(" grid ", 0)]
        [InlineData("7", 7)]
        [InlineData("-3", -3)]
        public void ParseLayer_TakesANameOrANumber(string value, int expected) =>
            Assert.Equal(expected, ElementStepHelper.ParseLayer("UpdateElement", value));

        [Theory]
        [InlineData("true", true)]
        [InlineData("False", false)]
        [InlineData("True", true)] // a script's boolean
        public void ParseBool_TakesTrueOrFalse(string value, bool expected) =>
            Assert.Equal(expected, ElementStepHelper.ParseBool("UpdateElement", "Visible", value));

        [Fact]
        public async Task DeleteElement_MissingId_Throws()
        {
            await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new DeleteElementStepDefinition(), new { ElementId = "" }));
        }

        [Fact]
        public async Task ChangeMap_InvalidMapId_Throws()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new ChangeMapStepDefinition(), new { MapId = "nope", BattleMapId = Guid.NewGuid().ToString() }));
            Assert.Contains("'MapId'", ex.Message);
        }
    }
}
