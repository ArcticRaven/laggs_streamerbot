using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LiteDB;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    public sealed class ShippedPattern
    {
        public string Name;
        public string Find;
        // How to write it on Twitch, which has no regex.
        public List<string> Words;
    }

    // A list as it ships with a version.
    public sealed class ShippedList
    {
        public string Key { get; set; }
        public int Version { get; set; }
        public int Order { get; set; }
        public string Name { get; set; }
        public Strictness Strictness { get; set; }
        public Roles Exempt { get; set; }
        public FilterScope Scope { get; set; }
        public bool Note { get; set; }
        public bool Hidden { get; set; }
        public List<ShippedPattern> Patterns { get; set; } = new();
        // Base64 of {"patterns":[]}, so slurs are not in plain sight in the repository.
        public string Encoded { get; set; }

        public static ShippedList Read(string file)
        {
            var list = Json.Read<ShippedList>(File.ReadAllText(file));
            if (list.Encoded == null) return list;
            list.Patterns = Json.Read<ShippedList>(Encoding.UTF8.GetString(Convert.FromBase64String(list.Encoded))).Patterns;
            return list;
        }
    }

    public sealed class AddResult
    {
        public List<Term> Added = new();
        public List<string> Duplicates = new();
        public List<Refusal> Refused = new();
        // Terms that need a second click. They are not added until she confirms.
        public List<Refusal> Broad = new();
    }

    public sealed class Refusal
    {
        public string Text;
        public string Reason;
    }

    // The word lists and their terms, in memory and in the database.
    public sealed class WordLists
    {
        public const int MostTerms = 10000;

        readonly Bot bot;
        readonly List<ReadyList> ready = new();
        readonly Dictionary<int, List<Term>> terms = new();
        readonly HashSet<string> commonWords;
        // Allowed phrases that count for every list. Never saved as a list itself.
        readonly WordList everywhere = new() { Name = "Every list", Strictness = Strictness.Strict };

        public WordLists(Bot bot)
        {
            this.bot = bot;
            commonWords = new HashSet<string>(File.ReadAllLines(Path.Combine(Folder, "common-words.txt")));
        }

        string Folder => Path.Combine(bot.VersionFolder, "defaults", "lists");
        ILiteCollection<WordList> ListRows => bot.Store.Of<WordList>("modlists");
        ILiteCollection<Term> TermRows => bot.Store.Of<Term>("modterms");

        // In the order they are checked.
        public IReadOnlyList<ReadyList> Ready => ready;
        public IEnumerable<WordList> All => ready.Select(r => r.List);

        public void Load()
        {
            TermRows.EnsureIndex(t => t.ListId);
            foreach (IGrouping<int, Term> group in TermRows.FindAll().GroupBy(t => t.ListId)) terms[group.Key] = group.ToList();
            List<WordList> saved = ListRows.FindAll().ToList();
            foreach (ShippedList shipped in Directory.GetFiles(Folder, "*.json").Select(ShippedList.Read).OrderBy(s => s.Order))
                Bring(shipped, saved);
            foreach (WordList list in saved.OrderBy(l => l.Order)) Prepare(list);
        }

        void Bring(ShippedList shipped, List<WordList> saved)
        {
            WordList list = saved.Find(l => l.BuiltIn == shipped.Key);
            if (list == null)
            {
                list = FromShipped(shipped);
                list.Order = saved.Count == 0 ? 0 : saved.Max(l => l.Order) + 1;
                ListRows.Insert(list);
                saved.Add(list);
            }
            else if (list.Edited || list.Version >= shipped.Version) return;
            list.Version = shipped.Version;
            ListRows.Update(list);
            ReplaceTerms(list.Id, ShippedTerms(shipped, list.Id));
        }

        static WordList FromShipped(ShippedList shipped) => new()
        {
            BuiltIn = shipped.Key,
            Version = shipped.Version,
            Name = shipped.Name,
            Strictness = shipped.Strictness,
            Exempt = shipped.Exempt,
            Scope = shipped.Scope,
            Note = shipped.Note,
            Hidden = shipped.Hidden
        };

        static List<Term> ShippedTerms(ShippedList shipped, int listId) => shipped.Patterns
            .Select(p => new Term { ListId = listId, Match = TermMatch.Pattern, Text = p.Find, Phrase = p.Name, Words = p.Words }).ToList();

        // Counts of terms that stay are kept.
        void ReplaceTerms(int listId, List<Term> fresh)
        {
            foreach (Term old in TermsOf(listId))
            {
                Term same = fresh.Find(t => t.Text == old.Text && t.Allow == old.Allow);
                if (same == null) continue;
                same.Hits = old.Hits;
                same.Fine = old.Fine;
            }
            bot.Store.InTransaction(() =>
            {
                TermRows.DeleteMany(t => t.ListId == listId);
                TermRows.InsertBulk(fresh);
            });
            terms[listId] = fresh;
        }

        void Prepare(WordList list)
        {
            var fresh = new ReadyList(list, TermsOf(list.Id).Concat(TermsOf(0)))
            {
                TooSlow = term =>
                {
                    TermRows.Update(term);
                    bot.Log.Warn("A pattern in the list " + list.Name + " was too slow three times and is off");
                    Changed();
                }
            };
            int index = ready.FindIndex(r => r.List.Id == list.Id);
            if (index >= 0) ready[index] = fresh;
            else ready.Add(fresh);
        }

        void Changed() => bot.Web.Push("moderation", null);

        public List<Term> TermsOf(int listId) => terms.TryGetValue(listId, out List<Term> found) ? found : terms[listId] = new List<Term>();

        // 0 is the phrases allowed everywhere.
        public WordList Get(int id) => id == 0 ? everywhere
            : All.FirstOrDefault(l => l.Id == id) ?? throw new InvalidValueException("That list was deleted.");

        public Term GetTerm(int id) => terms.Values.SelectMany(t => t).FirstOrDefault(t => t.Id == id)
            ?? throw new InvalidValueException("That phrase was deleted.");

        public void CountHit(Term term)
        {
            term.Hits++;
            TermRows.Update(term);
        }

        public void CountFine(Term term)
        {
            term.Fine++;
            TermRows.Update(term);
        }

        // Every change goes through here: it can be undone, is saved, and is in force straight away.
        void Change(WordList list, Action work, WordList replacement = null)
        {
            Remember(list);
            work?.Invoke();
            Save(replacement ?? list);
        }

        void Remember(WordList list)
        {
            WordList before = list.Copy();
            List<Term> termsBefore = TermsOf(list.Id).Select(t => t.Copy()).ToList();
            bot.Undo.Push("word list", () =>
            {
                ReplaceTerms(before.Id, termsBefore);
                Save(before);
            });
        }

        void Save(WordList list)
        {
            if (list.Id != 0)
            {
                list.UpdatedUtc = DateTime.UtcNow;
                ListRows.Upsert(list);
                Prepare(list);
                Sort();
            }
            else foreach (WordList each in All.ToList()) Prepare(each);
            Changed();
        }

        void Sort() => ready.Sort((a, b) => a.List.Order.CompareTo(b.List.Order));

        public WordList Create(string name, FilterState state, Action<WordList> setUp = null)
        {
            var list = new WordList { Name = CleanName(name), State = state, Order = All.Max(l => l.Order) + 1 };
            setUp?.Invoke(list);
            ListRows.Insert(list);
            Save(list);
            bot.Undo.Push("new list", () =>
            {
                RefuseWhileSent(list.Id);
                Drop(list.Id);
            });
            return list;
        }

        public static string CleanName(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length is 0 or > 60) throw new InvalidValueException("Use a name of up to 60 characters.");
            return name;
        }

        public WordList Duplicate(int id)
        {
            WordList source = Get(id);
            WordList copy = Create(source.Name.Substring(0, Math.Min(source.Name.Length, 55)) + " copy", source.State, l =>
            {
                l.Strictness = source.Strictness;
                l.DefaultMatch = source.DefaultMatch;
                l.Exempt = source.Exempt;
                l.ExemptPeople = source.ExemptPeople.ToList();
                l.Scope = source.Scope;
                l.TimeoutSeconds = source.TimeoutSeconds;
                l.Note = source.Note;
                l.NoteTexts = source.NoteTexts.ToList();
                l.Hidden = source.Hidden;
            });
            Fill(copy, TermsOf(id).Select(t => new Term { Text = t.Text, Match = t.Match, Phrase = t.Phrase, Words = t.Words, Allow = t.Allow, Note = t.Note }));
            return copy;
        }

        // Puts checked terms into a list that was just created.
        public void Fill(WordList list, IEnumerable<Term> fresh)
        {
            var rows = fresh.ToList();
            foreach (Term term in rows) term.ListId = list.Id;
            ReplaceTerms(list.Id, rows);
            Save(list);
        }

        public void Delete(int id)
        {
            WordList list = Get(id);
            if (list.BuiltIn != null || id == 0) throw new InvalidValueException("Built-in lists can’t be deleted, but you can turn them off.");
            RefuseWhileSent(id);
            Remember(list);
            Drop(id);
        }

        // Without the list there would be no way left to take its terms off Twitch.
        void RefuseWhileSent(int id)
        {
            if (bot.Store.Of<SentTerm>("modsent").Exists(s => s.ListId == id))
                throw new InvalidValueException("Use Remove from Twitch first, then delete the list.");
        }

        void Drop(int id)
        {
            ready.RemoveAll(r => r.List.Id == id);
            terms.Remove(id);
            TermRows.DeleteMany(t => t.ListId == id);
            ListRows.Delete(id);
            Changed();
        }

        public void SetOrder(List<int> ids)
        {
            if (ids.Count != ready.Count || ids.Distinct().Count() != ids.Count) throw new InvalidValueException("The lists changed. Reload the page and try again.");
            if (!Get(ids[0]).IsHate) throw new InvalidValueException("The slurs list always stays first.");
            List<int> before = All.Select(l => l.Id).ToList();
            ApplyOrder(ids);
            bot.Undo.Push("list order", () => ApplyOrder(before.Where(id => All.Any(l => l.Id == id)).ToList()));
        }

        void ApplyOrder(List<int> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                WordList list = Get(ids[i]);
                list.Order = i;
                ListRows.Update(list);
            }
            Sort();
            Changed();
        }

        public void Edit(int id, JObject data)
        {
            WordList list = Get(id);
            WordList fresh = list.Copy();
            fresh.Name = CleanName(Take("name", list.Name));
            fresh.State = Take("state", list.State);
            fresh.Strictness = Take("strictness", list.Strictness);
            fresh.DefaultMatch = Take("defaultMatch", list.DefaultMatch);
            fresh.Exempt = Take("exempt", list.Exempt);
            fresh.ExemptPeople = Take("exemptPeople", list.ExemptPeople).Select(Viewers.CleanLogin).Where(p => p.Length > 0).Distinct().ToList();
            fresh.Scope = Take("scope", list.Scope);
            fresh.TimeoutSeconds = Take("timeoutSeconds", list.TimeoutSeconds);
            fresh.Note = Take("note", list.Note);
            fresh.NoteTexts = Take("noteTexts", list.NoteTexts).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
            fresh.Hidden = Take("hidden", list.Hidden);
            CheckSettings(fresh);
            Change(list, null, fresh);

            T Take<T>(string name, T current) => data[name] == null ? current : data[name].ToObject<T>(Json.Serializer);
        }

        static void CheckSettings(WordList list)
        {
            if (list.TimeoutSeconds != 0 && list.TimeoutSeconds is < 10 or > 86400)
                throw new InvalidValueException("A timeout can be 10 seconds to 1 day.");
            if (list.NoteTexts.Exists(Wording.StartsCommand)) throw new InvalidValueException("A message can't start with / or a dot.");
            if (!list.IsHate) return;
            if (list.Exempt != Roles.None || list.ExemptPeople.Count > 0) throw new InvalidValueException("This list applies to everyone.");
            if (list.Note) throw new InvalidValueException("This list doesn’t send a message in chat.");
        }

        public void Reset(int id)
        {
            WordList list = Get(id);
            ShippedList shipped = Directory.GetFiles(Folder, "*.json").Select(ShippedList.Read).FirstOrDefault(s => s.Key == list.BuiltIn)
                ?? throw new InvalidValueException("Only built-in lists can be reset.");
            WordList fresh = FromShipped(shipped);
            fresh.Id = list.Id;
            fresh.Order = list.Order;
            Change(list, () => ReplaceTerms(id, ShippedTerms(shipped, id)), fresh);
        }

        // "plonk*" and "*plonk*" mean the same as on Twitch.
        public static Term Parse(string text, TermMatch match)
        {
            text = text.Trim();
            if (match is TermMatch.Pattern or TermMatch.Exact || text.Length < 2) return new Term { Text = text, Match = match };
            bool open = text[0] == '*', close = text[text.Length - 1] == '*';
            if (open && close) return new Term { Text = text.Trim('*').Trim(), Match = TermMatch.Part };
            return new Term { Text = text, Match = open || close ? TermMatch.Wildcard : match };
        }

        // One per line, or separated by commas when it is all on one line.
        public static List<string> Split(string text)
        {
            char[] breaks = text.Trim().IndexOf('\n') >= 0 ? new[] { '\n' } : new[] { ',' };
            return text.Split(breaks).Select(t => t.Trim().Trim('\uFEFF')).Where(t => t.Length > 0).ToList();
        }

        // Sorts terms into good, double, refused and too broad. Nothing is saved.
        public AddResult Check(IEnumerable<Term> wanted, WordList list, bool broadIsFine)
        {
            var result = new AddResult();
            var taken = new HashSet<string>(TermsOf(list.Id).Select(t => KeyOf(t, list.Strictness)));
            foreach (Term term in wanted)
            {
                string problem = ProblemWith(term);
                if (problem != null) result.Refused.Add(new Refusal { Text = term.Label, Reason = problem });
                else if (taken.Contains(KeyOf(term, list.Strictness))) result.Duplicates.Add(term.Label);
                else if (!broadIsFine && WhyBroad(term) is string broad) result.Broad.Add(new Refusal { Text = term.Label, Reason = broad });
                else
                {
                    taken.Add(KeyOf(term, list.Strictness));
                    result.Added.Add(term);
                }
            }
            if (TermsOf(list.Id).Count + result.Added.Count > MostTerms) throw new InvalidValueException($"A list can have up to {MostTerms} phrases.");
            return result;
        }

        static string KeyOf(Term term, Strictness strictness)
        {
            string kind = term.Allow ? "+" : "-";
            if (term.Match == TermMatch.Pattern && !term.Allow) return kind + "/" + term.Text;
            TextForm key = TextForm.Fold(term.Text, strictness == Strictness.Strict);
            return kind + (strictness == Strictness.Plain ? key : key.Leet() ?? key);
        }

        static string ProblemWith(Term term)
        {
            if (term.Text.Length is < 2 or > 500) return "Use 2 to 500 characters.";
            if (term.Match == TermMatch.Pattern && !term.Allow) return ProblemWithPattern(term.Text);
            if (TextForm.Fold(term.Core()).Length == 0) return "Use letters or numbers.";
            if (term.Allow || term.Match == TermMatch.Exact) return null;
            if (term.Text.Trim('*').IndexOf('*') >= 0) return "The * can only go at the start or the end.";
            if (term.Match != TermMatch.Wildcard) return null;
            if (term.Text.IndexOf('*') < 0) return "Put a * at the start or the end.";
            return term.Text.Count(c => c != '*' && c != ' ') < 3 ? "Use at least 3 characters besides the *." : null;
        }

        static string ProblemWithPattern(string pattern)
        {
            try
            {
                Regex regex = ReadyList.Compile(pattern);
                if (regex.IsMatch("")) return "This regex matches every message.";
                foreach (string sample in new[] { new string('a', 500), new string('1', 500), string.Concat(Enumerable.Repeat("ab c1 ", 80)) })
                {
                    regex.IsMatch(sample);
                    // Slow patterns are slowest when the end doesn't fit.
                    regex.IsMatch(sample + "!");
                }
                return null;
            }
            catch (RegexMatchTimeoutException) { return "This regex is too slow."; }
            catch (ArgumentException) { return "This regex isn’t valid."; }
        }

        public string WhyBroad(Term term)
        {
            if (term.Allow || term.Match == TermMatch.Exact || term.Match == TermMatch.Pattern && (term.Phrase == null || term.Words != null)) return null;
            string plain = TextForm.Fold(term.Label.Trim('*')).ToString();
            if (plain.Length <= 3) return "Very short, so it could delete normal messages.";
            return term.Match is TermMatch.Part or TermMatch.Pattern && commonWords.Contains(plain) ? "A common word, so it could delete normal messages." : null;
        }

        public AddResult Add(int listId, IEnumerable<Term> wanted, bool broadIsFine)
        {
            WordList list = Get(listId);
            AddResult result = Check(wanted, list, broadIsFine);
            if (result.Added.Count == 0) return result;
            Change(list, () =>
            {
                foreach (Term term in result.Added) term.ListId = listId;
                TermRows.InsertBulk(result.Added);
                TermsOf(listId).AddRange(result.Added);
                list.Edited = true;
            });
            return result;
        }

        public void EditTerm(int id, TermMatch match, string note, bool broadIsFine)
        {
            Term term = GetTerm(id);
            bool keepStars = match == term.Match || match == TermMatch.Wildcard;
            var changed = new Term { Text = keepStars ? term.Text : term.Text.Trim('*'), Match = match, Phrase = match == TermMatch.Pattern ? term.Phrase : null, Allow = term.Allow };
            string problem = ProblemWith(changed) ?? (broadIsFine || match == term.Match ? null : WhyBroad(changed));
            if (problem != null) throw new InvalidValueException(problem);
            WordList list = Get(term.ListId);
            Change(list, () =>
            {
                term.Text = changed.Text;
                term.Match = match;
                term.Note = note;
                term.Off = false;
                term.Overruns = 0;
                TermRows.Update(term);
                list.Edited = true;
            });
        }

        public void DeleteTerms(int listId, HashSet<int> ids)
        {
            WordList list = Get(listId);
            Change(list, () =>
            {
                TermsOf(listId).RemoveAll(t => ids.Contains(t.Id));
                bot.Store.InTransaction(() => { foreach (int id in ids) TermRows.Delete(id); });
                list.Edited = true;
            });
        }
    }
}
