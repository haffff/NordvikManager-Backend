using NordvikManager.Application.Commands.Resources;
using NordvikManager.Application.Commands.Resources.SetResource;
using NordvikManager.Application.Exceptions;
using NordvikManager.Domain.Enums;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using MediatR;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // The Material step (the old Set / Update / Read / Delete Resource steps) sends the
    // resource commands as the System player.
    public class MaterialStepDefinitionTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly MaterialStepDefinition _step = new();

        private async Task<Dictionary<string, object>> Run(object data)
        {
            // A run whose deletes were confirmed (DeleteConfirmation has its own tests).
            var variables = new Dictionary<string, object>
            {
                [DeleteConfirmation.Key] = new DeleteConfirmation.Run(null, "test", "steps") { Confirmed = true },
            };
            await _step.Execute(_mediator.Object, variables, TestLobby.Create(), new ActionStep { Type = "Material", Data = JObject.FromObject(data) });
            return variables;
        }

        [Fact]
        public async Task Save_IsTheDefault_AndOutputsTheId()
        {
            var id = Guid.NewGuid();
            SetResourceCommand sent = null;
            _mediator.Setup(m => m.Send(It.IsAny<SetResourceCommand>(), It.IsAny<CancellationToken>()))
                     .Callback<IRequest<Guid>, CancellationToken>((c, _) => sent = (SetResourceCommand)c)
                     .ReturnsAsync(id);

            var variables = await Run(new { Key = "addon.config", Content = "{}", OutputVariable = "saved" });

            Assert.Equal(("addon.config", "addon.config", "{}"), (sent.Key, sent.Name, Encoding.UTF8.GetString(sent.Data)));
            Assert.Equal(id.ToString(), variables["saved"]);
        }

        [Fact]
        public async Task Save_NeedsAKey()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Operation = "Save", Content = "x" }));
            Assert.Equal("Material: 'Key' is required.", ex.Message);
        }

        [Theory]
        [InlineData("Update")]
        [InlineData("Read")]
        [InlineData("Delete")]
        public async Task NeedsAKeyOrAnId(string operation)
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Operation = operation, OutputVariable = "x" }));
            Assert.Equal("Material: 'Key' or 'ResourceId' is required.", ex.Message);
        }

        [Fact]
        public async Task Read_PutsTheTextInTheVariable()
        {
            var id = Guid.NewGuid();
            _mediator.Setup(m => m.Send(It.Is<GetResourceDataCommand>(c => c.ID == id), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((Encoding.UTF8.GetBytes("hello"), MimeType.None));

            var variables = await Run(new { Operation = "Read", ResourceId = id.ToString(), OutputVariable = "text" });

            Assert.Equal("hello", variables["text"]);
        }

        [Fact]
        public async Task Read_NeedsAVariable()
        {
            var ex = await Assert.ThrowsAsync<ActionProcessException>(() => Run(new { Operation = "Read", Key = "k" }));
            Assert.Contains("'OutputVariable' is required", ex.Message);
        }

        [Fact]
        public async Task Delete_RemovesByKey_AsTheSystem()
        {
            await Run(new { Operation = "Delete", Key = "addon.config" });

            _mediator.Verify(m => m.Send(It.Is<RemoveResourceCommand>(c => c.Key == "addon.config" && c.System && c.ID == null), It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
