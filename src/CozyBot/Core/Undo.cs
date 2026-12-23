using System;
using System.Collections.Generic;

namespace CozyBot
{
    public sealed class Undo
    {
        const int Limit = 20;
        readonly LinkedList<(string What, Action Back)> steps = new();

        public int Count => steps.Count;

        public void Push(string what, Action back)
        {
            steps.AddLast((what, back));
            if (steps.Count > Limit) steps.RemoveFirst();
        }

        // Returns what was put back, or null when there is nothing left.
        public string Step()
        {
            LinkedListNode<(string What, Action Back)> step = steps.Last;
            if (step == null) return null;
            // A refused step stays, so she can try again.
            step.Value.Back();
            steps.Remove(step);
            return step.Value.What;
        }
    }
}
