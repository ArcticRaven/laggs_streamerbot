using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // One filter or list as it applies right now.
    sealed class Rule
    {
        // links repeats caps symbols emotes list
        public string Filter;
        public FilterOptions Options;
        public HashSet<string> People;
        public string NoteKey;
        public WordList List;
        public string Label => List?.Name ?? Filter;
    }

    sealed class Caught
    {
        public Rule Rule;
        public Term Term;
        // What was found: the word around a term, or the site of a link.
        public string Word;
    }

    // One message on its way through the checks.
    sealed class Judged
    {
        public ChatMessage Message;
        public bool Live;
        public bool FirstTimer;
        public TextForms Forms;
        // The test box: permits aren't used up and nothing is remembered.
        public bool IsTest;
    }

    // Reads every chat message before anything else does.
    public sealed class Moderator : Module
    {
        static readonly TimeSpan PauseLength = TimeSpan.FromMinutes(10);
        static readonly TimeSpan NoteGap = TimeSpan.FromMinutes(2);
        // Live treats a stream that is back within this time as the same one.
        static readonly TimeSpan ShortDrop = TimeSpan.FromMinutes(10);
        static readonly TimeSpan OffenderWindow = TimeSpan.FromMinutes(10);
        const int NotesPerMinute = 3;
        const int OffenderCount = 3;
        const int MostNames = 5000;
        const int MostRepeaters = 500;

        readonly Dictionary<string, DateTime> permits = new();
        readonly Dictionary<string, DateTime> noted = new();
        readonly Queue<DateTime> notesSent = new();
        readonly Dictionary<string, Queue<DateTime>> offences = new();
        readonly Dictionary<string, Queue<(string Text, DateTime Utc)>> recent = new();
        readonly HashSet<string> newcomers = new();
        readonly Dictionary<string, bool> namesInChat = new();
        Rule links, repeats, caps, symbols, emotes;

        public Moderator(Bot bot) : base(bot) { }

        internal WordLists Lists { get; private set; }
        internal ManualRemovals Manual { get; private set; }
        internal DateTime? PausedUntilUtc { get; private set; }
        internal bool Paused => PausedUntilUtc > DateTime.UtcNow;

        public override void Start()
        {
            Store.ModLog.EnsureIndex(m => m.Utc);
            Lists = new WordLists(Bot);
            Lists.Load();
            Manual = new ManualRemovals(Bot);
            ReadFilters();
            Bot.Settings.Watch("moderation", ReadFilters);
            Bot.Started += ReadFilters;
            Bot.Live.Ended += () => Bot.Loop.After(ShortDrop, () => { if (!Bot.Live.IsLive) newcomers.Clear(); });
            Bot.Judge = Judge;
            Bot.Router.Add("permit", "Mods", "Lets someone post one link.", Roles.Mod, 0, 0, Permit);
            Bot.Router.Add("phrase", "Mods", "Bans or allows a phrase. Use !phrase ban \"text\" or !phrase allow \"text\".", Roles.Mod, 0, 0, new PhraseCommand(this).Run);
            new ModerationPanel(Bot, this).Start();
            new ListSharing(Bot, Lists).Start();
        }

        void ReadFilters()
        {
            ModerationOptions o = Options.Moderation;
            links = MakeRule("links", o.Links, "moderationLink");
            repeats = MakeRule("repeats", o.Repeats, "moderationRepeats");
            caps = MakeRule("caps", o.Caps, "moderationCaps");
            symbols = MakeRule("symbols", o.Symbols, "moderationSymbols");
            emotes = MakeRule("emotes", o.Emotes, "moderationEmotes");
        }

        static Rule MakeRule(string filter, FilterOptions options, string noteKey) => new()
        {
            Filter = filter,
            Options = options,
            NoteKey = noteKey,
            People = new HashSet<string>(options.ExemptPeople.Select(Viewers.CleanLogin))
        };

        void Permit(Call call)
        {
            string typed = call.Words.FirstOrDefault() ?? "";
            PersonFinder.Find(Bot, call, typed, (key, _, name) =>
            {
                int seconds = Options.Moderation.Links.PermitSeconds;
                permits[key] = DateTime.UtcNow.AddSeconds(seconds);
                call.Reply("moderationPermit", "target", name, "time", Words.Span(TimeSpan.FromSeconds(seconds)));
            });
        }

        bool Judge(ChatMessage message)
        {
            if (IsAlwaysExempt(message.Roles)) return false;
            Judged judged = Read(message);
            Caught caught = Check(judged);
            if (caught == null) return false;

            bool remove = caught.Rule.Options.State == FilterState.Delete && !Paused && message.Platform == Platform.Twitch;
            if (caught.Term != null) Lists.CountHit(caught.Term);
            if (remove) Remove(message, caught);
            else
            {
                Write(message, caught, "watched");
                if (message.Platform == Platform.YouTube) TellHer(message, caught);
            }
            return remove;
        }

        // Twitch lets nobody delete messages from the broadcaster or a mod.
        internal static bool IsAlwaysExempt(Roles roles) => (roles & (Roles.Streamer | Roles.Mod)) != 0;

        Judged Read(ChatMessage message)
        {
            string key = message.ViewerKey;
            Remember(message.Login);
            Remember(message.Name);
            // YouTube doesn't say when someone is new, so there it is anyone the bot has not heard before.
            if (message.IsFirstEver || message.Platform == Platform.YouTube && Bot.Viewers.Find(key)?.FirstChatUtc == null) newcomers.Add(key);
            return new Judged
            {
                Message = message,
                Live = Bot.Live.IsLive,
                FirstTimer = newcomers.Contains(key),
                Forms = new TextForms(Strip(message))
            };
        }

        internal Judged ReadTest(ChatMessage message, bool live, bool firstTimer) => new()
        {
            Message = message, Live = live, FirstTimer = firstTimer, IsTest = true, Forms = new TextForms(Strip(message))
        };

        void Remember(string name)
        {
            if (namesInChat.Count >= MostNames) namesInChat.Clear();
            namesInChat[name.ToLowerInvariant()] = true;
        }

        // Someone could hide a slur behind an @, so only names the bot has seen are taken out.
        // Each name is looked up once.
        bool IsSomeone(string name)
        {
            name = name.ToLowerInvariant();
            if (namesInChat.TryGetValue(name, out bool known)) return known;
            known = name == Bot.Twitch.Broadcaster?.Login || name == Bot.Twitch.BotAccount?.Login || Bot.Viewers.FindByLogin(name) != null;
            if (namesInChat.Count >= MostNames) namesInChat.Clear();
            return namesInChat[name] = known;
        }

        // The message without emote names and mentions, so neither can trigger a list.
        string Strip(ChatMessage message)
        {
            string text = message.Text;
            if (message.Emotes.Count == 0 && text.IndexOf('@') < 0) return text;
            var kept = new StringBuilder(text.Length);
            foreach (string word in text.Split(' '))
            {
                if (message.Emotes.Contains(word)) continue;
                kept.Append(word.Length > 1 && word[0] == '@' ? WithoutMention(word) : word).Append(' ');
            }
            return kept.ToString();
        }

        string WithoutMention(string word)
        {
            int end = 1;
            while (end < word.Length && (char.IsLetterOrDigit(word[end]) || word[end] == '_')) end++;
            return IsSomeone(word.Substring(1, end - 1)) ? word.Substring(end) : word;
        }

        // The first thing that deletes this message, or else the first that only watches, or null.
        internal Caught Check(Judged judged)
        {
            Caught watched = null;
            foreach (Caught caught in Catches(judged))
            {
                if (caught.Rule.Options.State == FilterState.Delete) return caught;
                watched ??= caught;
            }
            return watched;
        }

        IEnumerable<Caught> Catches(Judged judged)
        {
            foreach (ReadyList ready in Lists.Ready)
                if (Applies(ready.List, ready.People, judged) && CheckList(ready, judged.Forms) is Caught caught) yield return caught;
            if (Applies(links, judged) && FindLink(judged) is string site) yield return new Caught { Rule = links, Word = site };
            if (Applies(repeats, judged) && IsRepeat(judged)) yield return new Caught { Rule = repeats };
            if (Applies(caps, judged) && IsShouting(judged.Forms.Text)) yield return new Caught { Rule = caps };
            if (Applies(symbols, judged) && IsSymbols(judged.Forms.Text)) yield return new Caught { Rule = symbols };
            if (Applies(emotes, judged) && judged.Message.Emotes.Count > Options.Moderation.Emotes.Max) yield return new Caught { Rule = emotes };
        }

        static Caught CheckList(ReadyList ready, TextForms forms)
        {
            if (ready.Find(forms) is not WordHit hit) return null;
            return new Caught
            {
                Rule = new Rule { Filter = "list", Options = ready.List, List = ready.List, NoteKey = ready.List.NoteKey },
                Term = hit.Term,
                Word = WordAround(forms.Text, hit.Start, hit.End)
            };
        }

        internal Caught CheckList(ChatMessage message, int listId) =>
            CheckList(Lists.Ready.First(r => r.List.Id == listId), new TextForms(Strip(message)));

        internal bool IsHate(string text) => Lists.Ready.Any(r => r.List.IsHate && r.Find(new TextForms(text)) != null);
        internal bool IsOnAnyList(string text) => Lists.Ready.Any(r => r.List.State != FilterState.Off && r.Find(new TextForms(text)) != null);

        static bool Applies(Rule rule, Judged judged) => Applies(rule.Options, rule.People, judged);

        static bool Applies(FilterOptions options, HashSet<string> people, Judged judged)
        {
            if (options.State == FilterState.Off || judged.Message.Is(options.Exempt)) return false;
            if (options.Scope == FilterScope.Live && !judged.Live || options.Scope == FilterScope.FirstTimers && !judged.FirstTimer) return false;
            return people.Count == 0 || !people.Contains(Viewers.CleanLogin(judged.Message.Login));
        }

        static string WordAround(string text, int start, int end)
        {
            while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;
            while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
            return text.Substring(start, end - start).Trim('.', ',', '!', '?', '"', '\'', '(', ')', ':', ';');
        }

        string FindLink(Judged judged)
        {
            HashSet<string> allowed = null;
            foreach (string site in LinkFinder.SitesIn(judged.Forms.Text))
            {
                allowed ??= AllowedSites();
                if (allowed.Contains(site)) continue;
                return HasPermit(judged) ? null : site;
            }
            return null;
        }

        // Read only when a message has a link, so her newest commands always count.
        HashSet<string> AllowedSites()
        {
            var sites = new HashSet<string>(Options.Moderation.Links.AllowedSites.Select(LinkFinder.HostOf));
            foreach (string text in Bot.Hooks.CustomTexts()) sites.UnionWith(LinkFinder.SitesIn(text));
            return sites;
        }

        bool HasPermit(Judged judged)
        {
            string key = judged.Message.ViewerKey;
            if (!permits.TryGetValue(key, out DateTime until)) return false;
            if (!judged.IsTest) permits.Remove(key);
            return until > DateTime.UtcNow;
        }

        bool IsRepeat(Judged judged)
        {
            if (judged.IsTest) return false;
            RepeatFilterOptions options = Options.Moderation.Repeats;
            DateTime now = DateTime.UtcNow, oldest = now.AddSeconds(-options.Seconds);
            if (recent.Count >= MostRepeaters)
                foreach (string quiet in recent.Where(r => r.Value.Last().Utc < oldest).Select(r => r.Key).ToList()) recent.Remove(quiet);

            string key = judged.Message.ViewerKey, text = TextForm.Fold(judged.Message.Text).ToString();
            if (!recent.TryGetValue(key, out Queue<(string Text, DateTime Utc)> said)) recent[key] = said = new();
            while (said.Count > 0 && (said.Peek().Utc < oldest || said.Count >= 40)) said.Dequeue();
            said.Enqueue((text, now));
            return said.Count(s => s.Text == text) >= options.Times;
        }

        bool IsShouting(string text)
        {
            CapsFilterOptions options = Options.Moderation.Caps;
            int letters = 0, capitals = 0;
            foreach (char c in text)
            {
                if (!char.IsLetter(c)) continue;
                letters++;
                if (char.IsUpper(c)) capitals++;
            }
            return letters >= options.MinLetters && capitals * 100 >= options.Percent * letters;
        }

        bool IsSymbols(string text)
        {
            SymbolFilterOptions options = Options.Moderation.Symbols;
            int all = 0, odd = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i])) continue;
                all++;
                if (!char.IsLetterOrDigit(text, i)) odd++;
                if (char.IsSurrogatePair(text, i)) i++;
            }
            return all >= options.MinLength && odd * 100 >= options.Percent * all;
        }

        // The deletion runs in the background. The log says what really happened.
        void Remove(ChatMessage message, Caught caught)
        {
            Manual.Expect(message.Id);
            int seconds = caught.Rule.Options.TimeoutSeconds;
            string id = message.Id, login = message.Login, reason = "Filter: " + caught.Rule.Label;
            bool hasBot = Bot.Twitch.BotAccount != null;
            Bot.Loop.Background(() =>
            {
                bool deleted = hasBot && Bot.Cph.TwitchDeleteChatMessage(id, true) || Bot.Cph.TwitchDeleteChatMessage(id, false);
                bool timedOut = seconds > 0 && (hasBot && Bot.Cph.TwitchTimeoutUser(login, seconds, reason, true)
                    || Bot.Cph.TwitchTimeoutUser(login, seconds, reason, false));
                return (deleted, timedOut);
            }, done => Removed(message, caught, done.deleted, done.timedOut), e =>
            {
                Bot.Log.Error("Couldn't delete a message", e);
                Removed(message, caught, false, false);
            });
        }

        void Removed(ChatMessage message, Caught caught, bool deleted, bool timedOut)
        {
            bool timeoutRefused = caught.Rule.Options.TimeoutSeconds > 0 && !timedOut;
            Bot.SetNotice("moderation", (deleted || timedOut) && !timeoutRefused ? null
                : deleted ? "The timeout didn’t go through. Make sure the bot’s account is a mod."
                : "The bot couldn’t delete a message. Make sure its account is a mod.");
            // A timeout removes everything the person said.
            Write(message, caught, timedOut ? "timeout" : deleted ? "deleted" : "refused");
            if (!deleted && !timedOut) return;

            Viewer viewer = Bot.Viewers.Find(message.ViewerKey) ?? Bot.Viewers.See(message.ViewerKey, message.Login, message.Name);
            viewer.Removed++;
            Bot.Viewers.Changed(viewer);
            SendNote(message, caught, viewer);
            CountOffence(message);
        }

        void Write(ChatMessage message, Caught caught, string action)
        {
            var row = new ModEntry
            {
                Utc = DateTime.UtcNow,
                StreamId = Bot.Live.StreamId,
                Viewer = message.ViewerKey,
                Login = message.Login,
                Filter = caught.Rule.Filter,
                ListId = caught.Rule.List?.Id ?? 0,
                Term = caught.Term?.Label ?? caught.Word,
                Action = action,
                Text = Options.Moderation.KeepText ? message.Text : null
            };
            Store.ModLog.Insert(row);
            Bot.Web.Push("moderationLog", ModerationPanel.Row(row, caught.Rule.Label));
        }

        void SendNote(ChatMessage message, Caught caught, Viewer viewer)
        {
            WordList list = caught.Rule.List;
            if (!caught.Rule.Options.Note || list?.IsHate == true || !TakeNote(message.ViewerKey)) return;
            string[] values = Words.About(viewer, "user", message.Name);
            if (list == null || list.NoteTexts.Count == 0) Chat.Say(caught.Rule.NoteKey, Voice.Automatic, values);
            else if (Bot.Wording.PickFrom("list-" + list.Id, list.NoteTexts, values) is string text) Chat.Send(Platform.Twitch, text, Voice.Automatic);
        }

        // One note per person every 2 minutes, three a minute in all.
        bool TakeNote(string key)
        {
            DateTime now = DateTime.UtcNow;
            foreach (string old in noted.Where(n => n.Value < now - NoteGap).Select(n => n.Key).ToList()) noted.Remove(old);
            while (notesSent.Count > 0 && notesSent.Peek() < now.AddMinutes(-1)) notesSent.Dequeue();
            if (noted.ContainsKey(key) || notesSent.Count >= NotesPerMinute) return false;
            noted[key] = now;
            notesSent.Enqueue(now);
            return true;
        }

        void TellHer(ChatMessage message, Caught caught)
        {
            if (TakeNote(message.ViewerKey)) Bot.Popups.NudgeWith("moderationYouTube", "user", message.Name, "filter", caught.Rule.Label);
        }

        void CountOffence(ChatMessage message)
        {
            DateTime now = DateTime.UtcNow, oldest = now - OffenderWindow;
            foreach (string old in offences.Where(o => o.Value.Last() < oldest).Select(o => o.Key).ToList()) offences.Remove(old);
            if (!offences.TryGetValue(message.ViewerKey, out Queue<DateTime> times)) offences[message.ViewerKey] = times = new();
            while (times.Count > 0 && times.Peek() < oldest) times.Dequeue();
            times.Enqueue(now);
            if (times.Count < OffenderCount) return;
            int count = times.Count;
            offences.Remove(message.ViewerKey);
            if (Options.Nudges.RepeatOffender)
                Bot.Popups.NudgeWith("moderationRepeatOffender", "user", message.Name, "count", count.ToString(CultureInfo.InvariantCulture));
        }

        internal void Pause(bool on)
        {
            PausedUntilUtc = on ? DateTime.UtcNow + PauseLength : null;
            if (on) Bot.Loop.At(PausedUntilUtc.Value, () => { if (!Paused) Bot.Web.Push("moderation", null); });
            Bot.Web.Push("moderation", null);
        }
    }

    // Messages her mods, AutoMod or Twitch's blocked terms took away, as numbers only.
    sealed class ManualRemovals
    {
        const int MostExpected = 200;

        public sealed class Counts
        {
            public string Date;
            public int StreamId;
            public int DeletedToday;
            public int HeldToday;
            public int DeletedThisStream;
            public int HeldThisStream;
        }

        readonly Bot bot;
        readonly Queue<string> order = new();
        readonly HashSet<string> ours = new();
        Counts counts;

        public ManualRemovals(Bot bot)
        {
            this.bot = bot;
            counts = bot.Store.GetState<Counts>("modRemovals") ?? new Counts();
            bot.On(EventType.TwitchChatMessageDeleted, e =>
            {
                if (e.IsTest || ours.Contains(e.Text("targetMessageId"))) return;
                Counts now = Current();
                now.DeletedToday++;
                now.DeletedThisStream++;
                bot.Store.SetState("modRemovals", now);
            });
            bot.On(EventType.TwitchAutoModMessageHeld, e =>
            {
                if (e.IsTest) return;
                Counts now = Current();
                now.HeldToday++;
                now.HeldThisStream++;
                bot.Store.SetState("modRemovals", now);
            });
        }

        // The bot is about to delete this one itself.
        public void Expect(string messageId)
        {
            if (ours.Add(messageId)) order.Enqueue(messageId);
            if (order.Count > MostExpected) ours.Remove(order.Dequeue());
        }

        public Counts Current()
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (counts.Date != today) { counts.Date = today; counts.DeletedToday = counts.HeldToday = 0; }
            // A dropped stream can come back under the same number.
            int stream = bot.Live.StreamId;
            if (stream != 0 && counts.StreamId != stream) { counts.StreamId = stream; counts.DeletedThisStream = counts.HeldThisStream = 0; }
            return counts;
        }
    }
}
