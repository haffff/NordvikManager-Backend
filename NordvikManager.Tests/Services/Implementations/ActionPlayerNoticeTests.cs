using MediatR;
using Moq;
using NordvikManager.Application.Commands.Security.CheckPermissions;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Models;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionSteps;
using NordvikManager.WebRTC;
using System.Collections.Generic;
using System.Threading;
using NordvikManager.Services.Implementations.HookArgs;
using NordvikManager.WebSockets;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations
{
    // A player who starts an action and waits on it is told when it doesn't run or doesn't
    // finish (action_ended), and a question it asked them leaves their screen when the action
    // stops waiting (request_closed).
    public class ActionPlayerNoticeTests : ActionServiceTestBase
    {
        // As GameLobby's execute_action starts it: by name, with the player, untraced.
        private Task Start(string name) => _service.ExecActionAsync($"t/{name}", new CommandHookArgs { Player = _player });

        private WebSocketCommand[] Sent(string command)
        {
            lock (_commands) return _commands.Where(c => c.Command == command).ToArray();
        }

        private async Task<WebSocketCommand> WaitFor(string command)
        {
            for (var i = 0; i < 200; i++)
            {
                var found = Sent(command).FirstOrDefault();
                if (found != null)
                    return found;
                await Task.Delay(10);
            }
            throw new TimeoutException($"No {command} was sent.");
        }

        [Fact]
        public async Task ExecAction_TellsTheStarter_WhenTheActionIsMissing()
        {
            await Start("nowhere");

            var ended = Assert.Single(Sent("action_ended"));
            Assert.Equal("notFound", ended.Data["outcome"]?.ToString());
            Assert.Equal("t/nowhere", ended.Data["action"]?.ToString());
            Assert.True(ended.OnlyToSender);
        }

        [Fact]
        public async Task ExecAction_TellsTheStarter_WhenItFails_WithoutTheReason()
        {
            AddAction("bad", Step("f1", "RunScript", new { Script = "throw new Error('secret detail');" }));

            await Start("bad");

            var ended = Assert.Single(Sent("action_ended"));
            Assert.Equal("failed", ended.Data["outcome"]?.ToString());
            Assert.DoesNotContain("secret detail", ended.Data["message"]?.ToString());
            Assert.Contains(_lobby.EventLog.GetEntries(), e => e.Message.Contains("secret detail"));
        }

        [Fact]
        public async Task ExecAction_SaysNothing_WhenItFinishes()
        {
            AddAction("fine", Step("s1", "Log", new { Message = "hi" }));

            await Start("fine");

            Assert.Empty(Sent("action_ended"));
        }

        [Fact]
        public async Task ExecAction_SaysNothing_WhenTraced()
        {
            AddAction("bad", Step("f1", "RunScript", new { Script = "throw new Error('x');" }));

            await Run("bad"); // the action editor's Run: the trace shows how it ended

            Assert.Empty(Sent("action_ended"));
        }

        [Fact]
        public async Task HookRun_SaysNothing_WhenItFails()
        {
            AddAction("bad", Step("f1", "RunScript", new { Script = "throw new Error('x');" }));

            await _service.ExecActionAsync(_actions[^1], new CommandHookArgs { Player = _player });

            Assert.Empty(Sent("action_ended"));
        }

        [Fact]
        public async Task Kill_WhileAskingThePlayer_ClosesTheQuestion_AndTellsTheStarter()
        {
            AddAction("ask", Step("q1", "RequestUserInput", new { UserName = "GM", Message = "Sure?", Output = "a", Timeout = "00:05:00" }));

            var run = Start("ask");
            var question = await WaitFor("request_input");
            var entry = _service.RunningActions.Values.Single(e => e.ActionName == "ask");
            entry.Kill();
            await run.WaitAsync(TimeSpan.FromSeconds(5));

            var closed = Assert.Single(Sent("request_closed"));
            Assert.Equal(question.InputToken, closed.InputToken);
            Assert.Equal("stopped", closed.Data["reason"]?.ToString());
            Assert.Empty(_service.InputHandler);
            Assert.Equal(ActionRunState.Killed, entry.State);
            Assert.Equal("stopped", Assert.Single(Sent("action_ended")).Data["outcome"]?.ToString());
        }
        // A sub-action's question: stopping the action that started it (Execute Action) stops it too.
        [Fact]
        public async Task Kill_ClosesAQuestionAskedByASubAction()
        {
            AddAction("inner", Step("q1", "RequestUserInput", new { UserName = "GM", Message = "Sure?", Output = "a", Timeout = "00:05:00" }));
            AddAction("outer", Step("x1", "ExecuteAction", new { Value = "t/inner" }), Step("s2", "Log", new { Message = "after" }));

            var run = Start("outer");
            await WaitFor("request_input");
            var outer = _service.RunningActions.Values.Single(e => e.ActionName == "outer");
            var inner = _service.RunningActions.Values.Single(e => e.ActionName == "inner");
            outer.Kill();
            await run.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("stopped", Assert.Single(Sent("request_closed")).Data["reason"]?.ToString());
            Assert.Equal(ActionRunState.Killed, inner.State);
            Assert.Equal(ActionRunState.Killed, outer.State);
            Assert.Empty(_service.InputHandler);
        }

        // Execute Action as the last step: stopped while the sub-action runs, the caller has no
        // step left to notice it at, and must still end as stopped, telling the starter.
        [Fact]
        public async Task Kill_DuringALastStepSubAction_TellsTheStarter()
        {
            AddAction("inner", Step("q1", "RequestUserInput", new { UserName = "GM", Message = "Sure?", Output = "a", Timeout = "00:05:00" }));
            AddAction("outer", Step("x1", "ExecuteAction", new { Value = "t/inner" }));

            var run = Start("outer");
            await WaitFor("request_input");
            var outer = _service.RunningActions.Values.Single(e => e.ActionName == "outer");
            outer.Kill();
            await run.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(ActionRunState.Killed, outer.State);
            var ended = Assert.Single(Sent("action_ended"));
            Assert.Equal("stopped", ended.Data["outcome"]?.ToString());
        }

        // The running list shows a sub-action under its caller, and the GM's Stop on it stops
        // the whole run (RootOf): the player who started it is told.
        [Fact]
        public async Task SubAction_RecordsItsCaller_AndStoppingTheRootTellsTheStarter()
        {
            AddAction("inner", Step("q1", "RequestUserInput", new { UserName = "GM", Message = "Sure?", Output = "a", Timeout = "00:05:00" }));
            AddAction("outer", Step("x1", "ExecuteAction", new { Value = "t/inner" }), Step("s2", "Log", new { Message = "after" }));

            var run = Start("outer");
            await WaitFor("request_input");
            var outer = _service.RunningActions.Values.Single(e => e.ActionName == "outer");
            var inner = _service.RunningActions.Values.Single(e => e.ActionName == "inner");
            Assert.Equal(outer.RunId, inner.ParentRunId);
            Assert.Null(outer.ParentRunId);
            Assert.Equal(_player.Id, outer.StartedById);
            Assert.Equal(_player.Name, outer.StartedByName);
            Assert.Null(inner.StartedById); // told once, through its caller

            var root = ActionRunEntry.RootOf(_service.RunningActions, inner);
            Assert.Same(outer, root);
            root.Kill();
            await run.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(ActionRunState.Killed, inner.State);
            Assert.Equal("stopped", Assert.Single(Sent("action_ended")).Data["outcome"]?.ToString());
        }

        [Fact]
        public void RootOf_StopsAtAFinishedCaller()
        {
            var caller = new ActionRunEntry { ActionName = "caller" };
            var sub = new ActionRunEntry { ActionName = "sub", ParentRunId = caller.RunId };
            var runs = new Dictionary<Guid, ActionRunEntry> { [caller.RunId] = caller, [sub.RunId] = sub };

            Assert.Same(caller, ActionRunEntry.RootOf(runs, sub));
            caller.SetCompleted();
            Assert.Same(sub, ActionRunEntry.RootOf(runs, sub));
            runs.Remove(caller.RunId);
            Assert.Same(sub, ActionRunEntry.RootOf(runs, sub));
        }

        // A chat command is typed by a player: they started it, and are told when it doesn't finish.
        [Fact]
        public async Task ChatCommandRun_TellsThePlayerWhoTypedIt_WhenItFails()
        {
            AddAction("bad", Step("f1", "RunScript", new { Script = "throw new Error('x');" }));

            await _service.ExecActionAsync(_actions[^1], new ChatCommandHookArgs { Player = _player, ChatCommand = "bad", ChatText = "/bad" });

            var ended = Assert.Single(Sent("action_ended"));
            Assert.Equal("failed", ended.Data["outcome"]?.ToString());
            Assert.Equal(_player.Id, ended.PlayerId);
        }

        // A step's own time limit (a web request) isn't the GM stopping the action: it's a failure,
        // in the event log, and the player is pointed there.
        [Fact]
        public async Task StepCancellingItself_IsAFailure_InTheEventLog()
        {
            AddAction("slow", Step("c1", TestCancelledStep.Type, new { }));

            await Start("slow");

            var entry = _service.RunningActions.Values.Single(e => e.ActionName == "slow");
            Assert.Equal(ActionRunState.Faulted, entry.State);
            Assert.Contains(_lobby.EventLog.GetEntries(), e => e.Category == "Action" && e.Message.Contains("ran out of time"));
            Assert.Equal("failed", Assert.Single(Sent("action_ended")).Data["outcome"]?.ToString());
        }

        // Only the player asked (or whoever edits the game) answers a question.
        [Fact]
        public async Task InputValue_FromAnotherPlayer_IsIgnored()
        {
            var other = new PlayerDTO { Id = Guid.NewGuid(), Name = "Other" };
            _lobby.ConnectedPlayers[other] = new List<IPlayerConnection> { new Mock<IPlayerConnection>().Object };
            _mediator.Setup(m => m.Send(It.Is<CheckPermissionsCommand>(c => c.Player.Id == other.Id), It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            AddAction("ask", Step("q1", "RequestUserInput", new { UserName = "GM", Message = "Sure?", Output = "a", Timeout = "00:05:00" }));

            var run = Start("ask");
            var question = await WaitFor("request_input");
            await _lobby.HandleCommand(other, new WebSocketCommand { Command = "input_value", InputToken = question.InputToken, Data = "theirs" });

            Assert.True(_service.InputHandler.ContainsKey(question.InputToken!.Value));

            await _lobby.HandleCommand(_player, new WebSocketCommand { Command = "input_value", InputToken = question.InputToken, Data = "mine" });
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(Sent("request_closed"));
            Assert.Equal(ActionRunState.Completed, _service.RunningActions.Values.Single(e => e.ActionName == "ask").State);
        }

        // Answered for the player (the GM's debug console's Supply Input): their copy goes.
        [Fact]
        public async Task AnsweredForThePlayer_ClosesTheirQuestion()
        {
            AddAction("ask", Step("q1", "RequestUserInput", new { UserName = "GM", Message = "Sure?", Output = "a", Timeout = "00:05:00" }));

            var run = Start("ask");
            var question = await WaitFor("request_input");
            Assert.True(_service.InputHandler.TryRemove(question.InputToken!.Value, out var pending));
            pending.TrySetResult(new WebSocketCommand { InputToken = question.InputToken, Data = "yes" }); // as SupplyInput does
            await run.WaitAsync(TimeSpan.FromSeconds(5));

            var closed = Assert.Single(Sent("request_closed"));
            Assert.Equal("answered", closed.Data["reason"]?.ToString());
            Assert.Equal(question.InputToken, closed.InputToken);
        }
    }

    // Cancels itself the way a step's own time limit does (an HTTP client's timeout).
    public class TestCancelledStep : IActionStepDefinition
    {
        public const string Type = "TestCancelled";
        public string Name => Type;
        public string Value => Type;
        public IReadOnlyList<string> Keywords => Array.Empty<string>();
        public string Category => "Test";
        public string Description => "Test only.";
        public string? Summary => null;
        public Type DataType => typeof(object);

        public Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step) =>
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");
    }
}
