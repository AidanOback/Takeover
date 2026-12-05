using System;
using System.Collections.Generic;

namespace Takeover.AI
{
    // What a step answers when asked to run: it worked, it failed, or it is still busy.
    public enum BTStatus { Success, Failure, Running }

    // The AI's decisions are a list of things it could do, most important first. The whole list is checked
    // again every frame, so a more important thing takes over the moment it becomes possible.
    public abstract class BTNode
    {
        public readonly string name;
        // Every step has a name, shown in the debug view.
        protected BTNode(string name) { this.name = name; }
        public abstract BTStatus Tick(BTTrace trace);
    }

    // Records which nodes ran this tick, for the on-screen debug view.
    public sealed class BTTrace
    {
        public readonly List<string> path = new List<string>();
        public override string ToString() => string.Join(" > ", path);
    }

    // Tries children in priority order; returns the first that does not fail.
    public sealed class Selector : BTNode
    {
        private readonly BTNode[] children;
        // A list of choices. It is given its options in order of importance.
        public Selector(string name, params BTNode[] children) : base(name) { this.children = children; }
        // Tries each option in turn and stops at the first one that works or is still busy.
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
        // A list of things that must all happen, in order.
        public Sequence(string name, params BTNode[] children) : base(name) { this.children = children; }
        // Runs each step in turn and stops at the first one that fails or is still busy.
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

    // A yes/no question, such as "is a teammate close?".
    public sealed class Condition : BTNode
    {
        private readonly Func<bool> test;
        // Give it a name and the question to ask.
        public Condition(string name, Func<bool> test) : base(name) { this.test = test; }
        public override BTStatus Tick(BTTrace trace) => test() ? BTStatus.Success : BTStatus.Failure;
    }

    // Something to do, such as "walk to the plate".
    public sealed class ActionNode : BTNode
    {
        private readonly Func<BTStatus> action;
        // Give it a name and the thing to do.
        public ActionNode(string name, Func<BTStatus> action) : base(name) { this.action = action; }
        // Does the thing and reports how it went.
        public override BTStatus Tick(BTTrace trace)
        {
            trace.path.Add(name);
            return action();
        }
    }
}
