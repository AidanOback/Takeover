using System;
using System.Collections.Generic;

namespace Takeover.AI
{
    public enum BTStatus { Success, Failure, Running }

    // A small reactive behavior tree: the whole tree is re-evaluated from the root every tick,
    // so a higher-priority branch takes over the moment its conditions become true.
    public abstract class BTNode
    {
        public readonly string name;
        protected BTNode(string name) { this.name = name; }
        public abstract BTStatus Tick(BTTrace trace);
    }

    // Records which nodes ran this tick, for the on-screen debug view.
    public sealed class BTTrace
    {
        public readonly List<string> path = new List<string>();
        public string Leaf => path.Count > 0 ? path[path.Count - 1] : "";
        public override string ToString() => string.Join(" > ", path);
    }

    // Tries children in priority order; returns the first that does not fail.
    public sealed class Selector : BTNode
    {
        private readonly BTNode[] children;
        public Selector(string name, params BTNode[] children) : base(name) { this.children = children; }
        public override BTStatus Tick(BTTrace trace)
        {
            int mark = trace.path.Count;
            foreach (var child in children)
            {
                trace.path.RemoveRange(mark, trace.path.Count - mark);
                var status = child.Tick(trace);
                if (status != BTStatus.Failure) return status;
            }
            trace.path.RemoveRange(mark, trace.path.Count - mark);
            return BTStatus.Failure;
        }
    }

    // Runs children in order; stops at the first that fails or is still running.
    public sealed class Sequence : BTNode
    {
        private readonly BTNode[] children;
        public Sequence(string name, params BTNode[] children) : base(name) { this.children = children; }
        public override BTStatus Tick(BTTrace trace)
        {
            trace.path.Add(name);
            foreach (var child in children)
            {
                var status = child.Tick(trace);
                if (status != BTStatus.Success) return status;
            }
            return BTStatus.Success;
        }
    }

    public sealed class Condition : BTNode
    {
        private readonly Func<bool> test;
        public Condition(string name, Func<bool> test) : base(name) { this.test = test; }
        public override BTStatus Tick(BTTrace trace) => test() ? BTStatus.Success : BTStatus.Failure;
    }

    public sealed class ActionNode : BTNode
    {
        private readonly Func<BTStatus> action;
        public ActionNode(string name, Func<BTStatus> action) : base(name) { this.action = action; }
        public override BTStatus Tick(BTTrace trace)
        {
            trace.path.Add(name);
            return action();
        }
    }
}
