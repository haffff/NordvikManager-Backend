using NordvikManager.Models;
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
    }
}
