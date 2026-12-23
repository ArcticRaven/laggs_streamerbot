using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // A term this bot put into her channel's blocked terms. Only these are ever removed from Twitch.
    public sealed class SentTerm
    {
        public int Id { get; set; }
        public int ListId { get; set; }
        public string Text { get; set; }
    }

    public sealed class SharedTerm
    {
        public string Text;
        public TermMatch Match;
        public string Phrase;
        public List<string> Words;
    }

    // The full export, for another streamer who uses this bot.
    public sealed class SharedList
    {
        public const string Kind = "cozybot word list";

        public string Format;
        public string Name;
        public Strictness Strictness = Strictness.Smart;
        public TermMatch DefaultMatch;
        public Roles Exempt = Roles.Editor;
        public FilterScope Scope;
        public int TimeoutSeconds;
        public bool Note;
        public List<string> NoteTexts = new();
        public List<SharedTerm> Terms = new();
        public List<string> Allowed = new();
    }

    // Moves lists in and out: files, and Twitch's own blocked terms.
    sealed class ListSharing
    {
        // Two calls a second keeps well inside Twitch's limits.
        static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(500);
        const int RefusalsInARow = 5;
        const string NoAnswer = "Couldn’t get your list from Twitch. Check that it’s connected in Streamer.bot.";

        readonly Bot bot;
        readonly WordLists lists;
        Import waiting;
        Job job;

        sealed class Import
        {
            public string Id = Guid.NewGuid().ToString("N");
            public SharedList List;
            public List<Term> Terms;
        }

        sealed class Job
        {
            public int ListId;
            // send or remove
            public string Kind;
            public int Total;
            public int Done;
            public int Changed;
            public int AlreadyThere;
            public int Refused;
            public bool Running = true;
            public string Problem;
            internal Queue<string> Left;
            internal int RefusedInARow;
        }

        public ListSharing(Bot bot, WordLists lists)
        {
            this.bot = bot;
            this.lists = lists;
        }

        Streamer.bot.Plugin.Interface.IInlineInvokeProxy Cph => bot.Cph;
        LiteDB.ILiteCollection<SentTerm> Sent => bot.Store.Of<SentTerm>("modsent");

        public void Start()
        {
            bot.Web.Get("moderation/export/summary", r => Summary(IdOf(r)));
            bot.Web.Get("moderation/export", r => r.Query["format"] == "json" ? ExportFull(IdOf(r)) : ExportForTwitch(IdOf(r)));
            bot.Web.Post("moderation/import/preview", r => Preview((string)r.Data["text"] ?? "", (string)r.Data["name"]));
            bot.Web.Post("moderation/import/confirm", r => Confirm(r.Data));
            bot.Web.Get("moderation/twitch", r => TwitchState(IdOf(r)));
            bot.Web.Post("moderation/twitch/send", r => Send((int)r.Data["id"]));
            bot.Web.Post("moderation/twitch/remove", r => Remove((int)r.Data["id"]));
            bot.Web.Post("moderation/twitch/stop", r => { Finish(null); return job; });
            bot.Web.Post("moderation/twitch/get", r => GetFromTwitch());
        }

        static int IdOf(Request request) => int.TryParse(request.Query["id"], out int id) && id > 0
            ? id : throw new InvalidValueException("The number of the list is missing.");

        List<string> ForTwitch(int id) =>
            lists.TermsOf(id).SelectMany(t => t.ForTwitch()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        object Summary(int id)
        {
            WordList list = lists.Get(id);
            int terms = ForTwitch(id).Count;
            return new { Terms = terms, LeftOut = lists.TermsOf(id).Count(t => !t.Allow && !t.ForTwitch().Any()), HasSlurs = list.IsHate };
        }

        FileReply ExportForTwitch(int id) =>
            File(lists.Get(id).Name, ".txt", string.Join("\r\n", ForTwitch(id)));

        FileReply ExportFull(int id)
        {
            WordList list = lists.Get(id);
            List<Term> terms = lists.TermsOf(id);
            return File(list.Name, ".json", Json.Write(new SharedList
            {
                Format = SharedList.Kind,
                Name = list.Name,
                Strictness = list.Strictness,
                DefaultMatch = list.DefaultMatch,
                Exempt = list.Exempt,
                Scope = list.Scope,
                TimeoutSeconds = list.TimeoutSeconds,
                Note = list.Note,
                NoteTexts = list.NoteTexts,
                Terms = terms.Where(t => !t.Allow).Select(t => new SharedTerm { Text = t.Text, Match = t.Match, Phrase = t.Phrase, Words = t.Words }).ToList(),
                Allowed = terms.Where(t => t.Allow).Select(t => t.Text).ToList()
            }, true));
        }

        static FileReply File(string name, string ending, string text)
        {
            string plain = new(name.Select(c => c < 128 && char.IsLetterOrDigit(c) ? c : '-').ToArray());
            return new FileReply
            {
                Name = (plain.Trim('-') is { Length: > 0 } safe ? safe : "list") + ending,
                Bytes = new UTF8Encoding(false).GetBytes(text)
            };
        }

        object Preview(string text, string name)
        {
            bool isFull = text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("{", StringComparison.Ordinal);
            SharedList list = isFull ? ReadFull(text) : ReadPlain(text);
            if (!string.IsNullOrWhiteSpace(name)) list.Name = name;
            list.Name = WordLists.CleanName(string.IsNullOrWhiteSpace(list.Name) ? "Imported list" : list.Name);
            if (list.Terms.Count + list.Allowed.Count > WordLists.MostTerms) throw new InvalidValueException($"A list can have up to {WordLists.MostTerms} phrases.");

            IEnumerable<Term> wanted = list.Terms.Select(t => new Term { Text = (t.Text ?? "").Trim(), Match = t.Match, Phrase = t.Phrase, Words = t.Words })
                .Concat(list.Allowed.Select(a => new Term { Text = (a ?? "").Trim(), Allow = true }));
            AddResult all = lists.Check(wanted, new WordList { Id = -1, Strictness = list.Strictness }, true);
            List<Refusal> broad = all.Added.Select(t => new Refusal { Text = t.Label, Reason = lists.WhyBroad(t) })
                .Where(b => b.Reason != null).ToList();
            waiting = new Import { List = list, Terms = all.Added };
            return new
            {
                waiting.Id,
                list.Name,
                New = all.Added.Where(t => !t.Allow).Select(t => new { Text = t.Label, t.Match }),
                Allowed = all.Added.Where(t => t.Allow).Select(t => t.Text),
                all.Duplicates,
                all.Refused,
                Broad = broad
            };
        }

        static SharedList ReadPlain(string text) => new()
        {
            Terms = WordLists.Split(text).Select(PhraseRegex.Make)
                .Select(t => new SharedTerm { Text = t.Text, Match = t.Match, Phrase = t.Phrase }).ToList()
        };

        static SharedList ReadFull(string text)
        {
            SharedList list;
            try { list = Json.Read<SharedList>(text.TrimStart('\uFEFF')); }
            catch (Newtonsoft.Json.JsonException) { throw new InvalidValueException("This file can’t be read."); }
            if (list.Format != SharedList.Kind) throw new InvalidValueException("This file isn’t a list from this bot.");
            if (list.TimeoutSeconds != 0 && list.TimeoutSeconds is < 10 or > 86400) list.TimeoutSeconds = 0;
            list.NoteTexts = (list.NoteTexts ?? new()).Where(n => !string.IsNullOrWhiteSpace(n) && !Wording.StartsCommand(n.Trim())).ToList();
            list.Terms ??= new();
            list.Allowed ??= new();
            return list;
        }

        // An imported list starts in Watch, so she can see what it would catch.
        object Confirm(JObject data)
        {
            if (waiting == null || waiting.Id != (string)data["id"]) throw new InvalidValueException("That preview has expired. Choose the file again.");
            SharedList from = waiting.List;
            bool withBroad = (bool?)data["broadIsFine"] ?? false;
            List<Term> terms = waiting.Terms.Where(t => withBroad || lists.WhyBroad(t) == null).ToList();
            WordList list = lists.Create((string)data["name"] ?? from.Name, FilterState.Watch, l =>
            {
                l.Strictness = from.Strictness;
                l.DefaultMatch = from.DefaultMatch;
                l.Exempt = from.Exempt;
                l.Scope = from.Scope;
                l.TimeoutSeconds = from.TimeoutSeconds;
                l.Note = from.Note;
                l.NoteTexts = from.NoteTexts;
            });
            lists.Fill(list, terms);
            waiting = null;
            return new { list.Id, list.Name, Terms = terms.Count };
        }

        object TwitchState(int id) => new { Connected = bot.Twitch.Ready, Sent = Sent.Count(s => s.ListId == id), Job = job };

        void CheckFree()
        {
            if (!bot.Twitch.Ready) throw new InvalidValueException("Connect Twitch in Streamer.bot first.");
            if (job?.Running == true) throw new InvalidValueException("Wait for the last one to finish.");
        }

        object Send(int id)
        {
            CheckFree();
            lists.Get(id);
            List<string> terms = ForTwitch(id);
            if (terms.Count == 0) throw new InvalidValueException("Twitch can’t use any of the phrases in this list.");
            return Begin(new Job { ListId = id, Kind = "send", Total = terms.Count }, terms);
        }

        object Remove(int id)
        {
            CheckFree();
            List<string> terms = Sent.Find(s => s.ListId == id).Select(s => s.Text).ToList();
            if (terms.Count == 0) throw new InvalidValueException("Nothing from this list is on Twitch.");
            return Begin(new Job { ListId = id, Kind = "remove", Total = terms.Count }, terms);
        }

        Job Begin(Job starting, List<string> terms)
        {
            job = starting;
            bot.Loop.Background(() => Cph.TwitchGetBlockedTerms(), found =>
            {
                if (!starting.Running) return;
                if (found == null) { Finish(NoAnswer); return; }
                var there = new HashSet<string>(found, StringComparer.OrdinalIgnoreCase);
                ForgetDeleted(starting.ListId, there);
                bool sending = starting.Kind == "send";
                starting.Left = new Queue<string>(terms.Where(t => there.Contains(t) != sending));
                starting.Done = terms.Count - starting.Left.Count;
                if (sending) starting.AlreadyThere = starting.Done;
                Next(starting);
            }, e => Fail(starting, e));
            return starting;
        }

        // She can also delete terms on Twitch's own page.
        void ForgetDeleted(int listId, HashSet<string> there)
        {
            foreach (SentTerm gone in Sent.Find(s => s.ListId == listId).Where(s => !there.Contains(s.Text)).ToList()) Sent.Delete(gone.Id);
        }

        void Next(Job now)
        {
            if (!now.Running) return;
            if (now.Left.Count == 0) { Finish(null); return; }
            string term = now.Left.Dequeue();
            bool sending = now.Kind == "send";
            bot.Loop.Background(() => sending ? Cph.TwitchAddBlockedTerm(term) : Cph.TwitchRemoveBlockedTerm(term), accepted =>
            {
                now.Done++;
                if (accepted) Accept(now, term, sending);
                else
                {
                    now.Refused++;
                    now.RefusedInARow++;
                }
                if (now.RefusedInARow >= RefusalsInARow)
                {
                    Finish("Twitch stopped accepting changes. Check that it’s connected in Streamer.bot.");
                    return;
                }
                Push();
                bot.Loop.After(Pace, () => Next(now));
            }, e => Fail(now, e));
        }

        void Accept(Job now, string term, bool sending)
        {
            now.Changed++;
            now.RefusedInARow = 0;
            if (sending) Sent.Insert(new SentTerm { ListId = now.ListId, Text = term });
            else Sent.DeleteMany(s => s.ListId == now.ListId && s.Text == term);
        }

        void Fail(Job failed, Exception e)
        {
            bot.Log.Error("Twitch blocked terms failed", e);
            if (failed.Running) Finish("Twitch stopped responding. Try again later.");
        }

        void Finish(string problem)
        {
            if (job == null || !job.Running) return;
            job.Running = false;
            job.Problem = problem;
            Push();
        }

        void Push() => bot.Web.Push("moderationTwitch", job);

        // The new list is off, because Twitch already blocks these.
        object GetFromTwitch()
        {
            CheckFree();
            return bot.Loop.Later(() =>
            {
                List<string> terms = Cph.TwitchGetBlockedTerms()
                    ?? throw new InvalidValueException(NoAnswer);
                return bot.Loop.Ask(() => KeepFromTwitch(terms)).GetAwaiter().GetResult();
            });
        }

        object KeepFromTwitch(List<string> terms)
        {
            if (terms.Count == 0) throw new InvalidValueException("You have no blocked terms on Twitch.");
            AddResult result = lists.Check(terms.Select(PhraseRegex.Make), new WordList { Id = -1 }, true);
            WordList list = lists.Create("From Twitch", FilterState.Off);
            lists.Fill(list, result.Added);
            return new { list.Id, list.Name, Terms = result.Added.Count, result.Refused };
        }
    }
}
