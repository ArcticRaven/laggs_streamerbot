using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CozyBot
{
    // Reads a regex back as the words and phrases it catches, for the panel.
    // Each line is one phrase in parts, and each part is the words that can stand there. Optional pieces are left out.
    sealed class PatternWords
    {
        public const string Number = "(number)";
        const int MostWritten = 12, MostExpanded = 400;

        readonly string regex;
        int at;

        PatternWords(string regex) => this.regex = regex;

        // Null when the regex uses something this can't put in words.
        public static List<List<List<string>>> Read(string regex)
        {
            try
            {
                var reader = new PatternWords(regex);
                List<List<List<string>>> lines = reader.Choices();
                if (reader.at < regex.Length) return null;
                var whole = new List<string>();
                var inParts = new List<List<List<string>>>();
                foreach (List<List<string>> line in lines)
                {
                    if (line.Count == 1 || line.Aggregate(1L, (n, part) => n * part.Count) <= MostWritten) whole.AddRange(Join(line));
                    else inParts.Add(line);
                }
                whole = whole.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct().ToList();
                if (whole.Count > 0) inParts.Insert(0, new List<List<string>> { whole });
                return inParts.Count == 0 ? null : inParts;
            }
            catch (FormatException) { return null; }
        }

        List<List<List<string>>> Choices()
        {
            var lines = new List<List<List<string>>>();
            do lines.AddRange(Sequence()); while (Take('|'));
            return lines;
        }

        // One sequence is one line, unless it is nothing but a group: then every choice in the group is a line.
        List<List<List<string>>> Sequence()
        {
            var parts = new List<List<string>> { new() { "" } };
            List<List<List<string>>> onlyGroup = null;
            int pieces = 0;
            while (at < regex.Length && regex[at] != '|' && regex[at] != ')')
            {
                bool isGap = false;
                List<List<List<string>>> group = null;
                List<string> words;
                if (Take('('))
                {
                    if (Regex.IsMatch(regex.Substring(at), @"^\?<?[!=]")) { SkipGroup(); continue; }
                    if (Take('?') && !Take(':')) throw new FormatException();
                    group = Choices();
                    if (!Take(')')) throw new FormatException();
                    words = group.SelectMany(Join).Distinct().ToList();
                }
                else
                {
                    string piece = Piece();
                    if (piece == null) continue;
                    isGap = piece == " ";
                    words = new List<string> { piece };
                }
                int times = Times();
                if (times == 0) continue;
                pieces++;
                onlyGroup = pieces == 1 && times == 1 ? group : null;
                if (isGap) parts.Add(new List<string> { "" });
                else for (int i = 0; i < times; i++) parts[parts.Count - 1] = Combine(parts[parts.Count - 1], words, "");
            }
            return onlyGroup ?? new List<List<List<string>>> { parts };
        }

        // The text of one character or class, or null for something without width.
        string Piece()
        {
            char c = regex[at++];
            switch (c)
            {
                case '^': case '$': return null;
                case '.': return "…";
                case '[': return Class();
                case '\\': return Escape(at < regex.Length ? regex[at++] : throw new FormatException());
                default: return c.ToString();
            }
        }

        static string Escape(char c) => c switch
        {
            'b' or 'B' => null,
            'W' or 's' => " ",
            'w' or 'S' or 'D' => "…",
            'd' => Number,
            _ when char.IsLetterOrDigit(c) => throw new FormatException(),
            _ => c.ToString()
        };

        string Class()
        {
            int end = at;
            if (end < regex.Length && regex[end] == '^') return NotIn();
            while (end < regex.Length && regex[end] != ']') end += regex[end] == '\\' ? 2 : 1;
            if (end >= regex.Length) throw new FormatException();
            string inside = regex.Substring(at, end - at);
            at = end + 1;
            if (inside.StartsWith(@"\W") || inside.StartsWith(@"\s")) return " ";
            if (inside.StartsWith(@"\d") || inside.StartsWith("0-9")) return Number;
            if (inside.StartsWith(@"\w")) return "…";
            // A letter says more than the digit standing in for it.
            string plain = inside.Replace("\\", "");
            foreach (char c in plain) if (char.IsLetter(c)) return c.ToString();
            return plain.Length > 0 ? plain[0].ToString() : throw new FormatException();
        }

        string NotIn()
        {
            int end = regex.IndexOf(']', at);
            if (end < 0) throw new FormatException();
            at = end + 1;
            return "…";
        }

        // How often the piece must be there at least.
        int Times()
        {
            int least = 1;
            if (Take('?') || Take('*')) least = 0;
            else if (Take('+')) { }
            else if (at < regex.Length && regex[at] == '{')
            {
                Match match = Regex.Match(regex.Substring(at), @"^\{(\d{1,2})(,\d*)?\}");
                if (!match.Success) throw new FormatException();
                least = int.Parse(match.Groups[1].Value);
                at += match.Length;
            }
            else return 1;
            Take('?');
            return least;
        }

        void SkipGroup()
        {
            for (int depth = 1; depth > 0; at++)
            {
                if (at >= regex.Length) throw new FormatException();
                char c = regex[at];
                if (c == '\\') at++;
                else if (c == '[') { while (at < regex.Length && regex[at] != ']') at += regex[at] == '\\' ? 2 : 1; }
                else if (c == '(') depth++;
                else if (c == ')') depth--;
            }
        }

        bool Take(char c)
        {
            if (at >= regex.Length || regex[at] != c) return false;
            at++;
            return true;
        }

        static List<string> Join(List<List<string>> line) => line.Aggregate((all, part) => Combine(all, part, " "));

        static List<string> Combine(List<string> first, List<string> then, string between)
        {
            if ((long)first.Count * then.Count > MostExpanded) throw new FormatException();
            return first.SelectMany(a => then.Select(b => a + between + b)).ToList();
        }
    }
}
