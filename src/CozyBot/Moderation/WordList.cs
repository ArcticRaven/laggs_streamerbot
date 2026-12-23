using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LiteDB;

namespace CozyBot
{
    public enum Strictness { Plain, Smart, Strict }
    public enum TermMatch { Word, Part, Exact, Wildcard, Pattern }

    public sealed class WordList : FilterOptions
    {
        public const string Hate = "hate";

        public WordList()
        {
            Exempt = Roles.Editor;
            State = FilterState.Delete;
        }

        public int Id { get; set; }
        public string Name { get; set; }
        // Which shipped list this is, or null for her own.
        public string BuiltIn { get; set; }
        public int Version { get; set; }
        // Her terms differ from the shipped ones, so an update leaves them alone.
        public bool Edited { get; set; }
        public Strictness Strictness { get; set; } = Strictness.Smart;
        public TermMatch DefaultMatch { get; set; }
        public string NoteKey { get; set; } = "moderationTopic";
        public List<string> NoteTexts { get; set; } = new();
        public bool Hidden { get; set; }
        public int Order { get; set; }
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

        [BsonIgnore] public bool IsHate => BuiltIn == Hate;

        public WordList Copy()
        {
            var copy = (WordList)MemberwiseClone();
            copy.ExemptPeople = ExemptPeople.ToList();
            copy.NoteTexts = NoteTexts.ToList();
            return copy;
        }
    }

    public sealed class Term
    {
        public int Id { get; set; }
        public int ListId { get; set; }
        public string Text { get; set; }
        public TermMatch Match { get; set; }
        // An allowed phrase: nothing inside it can be caught.
        public bool Allow { get; set; }
        public string Note { get; set; }
        public int Hits { get; set; }
        public int Fine { get; set; }
        // A pattern that was too slow three times.
        public bool Off { get; set; }
        public DateTime AddedUtc { get; set; } = DateTime.UtcNow;

        [BsonIgnore] public int Overruns;

        public Term Copy() => (Term)MemberwiseClone();

        // A star is a sign for the bot, except in a term that has to be the whole message.
        public string Core() => Match == TermMatch.Exact && !Allow ? Text : Text.Trim('*');

        // How Twitch would write this term, or null when Twitch would refuse it.
        public string ForTwitch()
        {
            if (Match is TermMatch.Exact or TermMatch.Pattern || Allow) return null;
            string text = Match == TermMatch.Part ? "*" + Text + "*" : Text;
            int counted = text.Count(c => c != '*' && !char.IsWhiteSpace(c));
            return text.Length <= 500 && counted >= (Match == TermMatch.Word ? 2 : 3) ? text : null;
        }
    }

    // A list ready for checking messages. Made again whenever the list changes.
    public sealed class ReadyList
    {
        const int SlowestPatternMs = 50;
        const int OverrunsAllowed = 3;

        readonly WordMatcher matcher = new();
        readonly List<(Term Term, Regex Regex)> patterns = new();

        public ReadyList(WordList list, IEnumerable<Term> terms)
        {
            List = list;
            People = new HashSet<string>(list.ExemptPeople.Select(Viewers.CleanLogin));
            foreach (Term term in terms)
            {
                if (term.Match != TermMatch.Pattern || term.Allow)
                    foreach (TextForm key in TextForms.KeysFor(term.Core(), list.Strictness)) matcher.Add(term, key);
                else if (!term.Off) patterns.Add((term, Compile(term.Text)));
            }
            matcher.Finish();
        }

        public WordList List { get; }
        public HashSet<string> People { get; }
        public Action<Term> TooSlow { get; set; } = _ => { };

        public static Regex Compile(string pattern) =>
            new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(SlowestPatternMs));

        public WordHit Find(TextForms forms)
        {
            var allowed = new List<(int Start, int End)>();
            foreach ((_, TextForm form) in forms.For(List.Strictness))
                if (matcher.Find(form, allowed) is WordHit hit) return hit;
            return patterns.Count == 0 ? null : FindPattern(Blank(forms.Text, allowed));
        }

        static string Blank(string text, List<(int Start, int End)> allowed)
        {
            if (allowed.Count == 0) return text;
            char[] chars = text.ToCharArray();
            foreach ((int start, int end) in allowed)
                for (int i = start; i < end; i++) chars[i] = ' ';
            return new string(chars);
        }

        WordHit FindPattern(string text)
        {
            foreach ((Term term, Regex regex) in patterns)
            {
                if (term.Off) continue;
                try
                {
                    Match match = regex.Match(text);
                    if (match.Success) return new WordHit { Term = term, Start = match.Index, End = match.Index + match.Length };
                }
                catch (RegexMatchTimeoutException)
                {
                    if (++term.Overruns < OverrunsAllowed) continue;
                    term.Off = true;
                    TooSlow(term);
                }
            }
            return null;
        }
    }
}
