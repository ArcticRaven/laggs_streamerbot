using System;
using System.Collections.Generic;

namespace CozyBot
{
    public sealed class WordHit
    {
        public Term Term;
        // Positions in the text the form was made from.
        public int Start;
        public int End;
    }

    // Finds every term of one list in a single pass over a message, however many terms there are (Aho-Corasick).
    public sealed class WordMatcher
    {
        // Shorter words would turn up by chance in letters typed one at a time.
        const int ShortestJoined = 4;

        sealed class Key
        {
            public Term Term;
            public TextForm Form;
            public bool WordStart;
            public bool WordEnd;
        }

        readonly Dictionary<long, int> next = new();
        readonly List<int> fallback = new() { 0 };
        // The nearest shorter ending that is also a whole key.
        readonly List<int> shorter = new() { 0 };
        readonly List<List<Key>> keys = new() { null };

        public void Add(Term term, TextForm form)
        {
            if (form.Length == 0) return;
            int node = 0;
            for (int i = 0; i < form.Length; i++)
            {
                long step = Step(node, form[i]);
                if (!next.TryGetValue(step, out int child))
                {
                    child = keys.Count;
                    next[step] = child;
                    keys.Add(null);
                    fallback.Add(0);
                    shorter.Add(0);
                }
                node = child;
            }
            (keys[node] ??= new List<Key>()).Add(new Key
            {
                Term = term,
                Form = form,
                WordStart = term.Allow || term.Match == TermMatch.Word || term.Match == TermMatch.Wildcard && term.Text[0] != '*',
                WordEnd = !term.Allow && (term.Match == TermMatch.Word || term.Match == TermMatch.Wildcard && term.Text[0] == '*')
            });
        }

        static long Step(int node, char c) => ((long)node << 16) | c;

        // Call once after the last Add.
        public void Finish()
        {
            var children = new List<(char Letter, int Child)>[keys.Count];
            foreach (KeyValuePair<long, int> step in next)
                (children[step.Key >> 16] ??= new()).Add(((char)(step.Key & 0xFFFF), step.Value));

            var waiting = new Queue<int>();
            waiting.Enqueue(0);
            while (waiting.Count > 0)
            {
                int node = waiting.Dequeue();
                if (children[node] == null) continue;
                foreach ((char letter, int child) in children[node])
                {
                    int back = node == 0 ? 0 : Follow(fallback[node], letter);
                    fallback[child] = back;
                    shorter[child] = keys[back] != null ? back : shorter[back];
                    waiting.Enqueue(child);
                }
            }
        }

        int Follow(int node, char letter)
        {
            int child;
            while (!next.TryGetValue(Step(node, letter), out child))
            {
                if (node == 0) return 0;
                node = fallback[node];
            }
            return child;
        }

        // Allowed phrases found on the way are added to allowed, which carries over to the next form. The term is null when nothing is left to catch.
        public WordHit Find(TextForm form, List<(int Start, int End)> allowed)
        {
            List<(Key Key, int Start, int End)> found = null;

            int node = 0;
            for (int i = 0; i < form.Length; i++)
            {
                node = Follow(node, form[i]);
                for (int at = keys[node] != null ? node : shorter[node]; at != 0; at = shorter[at])
                {
                    foreach (Key key in keys[at])
                    {
                        int start = i + 1 - key.Form.Length;
                        if (!Fits(key, form, start, i + 1)) continue;
                        if (key.Term.Allow) allowed.Add((form.From(start), form.From(i) + 1));
                        else (found ??= new()).Add((key, start, i + 1));
                    }
                }
            }

            if (found == null) return null;
            foreach ((Key key, int start, int end) in found)
            {
                var hit = new WordHit { Term = key.Term, Start = form.From(start), End = form.From(end - 1) + 1 };
                if (!allowed.Exists(a => a.Start < hit.End && hit.Start < a.End)) return hit;
            }
            return null;
        }

        static bool Fits(Key key, TextForm form, int start, int end)
        {
            if (key.Term.Match == TermMatch.Exact && !key.Term.Allow) { if (start != 0 || end != form.Length) return false; }
            else
            {
                bool canBeLoose = end - start >= ShortestJoined;
                if (key.WordStart && !form.IsEdge(start) && !(canBeLoose && form.IsLoose(start))) return false;
                if (key.WordEnd && !form.IsEdge(end) && !(canBeLoose && form.IsLoose(end))) return false;
            }
            if (!form.IsSqueezed) return true;

            // A stretched word still counts, but a double letter in a term needs at least two in the message.
            // An allowed phrase has to have the same double letters, so it can't excuse a different word.
            for (int i = 0; i < key.Form.Length; i++)
            {
                int wanted = key.Form.Run(i), typed = form.Run(start + i);
                if (key.Term.Allow ? Math.Min(wanted, 2) != Math.Min(typed, 2) : typed < wanted) return false;
            }
            return true;
        }
    }
}
