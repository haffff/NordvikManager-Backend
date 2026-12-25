using System.Linq;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Models;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebRTC;
using NordvikManager.WebSockets;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Covers the Request User Input step + its new built-in-dialog fields (ShowDialog,
    // DefaultInput): the outbound request_input payload is always an object carrying
    // message/showDialog/defaultValue, and the resolved token's Data lands in the output var.
    public class RequestUserInputStepDefinitionTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly RequestUserInputStepDefinition _def = new();

        private static ActionStep MakeStep(
            string userName = null, string userId = null, string message = null,
            bool? showDialog = null, string defaultInput = null, string output = "ans",
            TimeSpan? timeout = null, string options = null, bool? stopIfCancelled = null)
        {
            var d = new JObject();
            if (userName != null) d["UserName"] = userName;
            if (userId != null) d["UserID"] = userId;
            if (message != null) d["Message"] = message;
            if (showDialog.HasValue) d["ShowDialog"] = showDialog.Value;
            if (defaultInput != null) d["DefaultInput"] = defaultInput;
            if (output != null) d["Output"] = output;
            if (timeout.HasValue) d["Timeout"] = JToken.FromObject(timeout.Value);
            if (options != null) d["Options"] = options;
            if (stopIfCancelled.HasValue) d["StopIfCancelled"] = stopIfCancelled.Value;
            return new ActionStep { Type = "RequestUserInput", Data = d };
        }

        // Like SoundStepDefinitionsTests.MakeLobby, but exposes the InputHandler dictionary
        // so the step's token registration works and tests can resolve the pending TCS.
        private static GameLobby MakeLobby(out ConcurrentDictionary<Guid, TaskCompletionSource<WebSocketCommand>> inputHandler)
        {
            inputHandler = new ConcurrentDictionary<Guid, TaskCompletionSource<WebSocketCommand>>();
            var aps = new Mock<IActionProcessingService>();
            aps.SetupGet(s => s.InputHandler).Returns(inputHandler);

            return TestLobby.Create(actions: aps.Object);
        }

        // Execute runs synchronously up to `await tcs.Task`, so `lastSent()` is populated
        // as soon as Execute() has been called (before its returned Task completes).
        private static Mock<IPlayerConnection> AddPlayer(GameLobby lobby, string name, out Func<WebSocketCommand> lastSent)
        {
            var player = new PlayerDTO { Id = Guid.NewGuid(), Name = name };
            var box = new WebSocketCommand[1];
            var conn = new Mock<IPlayerConnection>();
            conn.Setup(c => c.SendMessageToPlayer(It.IsAny<object>()))
                .Callback<object>(o => box[0] = o as WebSocketCommand)
                .ReturnsAsync(true);
            lobby.ConnectedPlayers[player] = new List<IPlayerConnection> { conn.Object };
            lastSent = () => box[0];
            return conn;
        }

        [Fact]
        public async Task ShowDialog_SendsEnrichedPayload_AndStoresResolvedValue()
        {
            var lobby = MakeLobby(out var inputHandler);
            AddPlayer(lobby, "Alice", out var lastSent);
            var vars = new Dictionary<string, object>();

            var exec = _def.Execute(_mediator.Object, vars, lobby,
                MakeStep(userName: "Alice", message: "Quest?", showDialog: true, defaultInput: "grail", output: "ans"));

            var sent = lastSent();
            Assert.NotNull(sent);
            Assert.Equal("request_input", sent.Command);
            Assert.True(sent.Data["showDialog"].Value<bool>());
            Assert.Equal("Quest?", sent.Data["message"].Value<string>());
            Assert.Equal("grail", sent.Data["defaultValue"].Value<string>());
            Assert.NotNull(sent.InputToken);
            Assert.Single(inputHandler);

            var token = sent.InputToken.Value;
            Assert.True(inputHandler.TryGetValue(token, out var tcs));
            tcs.TrySetResult(new WebSocketCommand { InputToken = token, Data = JToken.FromObject("my answer") });

            await exec;
            Assert.Equal("my answer", vars["ans"].ToString());
        }

        [Fact]
        public async Task ShowDialog_DefaultsFalse_WhenFieldAbsent()
        {
            var lobby = MakeLobby(out var inputHandler);
            AddPlayer(lobby, "Alice", out var lastSent);

            var exec = _def.Execute(_mediator.Object, new Dictionary<string, object>(), lobby,
                MakeStep(userName: "Alice", message: "Q", output: "ans")); // no ShowDialog / DefaultInput

            var sent = lastSent();
            Assert.NotNull(sent);
            Assert.False(sent.Data["showDialog"].Value<bool>());
            Assert.Equal(string.Empty, sent.Data["defaultValue"].Value<string>());

            var token = sent.InputToken.Value;
            inputHandler[token].TrySetResult(new WebSocketCommand { InputToken = token, Data = JToken.FromObject("x") });
            await exec;
        }

        // No answer — the player isn't connected, doesn't answer in time or cancels — stops the
        // action by default; with StopIfCancelled off the answer is empty and it carries on.
        [Fact]
        public async Task PlayerNotFound_StopsTheAction_NoSend()
        {
            var lobby = MakeLobby(out var inputHandler);
            var conn = AddPlayer(lobby, "Alice", out _);

            await Assert.ThrowsAsync<ActionExitException>(() =>
                _def.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, MakeStep(userName: "Ghost", message: "Q", output: "ans")));

            conn.Verify(c => c.SendMessageToPlayer(It.IsAny<object>()), Times.Never);
            Assert.Empty(inputHandler);
        }

        [Fact]
        public async Task PlayerNotFound_WithStopIfCancelledOff_GivesAnEmptyAnswer()
        {
            var lobby = MakeLobby(out _);
            var vars = new Dictionary<string, object>();

            await _def.Execute(_mediator.Object, vars, lobby, MakeStep(userName: "Ghost", message: "Q", output: "ans", stopIfCancelled: false));

            Assert.Equal("", vars["ans"]);
        }

        [Fact]
        public async Task Timeout_StopsTheAction()
        {
            var lobby = MakeLobby(out _);
            AddPlayer(lobby, "Alice", out _);

            await Assert.ThrowsAsync<ActionExitException>(() => _def.Execute(_mediator.Object, new Dictionary<string, object>(), lobby,
                MakeStep(userName: "Alice", message: "Q", output: "ans", timeout: TimeSpan.FromMilliseconds(50))));
        }

        // Time is up: the question is taken off the player's screen.
        [Fact]
        public async Task Timeout_ClosesTheQuestionOnThePlayersScreen()
        {
            var lobby = MakeLobby(out var inputHandler);
            var conn = AddPlayer(lobby, "Alice", out _);
            WebSocketCommand asked = null;
            conn.Setup(c => c.SendMessageToPlayer(It.IsAny<object>()))
                .Callback<object>(o => { if (o is WebSocketCommand { Command: "request_input" } c) asked = c; })
                .ReturnsAsync(true);

            await Assert.ThrowsAsync<ActionExitException>(() => _def.Execute(_mediator.Object, new Dictionary<string, object>(), lobby,
                MakeStep(userName: "Alice", message: "Q", output: "ans", timeout: TimeSpan.FromMilliseconds(50))));

            conn.Verify(c => c.SendMessageToPlayer(It.Is<WebSocketCommand>(m =>
                m.Command == "request_closed" && m.InputToken == asked.InputToken && (string)m.Data["reason"] == "timeout")), Times.Once);
            Assert.Empty(inputHandler);
        }

        [Fact]
        public async Task Cancelled_StopsTheAction()
        {
            var lobby = MakeLobby(out var inputHandler);
            AddPlayer(lobby, "Alice", out var lastSent);

            var exec = _def.Execute(_mediator.Object, new Dictionary<string, object>(), lobby, MakeStep(userName: "Alice", message: "Q", output: "ans"));
            var token = lastSent().InputToken.Value;
            inputHandler[token].TrySetResult(new WebSocketCommand { InputToken = token, Data = JToken.FromObject("") });

            await Assert.ThrowsAsync<ActionExitException>(() => exec);
        }

        // Options: the dialog shows them as buttons; the answer is the one chosen.
        [Fact]
        public async Task Options_AreSentAsButtons_AndTheChoiceIsTheAnswer()
        {
            var lobby = MakeLobby(out var inputHandler);
            AddPlayer(lobby, "Alice", out var lastSent);
            var vars = new Dictionary<string, object>();

            var exec = _def.Execute(_mediator.Object, vars, lobby,
                MakeStep(userName: "Alice", message: "Apply?", showDialog: true, options: "yes\nhalf\n no \n", output: "ans"));
            var sent = lastSent();
            Assert.Equal(new[] { "yes", "half", "no" }, sent.Data["options"]!.Select(x => (string)x));
            inputHandler[sent.InputToken.Value].TrySetResult(new WebSocketCommand { Data = JToken.FromObject("half") });

            await exec;
            Assert.Equal("half", vars["ans"].ToString());
        }

        [Fact]
        public void Definition_Metadata_AndShowIf()
        {
            Assert.Equal("RequestUserInput", _def.Value);
            Assert.Equal("Ask a player", _def.Category);
            Assert.Equal(typeof(RequestUserInputStepData), _def.DataType);

            var showIf = typeof(RequestUserInputStepData).GetProperty("DefaultInput")!
                .GetCustomAttribute<ShowIfAttribute>();
            Assert.NotNull(showIf);
            Assert.Equal("ShowDialog", showIf!.Field);
            Assert.Equal("true", showIf.Value);
        }
    }
}
