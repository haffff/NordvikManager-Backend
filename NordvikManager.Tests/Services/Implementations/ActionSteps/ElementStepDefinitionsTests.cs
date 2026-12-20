using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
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
    // Argument validation for the Element step (and its old step types, which run as it). The success path runs through
    // GameLobby.HandleCommand (real handlers + DB), which isn't exercised here.
    public class ElementStepDefinitionsTests
    {
        private readonly IMediator _mediator = Mock.Of<IMediator>();

        private static readonly IElementService Elements = new ElementService();

        // As the action engine runs a step: the element service's refusals read as the step's errors.
        private Task Run(IActionStepDefinition def, object data) =>
            ActionProcessingService.ExecuteStepAsync(def, _mediator, new Dictionary<string, object>(), null!,
                new ActionStep { Type = def.Value, Data = JObject.FromObject(data) });

        [Theory]
        [InlineData("", "1", "2", "'ElementId' is required")]
        [InlineData("not-a-guid", "1", "2", "not a valid GUID")]
        [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301", "abc", "2", "'X' value 'abc' is not a number")]
        [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301", "1", "1,5", "'Y' value '1,5' is not a number")]
        public async Task Move_InvalidArguments_Throw(string id, string x, string y, string expected)
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new ElementStepDefinition(Elements), new { Operation = "Move", ElementId = id, X = x, Y = y }));
            Assert.Contains(expected, ex.Message);
        }

        private const string SomeId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

        public static IEnumerable<object[]> BadUpdates => new[]
        {
            new object[] { new { Operation = "Update", ElementId = "" , Rotation = "1" }, "'ElementId' is required" },
            new object[] { new { Operation = "Update", ElementId = "nope", Rotation = "1" }, "not a valid GUID" },
            new object[] { new { Operation = "Update", ElementId = SomeId, Rotation = "right" }, "'Rotation' value 'right' is not a number" },
            new object[] { new { Operation = "Update", ElementId = SomeId, X = "1,5" }, "'X' value '1,5' is not a number" },
            new object[] { new { Operation = "Update", ElementId = SomeId, Scale = "0" }, "Element: The scale must be above 0 and at most 50." },
            new object[] { new { Operation = "Update", ElementId = SomeId, Scale = "60" }, "Element: The scale must be above 0 and at most 50." },
            new object[] { new { Operation = "Update", ElementId = SomeId, Visible = "maybe" }, "'Visible' value 'maybe' is not true or false" },
            new object[] { new { Operation = "Update", ElementId = SomeId, IsPublic = "yes" }, "'IsPublic' value 'yes' is not true or false" },
            new object[] { new { Operation = "Update", ElementId = SomeId, Layer = "sky" }, "'Layer' value 'sky' is not map, grid, token or a layer number" },
            new object[] { new { Operation = "Update", ElementId = SomeId }, "nothing to change" },
            new object[] { new { Operation = "Update", ElementId = SomeId, Color = "  ", Text = "" }, "nothing to change" },
        };

        [Theory]
        [MemberData(nameof(BadUpdates))]
        public async Task Update_InvalidArguments_Throw(object data, string expected)
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new ElementStepDefinition(Elements), data));
            Assert.StartsWith("Element: ", ex.Message);
            Assert.Contains(expected, ex.Message);
        }

        [Theory]
        [InlineData("map", -100)]
        [InlineData("Token", 100)]
        [InlineData(" grid ", 0)]
        [InlineData("7", 7)]
        [InlineData("-3", -3)]
        public void ParseLayer_TakesANameOrANumber(string value, int expected) =>
            Assert.Equal(expected, ElementStepHelper.ParseLayer("Element", value));

        [Theory]
        [InlineData("true", true)]
        [InlineData("False", false)]
        [InlineData("True", true)] // a script's boolean
        public void ParseBool_TakesTrueOrFalse(string value, bool expected) =>
            Assert.Equal(expected, ElementStepHelper.ParseBool("Element", "Visible", value));

        [Fact]
        public async Task Delete_MissingId_Throws()
        {
            await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new ElementStepDefinition(Elements), new { Operation = "Delete", ElementId = "" }));
        }

        [Fact]
        public async Task UnknownOperation_Throws()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() =>
                Run(new ElementStepDefinition(Elements), new { Operation = "Spin", ElementId = SomeId }));
            Assert.Contains("'Operation' is Add, Update, Move or Delete, not 'Spin'", ex.Message);
        }
    }
}
