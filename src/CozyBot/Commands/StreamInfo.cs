using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Streamer.bot.Plugin.Interface;

namespace CozyBot
{
    // Title, category, tags and stream type. Null means "leave it" or "didn't change".
    public sealed class InfoParts
    {
        public string Title { get; set; }
        public string Category { get; set; }
        public string CategoryId { get; set; }
        public List<string> Tags { get; set; }
        public string Type { get; set; }

        public bool IsEmpty() => Title == null && Category == null && Tags == null && Type == null;
    }

    public sealed class InfoChange
    {
        public DateTime Utc { get; set; }
        public string By { get; set; }
        public InfoParts Before { get; set; }
        public InfoParts After { get; set; }
        public bool CanUndo { get; set; }
    }

    public sealed class StreamInfo : Module
    {
        const int MaxTitle = 140;
        const int MaxTags = 10;
        const int MaxTagLength = 25;
        const int UndoSteps = 5;
        const int ChangesKept = 50;
        const string NoCategoryId = "0";
        const string Refused = "Twitch didn’t accept that. Check that Twitch is connected in Streamer.bot.";

        List<InfoChange> changes;

        public StreamInfo(Bot bot) : base(bot) { }

        public override void Start()
        {
            changes = Store.GetState<List<InfoChange>>("streamInfoChanges") ?? new List<InfoChange>();

            Router router = Bot.Router;
            router.Add("title", "Editors", "Shows the stream title. Editors can type a new one after it.",
                Roles.Everyone, 15, 30, Title).YouTube = true;
            router.Add("category", "Editors", "Shows the category. Editors can type a new one after it.",
                Roles.Everyone, 15, 30, Category, "game").YouTube = true;
            router.Add("tags", "Editors", "Shows the tags. Editors can type new ones after it.",
                Roles.Everyone, 15, 30, Tags).YouTube = true;
            router.Add("mode", "Editors", "Applies a saved stream setup.", Roles.Editor, 0, 0, Mode);
            router.Add("undo", "Editors", "Puts the stream info back to how it was.", Roles.Editor, 0, 0, UndoFromChat);

            Bot.Web.Get("info", r => State());
            Bot.Web.Post("info", r => SaveFromPanel(r.Data));
            Bot.Web.Post("info/undo", r => UndoFromPanel());
            Bot.Web.Get("info/categories", r =>
            {
                string typed = (r.Query["q"] ?? "").Trim();
                if (typed.Length == 0) return Array.Empty<object>();
                return Bot.Loop.Later(() => Search(typed));
            });
        }

        // Anyone may read. Changes are for Editors and Laggieo, who never wait for the cooldown.
        static bool MayChange(Call call) =>
            call.Message.Platform == Platform.Twitch && call.Message.Is(Roles.Editor | Roles.Streamer);

        static string OrNull(string text) => string.IsNullOrEmpty(text) ? null : text;

        void Title(Call call)
        {
            string title = call.Input;
            if (title.Length == 0 || !MayChange(call))
            {
                if (Bot.Live.Title.Length == 0) call.Reply("refused");
                else call.Reply("streamInfoTitle", "title", Bot.Live.Title);
            }
            else if (title.Length > MaxTitle) call.Reply("streamInfoTitleTooLong", "length", title.Length.ToString());
            else Change(call, new InfoParts { Title = title }, () => call.Reply("streamInfoTitleSet", "title", title));
        }

        void Category(Call call)
        {
            string typed = call.Input;
            if (typed.Length == 0 || !MayChange(call))
            {
                if (Bot.Live.Category.Length == 0) call.Reply("streamInfoCategoryNone");
                else call.Reply("streamInfoCategory", "game", Bot.Live.Category);
                return;
            }
            Bot.Loop.Background(() => Closest(typed), found =>
            {
                if (found == null) call.Reply("streamInfoCategoryUnknown", "input", typed);
                else Change(call, new InfoParts { Category = found.Name, CategoryId = found.Id },
                    () => call.Reply("streamInfoCategorySet", "game", found.Name));
            }, e =>
            {
                Bot.Log.Warn("Category search failed: " + e.Message);
                call.Reply("refused");
            });
        }

        void Tags(Call call)
        {
            string typed = call.Input;
            if (typed.Length == 0 || !MayChange(call))
            {
                if (Bot.Live.Tags.Count == 0) call.Reply("streamInfoTagsNone");
                else call.Reply("streamInfoTags", "tags", string.Join(", ", Bot.Live.Tags));
                return;
            }
            if (typed.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                Change(call, new InfoParts { Tags = new List<string>() }, () => call.Reply("streamInfoTagsCleared"));
                return;
            }
            List<string> tags = CleanTags(typed.Split(typed.Contains(",") ? ',' : ' '));
            if (!AreGoodTags(tags) || tags.Count == 0) call.Reply("streamInfoTagsRefused");
            else Change(call, new InfoParts { Tags = tags }, () => call.Reply("streamInfoTagsSet", "tags", string.Join(", ", tags)));
        }

        static List<string> CleanTags(IEnumerable<string> tags) =>
            tags.Select(t => t.Trim().TrimStart('#')).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        static bool AreGoodTags(List<string> tags) =>
            tags.Count <= MaxTags && tags.All(t => t.Length <= MaxTagLength && t.All(char.IsLetterOrDigit));

        void Mode(Call call)
        {
            StreamSetup setup = FindSetup(call.Input);
            if (setup != null)
            {
                InfoParts wanted = PartsOf(setup);
                if (wanted.Tags != null && !AreGoodTags(wanted.Tags)) call.Reply("streamInfoTagsRefused");
                else Change(call, wanted, () => call.Reply("streamInfoModeSet", "mode", setup.Name));
            }
            else if (Options.Setups.Count > 0) call.Reply("streamInfoModes", "modes", string.Join(", ", Options.Setups.Select(s => s.Name)));
            else call.Reply("streamInfoModesNone");
        }

        StreamSetup FindSetup(string name) => Options.Setups.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        static InfoParts PartsOf(StreamSetup setup)
        {
            List<string> tags = CleanTags(setup.Tags);
            return new InfoParts
            {
                Title = OrNull(setup.Title),
                Category = OrNull(setup.Category),
                Tags = tags.Count == 0 ? null : tags,
                Type = OrNull(setup.Type)
            };
        }

        void UndoFromChat(Call call)
        {
            bool any = StepBack(ok =>
            {
                if (!ok) call.Reply("refused");
                else if (Bot.Live.Category.Length == 0) call.Reply("streamInfoUndoTitle", "title", Bot.Live.Title);
                else call.Reply("streamInfoUndo", "title", Bot.Live.Title, "game", Bot.Live.Category);
            });
            if (!any) call.Reply("streamInfoUndoNone");
        }

        // False when there is nothing to undo.
        bool StepBack(Action<bool> done)
        {
            InfoChange last = changes.LastOrDefault(c => c.CanUndo);
            if (last == null) return false;
            last.CanUndo = false;
            Apply(last.Before, (applied, ok) =>
            {
                last.CanUndo = !ok;
                Save();
                done(ok);
            });
            return true;
        }

        void Change(Call call, InfoParts wanted, Action done) =>
            Change(wanted, call.Message.Name, ok => { if (ok) done(); else call.Reply("refused"); });

        void Change(InfoParts wanted, string by, Action<bool> done)
        {
            if (wanted.Tags == null) { ChangeFrom(Now(), wanted, by, done); return; }
            // Twitch sends no event when tags change in its dashboard, so the bot's copy can be old.
            Bot.Loop.Background(() => Bot.Twitch.ChannelInfo().Tags, tags =>
            {
                InfoParts before = Now();
                before.Tags = tags;
                ChangeFrom(before, wanted, by, done);
            }, e =>
            {
                Bot.Log.Warn("Couldn't read the current tags: " + e.Message);
                ChangeFrom(Now(), wanted, by, done);
            });
        }

        void ChangeFrom(InfoParts before, InfoParts wanted, string by, Action<bool> done) =>
            Apply(wanted, (applied, ok) =>
            {
                Remember(by, before, applied);
                done(ok);
            });

        InfoParts Now() => new()
        {
            Title = Bot.Live.Title, Category = Bot.Live.Category, CategoryId = Bot.Live.CategoryId, Tags = Bot.Live.Tags, Type = Bot.Live.Type
        };

        // done gets the parts Twitch accepted, and whether that was all of them.
        void Apply(InfoParts wanted, Action<InfoParts, bool> done)
        {
            Bot.Loop.Background(() => Send(wanted), applied =>
            {
                Bot.Live.SetInfo(applied.Title ?? Bot.Live.Title, applied.Category ?? Bot.Live.Category,
                    applied.CategoryId ?? Bot.Live.CategoryId, applied.Tags ?? Bot.Live.Tags);
                if (applied.Type != null) Bot.Live.SetType(applied.Type);
                bool all = (wanted.Title == null || applied.Title != null)
                    && (wanted.Category == null || applied.Category != null)
                    && (wanted.Tags == null || applied.Tags != null);
                done(applied, all);
            });
        }

        InfoParts Send(InfoParts wanted)
        {
            var applied = new InfoParts { Type = wanted.Type };
            Attempt("title", wanted.Title != null, () =>
            {
                if (Bot.Cph.SetChannelTitle(wanted.Title)) applied.Title = wanted.Title;
            });
            Attempt("category", wanted.Category != null, () =>
            {
                GameInfo set = SetCategory(wanted.Category, wanted.CategoryId);
                applied.Category = set?.Name;
                applied.CategoryId = set?.Id;
            });
            Attempt("tags", wanted.Tags != null, () =>
            {
                bool set = wanted.Tags.Count == 0 ? Bot.Cph.TwitchClearChannelTags() : Bot.Cph.TwitchSetChannelTags(wanted.Tags);
                if (set) applied.Tags = wanted.Tags;
            });
            return applied;
        }

        // One part failing must not lose track of the parts that did change.
        void Attempt(string what, bool wanted, Action send)
        {
            if (!wanted) return;
            try { send(); }
            catch (Exception e) { Bot.Log.Error("Couldn't change the " + what, e); }
        }

        void Remember(string by, InfoParts before, InfoParts applied)
        {
            var old = new InfoParts();
            var now = new InfoParts();
            // An empty title means Twitch hasn't told the bot the stream info yet, so there is nothing to go back to.
            bool known = before.Title.Length > 0;
            if (applied.Title != null && applied.Title != before.Title) { now.Title = applied.Title; if (known) old.Title = before.Title; }
            if (applied.Category != null && applied.Category != before.Category)
            {
                now.Category = applied.Category;
                now.CategoryId = applied.CategoryId;
                if (known) { old.Category = before.Category; old.CategoryId = before.CategoryId; }
            }
            if (applied.Tags != null && !applied.Tags.SequenceEqual(before.Tags)) { now.Tags = applied.Tags; if (known) old.Tags = before.Tags; }
            // A new category can switch the type too.
            if (Bot.Live.Type != before.Type) { now.Type = Bot.Live.Type; old.Type = before.Type; }
            if (now.IsEmpty()) return;

            changes.Add(new InfoChange { Utc = DateTime.UtcNow, By = by, Before = old, After = now, CanUndo = !old.IsEmpty() });
            if (changes.Count > ChangesKept) changes.RemoveAt(0);
            foreach (InfoChange tooOld in changes.Where(c => c.CanUndo).Reverse().Skip(UndoSteps).ToList()) tooOld.CanUndo = false;
            Save();
        }

        void Save()
        {
            Store.SetState("streamInfoChanges", changes);
            Bot.Web.Push("info", State());
        }

        // Runs off the loop.
        GameInfo Closest(string typed)
        {
            return Search(typed).FirstOrDefault();
        }

        // Twitch's search is loose, so an exact name comes first, then the ones that start the same way.
        List<GameInfo> Search(string typed) =>
            Bot.Twitch.Call("GET", "search/categories?first=20&query=" + Uri.EscapeDataString(typed))["data"]
                .Select(g => new GameInfo { Id = (string)g["id"], Name = (string)g["name"] })
                .OrderByDescending(g => g.Name.Equals(typed, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(g => g.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList();

        // Null when Twitch didn't take it. Setups know only the name, an empty name means no category.
        GameInfo SetCategory(string name, string id)
        {
            if (name.Length == 0) id = NoCategoryId;
            if (string.IsNullOrEmpty(id)) return Bot.Cph.SetChannelGame(name);
            return Bot.Cph.SetChannelGameById(id) ? new GameInfo { Id = name.Length == 0 ? "" : id, Name = name } : null;
        }

        object State() => new
        {
            Bot.Live.Title,
            Bot.Live.Category,
            Bot.Live.CategoryId,
            Bot.Live.Tags,
            Bot.Live.Type,
            LastStreamed = LastStreamed(),
            UndoSteps = changes.Count(c => c.CanUndo)
        };

        // What the latest finished stream ended on.
        PinnedCategory LastStreamed()
        {
            StreamRecord last = Store.Streams.Query().Where(s => s.EndUtc != null).OrderByDescending(s => s.Id).FirstOrDefault();
            Segment end = last?.Segments.LastOrDefault(s => !string.IsNullOrEmpty(s.Category));
            return end == null ? null : new PinnedCategory { Name = end.Category, Id = end.CategoryId ?? "" };
        }

        object SaveFromPanel(JObject data)
        {
            var wanted = data.ToObject<InfoParts>(Json.Serializer);
            wanted.Type = null;
            if (wanted.Title != null)
            {
                wanted.Title = wanted.Title.Trim();
                if (wanted.Title.Length == 0) throw new InvalidValueException("The title can’t be empty.");
            }
            if (wanted.Tags != null) wanted.Tags = CleanTags(wanted.Tags);
            CheckLimits(wanted.Title, wanted.Tags);
            return ReplyWhenDone(done => Change(wanted, PanelName, done));
        }

        internal static void CheckLimits(string title, List<string> tags)
        {
            if (title?.Length > MaxTitle) throw new InvalidValueException($"That title is {title.Length} characters. Twitch allows {MaxTitle}.");
            if (tags != null && !AreGoodTags(tags))
                throw new InvalidValueException($"Tags need letters and numbers only, {MaxTagLength} characters each, {MaxTags} at most.");
        }

        object UndoFromPanel() => ReplyWhenDone(done =>
        {
            if (!StepBack(done)) throw new InvalidValueException("There’s nothing to undo.");
        });

        string PanelName => Bot.Twitch.Broadcaster?.Name ?? "Panel";

        Task<object> ReplyWhenDone(Action<Action<bool>> start)
        {
            var reply = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            start(ok =>
            {
                // The server writes a late answer on another thread, so it gets a copy.
                if (ok) reply.SetResult(JToken.FromObject(State(), Json.Serializer));
                else reply.SetException(new InvalidValueException(Refused));
            });
            return reply.Task;
        }
    }
}
