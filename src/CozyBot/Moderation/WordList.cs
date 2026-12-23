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
        // What mods ban with !phrase.
        public const string FromChat = "chat";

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
        // What a pattern looks for in plain words. Shown instead of the regex.
        public string Phrase { get; set; }
        // The spellings of a pattern that Twitch can block. Without them it is the phrase itself.
        public List<string> Words { get; set; }
        // An allowed phrase: nothing inside it can be caught.
        public bool Allow { get; set; }
        public string Note { get; set; }
        public int Hits { get; set; }
        public int Fine { get; set; }
        // A pattern that was too slow three times.
        public bool Off { get; set; }
        public DateTime AddedUtc { get; set; } = DateTime.UtcNow;

        [BsonIgnore] public int Overruns;
        [BsonIgnore] public string Label => Phrase ?? Text;

        public Term Copy() => (Term)MemberwiseClone();

        // A star is a sign for the bot, except in a term that has to be the whole message.
        public string Core() => Match == TermMatch.Exact && !Allow ? Text : Text.Trim('*');

        // How Twitch would write this term. Empty when Twitch would refuse it.
        public IEnumerable<string> ForTwitch()
        {
            if (Allow || Match == TermMatch.Exact) return Enumerable.Empty<string>();
            IEnumerable<string> texts = Match switch
            {
                TermMatch.Pattern => Words ?? (Phrase == null ? new List<string>() : new List<string> { Phrase }),
                TermMatch.Part => new[] { "*" + Text + "*" },
                _ => new[] { Text }
            };
            return texts.Where(t => t.Length <= 500 && t.Count(c => c != '*' && !char.IsWhiteSpace(c)) >= (t.IndexOf('*') < 0 ? 2 : 3));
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
            return patterns.Count == 0 ? null : FindPattern(forms.ForPatterns(List.Strictness), allowed);
        }

        WordHit FindPattern(List<(string Text, TextForm Form)> readings, List<(int Start, int End)> allowed)
        {
            foreach ((Term term, Regex regex) in patterns)
            {
                if (term.Off) continue;
                try
                {
                    foreach ((string text, TextForm form) in readings)
                        for (Match match = regex.Match(text); match.Success; match = match.NextMatch())
                        {
                            if (match.Length == 0) continue;
                            int last = match.Index + match.Length - 1;
                            var hit = new WordHit { Term = term, Start = form?.From(match.Index) ?? match.Index, End = (form?.From(last) ?? last) + 1 };
                            if (!allowed.Exists(a => a.Start < hit.End && hit.Start < a.End)) return hit;
                        }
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
