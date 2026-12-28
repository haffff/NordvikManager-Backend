using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using MediatR;
using Moq;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Argument validation for Card's Delete / Property's Delete / Delay. Their success paths go
    // through GameLobby.HandleCommand and aren't exercised here.
    public class UtilityStepDefinitionsTests
    {
        private readonly IMediator _mediator = Mock.Of<IMediator>();

        private Task Run(IActionStepDefinition def, object data) =>
            def.Execute(_mediator, new Dictionary<string, object>(), null, new ActionStep { Type = def.Value, Data = JObject.FromObject(data) });

        [Theory]
        [InlineData("-5")]
        [InlineData("1.5")]
        [InlineData("soon")]
        public async Task Delay_InvalidMilliseconds_Throws(string ms)
        {
            await Assert.ThrowsAsync<ActionProcessException>(() => Run(new DelayStepDefinition(), new { Milliseconds = ms }));
        }

        [Fact]
        public async Task Delay_Waits()
        {
            var sw = Stopwatch.StartNew();
            await Run(new DelayStepDefinition(), new { Milliseconds = "50" });
            Assert.True(sw.ElapsedMilliseconds >= 40);
        }

        [Fact]
        public async Task CardDelete_InvalidId_Throws()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new CardStepDefinition(new NordvikManager.Services.Implementations.CardService()), new { Operation = "Delete", CardId = "x" }));
            Assert.StartsWith("Card: 'CardId'", ex.Message);
        }

        [Fact]
        public async Task PropertyDelete_MissingName_Throws()
        {
            await Assert.ThrowsAsync<ActionProcessException>(() => Run(new PropertyStepDefinition(null!, new NordvikManager.Services.Implementations.PropertyService()),
                new { Operation = "Delete", ParentId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301", PropertyName = "" }));
        }
    }
}
