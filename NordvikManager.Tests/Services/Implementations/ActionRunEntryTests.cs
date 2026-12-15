using NordvikManager.Models;
using System.Threading;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations
{
    // How a run ended stays as it ended: a stop that comes late, or the end of a wait after a
    // stop, doesn't rewrite it. A sub-action is stopped with the action that started it.
    public class ActionRunEntryTests
    {
        [Fact]
        public void Kill_AfterCompleting_KeepsCompleted()
        {
            var entry = new ActionRunEntry { ActionName = "a" };
            entry.SetCompleted();

            entry.Kill();

            Assert.Equal(ActionRunState.Completed, entry.State);
            Assert.False(entry.CancellationToken.IsCancellationRequested);
        }

        [Fact]
        public void EndOfAWait_AfterKill_KeepsKilled()
        {
            var entry = new ActionRunEntry { ActionName = "a" };
            entry.SetWaitingForInput(System.Guid.NewGuid());

            entry.Kill();
            entry.ClearWaitingForInput();
            entry.SetCompleted();
            entry.SetFaulted("late");

            Assert.Equal(ActionRunState.Killed, entry.State);
            Assert.Null(entry.FaultMessage);
        }

        [Fact]
        public void StopWith_StopsTheSubActionWithItsCaller_UntilReleased()
        {
            var caller = new ActionRunEntry { ActionName = "caller" };
            var sub = new ActionRunEntry { ActionName = "sub" };
            var later = new ActionRunEntry { ActionName = "later" };
            sub.StopWith(caller.CancellationToken);
            later.StopWith(caller.CancellationToken);
            later.SetCompleted();
            later.Release();

            caller.Kill();

            Assert.Equal(ActionRunState.Killed, sub.State);
            Assert.True(sub.CancellationToken.IsCancellationRequested);
            Assert.Equal(ActionRunState.Completed, later.State);
        }

        [Fact]
        public void StopWith_NoCaller_DoesNothing()
        {
            var entry = new ActionRunEntry { ActionName = "a" };
            entry.StopWith(CancellationToken.None);
            entry.Release();
            Assert.Equal(ActionRunState.Running, entry.State);
        }
    }
}
