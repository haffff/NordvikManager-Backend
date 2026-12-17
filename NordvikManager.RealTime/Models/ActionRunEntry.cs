using System;
using System.Collections.Generic;
using System.Threading;

namespace NordvikManager.Models
{
    public enum ActionRunState
    {
        Running,
        WaitingForInput,
        Completed,
        Faulted,
        Killed
    }

    public class ActionRunEntry
    {
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public Guid RunId { get; init; } = Guid.NewGuid();
        public string ActionName { get; init; }
        public DateTime StartedAt { get; init; } = DateTime.UtcNow;
        /// <summary>The run that started this one (a sub-action of Execute Action, If, For Each); null for a run of its own.</summary>
        public Guid? ParentRunId { get; init; }
        /// <summary>The player who started this run themselves (execute_action, a chat command); null for hooks and the server's runs.</summary>
        public Guid? StartedById { get; init; }
        public string StartedByName { get; init; }
        public DateTime? FinishedAt { get; private set; }
        public ActionRunState State { get; private set; } = ActionRunState.Running;
        public string CurrentStep { get; private set; }
        public string FaultMessage { get; private set; }
        /// <summary>The InputToken this action is currently blocked on, if any.</summary>
        public Guid? WaitingOnToken { get; private set; }

        /// <summary>Set when the person who started this run asked for a step-by-step trace.</summary>
        public NordvikManager.Services.Implementations.ActionTrace Trace { get; init; }

        private readonly List<string> _childFaults = new();

        /// <summary>
        /// Failures of sub-actions this run started (If/ForEach/ExecuteAction). A sub-action's
        /// error never reaches its caller as an exception, so it is recorded here instead.
        /// </summary>
        public int ChildFaultCount { get { lock (_childFaults) return _childFaults.Count; } }

        public void AddChildFault(string message) { lock (_childFaults) _childFaults.Add(message); }

        public string ChildFaultsSince(int count)
        {
            lock (_childFaults)
                return count >= _childFaults.Count ? null : string.Join("; ", _childFaults.GetRange(count, _childFaults.Count - count));
        }

        /// <summary>Cancellation token observed by the action execution loop.</summary>
        public CancellationToken CancellationToken => _cts.Token;

        public void SetStep(string stepType) => CurrentStep = stepType;

        public void SetWaitingForInput(Guid token)
        {
            State = ActionRunState.WaitingForInput;
            WaitingOnToken = token;
        }

        public void ClearWaitingForInput()
        {
            if (State != ActionRunState.WaitingForInput) return; // stopped meanwhile: stays Killed
            State = ActionRunState.Running;
            WaitingOnToken = null;
        }
        public void SetCompleted()
        {
            if (State == ActionRunState.Killed) return; // stopped during its last step
            State = ActionRunState.Completed;
            FinishedAt = DateTime.UtcNow;
            CurrentStep = null;
            WaitingOnToken = null;
        }

        public void SetFaulted(string message)
        {
            if (State == ActionRunState.Killed) return;
            State = ActionRunState.Faulted;
            FinishedAt = DateTime.UtcNow;
            FaultMessage = message;
            CurrentStep = null;
            WaitingOnToken = null;
        }

        /// <summary>
        /// Signals cancellation. The execution loop checks <see cref="CancellationToken"/> at each step boundary.
        /// If the action is currently blocked on input the waiting TCS will also be cancelled via the token.
        /// </summary>
        public void Kill()
        {
            if (IsFinished) return; // already over: keep how it ended
            State = ActionRunState.Killed;
            FinishedAt = DateTime.UtcNow;
            CurrentStep = null;
            WaitingOnToken = null;
            _cts.Cancel();
        }

        /// <summary>
        /// The run this one is part of: its caller's caller's ... first run still going. Stopping
        /// that one stops this one too, and tells whoever started it.
        /// </summary>
        public static ActionRunEntry RootOf(IReadOnlyDictionary<Guid, ActionRunEntry> runs, ActionRunEntry entry)
        {
            var seen = new HashSet<Guid> { entry.RunId };
            while (entry.ParentRunId is Guid parentId && seen.Add(parentId)
                   && runs.TryGetValue(parentId, out var parent) && !parent.IsFinished)
                entry = parent;
            return entry;
        }

        private bool IsFinished => State is ActionRunState.Completed or ActionRunState.Faulted or ActionRunState.Killed;

        private CancellationTokenRegistration _caller;

        /// <summary>
        /// Stops this run when the run that started it is stopped (a sub-action of Execute Action):
        /// stopping an action stops what it is waiting on, a question asked by a sub-action too.
        /// </summary>
        public void StopWith(CancellationToken caller)
        {
            if (caller.CanBeCanceled)
                _caller = caller.Register(Kill);
        }

        /// <summary>Once the run is over: the caller's stop no longer reaches it.</summary>
        public void Release() => _caller.Dispose();
    }
}
