using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LiteDB;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // The People page: viewers, her mods, Editors, who may end the stream, ignored accounts.
    public sealed class PeopleList : Module
    {
        const int MaxPage = 200;
        const int StreamsShown = 50;
        const int SupportShown = 200;
        static readonly HashSet<string> SupportKinds = new()
        {
            "follow", "sub", "resub", "gift", "giftbomb", "cheer", "raid_in", "member", "superchat"
        };

        readonly Attendees attendees;
        readonly History history;

        public PeopleList(Bot bot, Attendees attendees, History history) : base(bot)
        {
            this.attendees = attendees;
            this.history = history;
        }

        public override void Start()
        {
            Bot.Web.Get("people", Search);
            Bot.Web.Get("people/one", r => One(Known(r.Query["key"])));
            Bot.Web.Get("people/export", r => Export());
            Bot.Web.Get("people/lists", r => Lists());
            Bot.Web.Get("people/mods", r => Bot.Loop.Later(Mods));
            Bot.Web.Post("people/switch", r => Switch(Known((string)r.Data["key"]), (string)r.Data["name"], (bool)r.Data["on"]));
            Bot.Web.Post("people/remove", Remove);
            Bot.Web.Post("people/ignored", r => SetIgnored((string)r.Data["login"], (bool)r.Data["on"]));
            Bot.Web.Post("people/editors", r => SetListed(r, Bot.People.SetEditor));
            Bot.Web.Post("people/enders", r => SetListed(r, Bot.People.SetEnder));
            Bot.Web.Post("people/mods", SetMod);
        }

        Viewer Known(string key) =>
            (key == null ? null : Bot.Viewers.Find(key)) ?? throw new InvalidValueException("That person isn't in the list any more.");

        object Search(Request request)
        {
            int size = Math.Min(MaxPage, Math.Max(1, Number(request.Query["size"], 50)));
            int page = Math.Max(1, Number(request.Query["page"], 1));
            string search = Viewers.CleanLogin(request.Query["search"]);
            Bot.Viewers.Save();
            List<object> hidden = OnlyOnRecord(search);
            int total = Matching(search).Count();
            return new
            {
                total = total + hidden.Count,
                page,
                pages = Math.Max(1, (total + size - 1) / size),
                viewers = Matching(search).OrderByDescending(v => v.LastSeenUtc).Skip((page - 1) * size).Limit(size).ToList()
                    .Select(v => Row(v, v.Name))
                    .Concat(page == 1 ? hidden : new List<object>()).ToList()
            };
        }

        static int Number(string text, int fallback) => int.TryParse(text, out int number) ? number : fallback;

        // People who opted out have no name to show, and those she opted back in have none until they are seen again.
        ILiteQueryable<Viewer> Matching(string search)
        {
            ILiteQueryable<Viewer> viewers = Store.Viewers.Query().Where(v => v.OptOut == false && v.Name != null);
            return search.Length == 0 ? viewers : viewers.Where(v => v.Login.Contains(search) || v.Name.Contains(search));
        }

        // Someone who asked to be forgotten can still have a mod record, which keeps the login. Only the full login finds them.
        List<object> OnlyOnRecord(string login)
        {
            if (login.Length == 0) return new List<object>();
            return Store.ModNotes.Find(n => n.Login == login).Select(n => n.Viewer)
                .Concat(Store.ModLog.Find(m => m.Login == login).Select(m => m.Viewer))
                .Distinct().Select(Bot.Viewers.Find).Where(v => v != null && (v.OptOut || v.Name == null))
                .Select(v => Row(v, login)).ToList();
        }

        object Row(Viewer v, string name) => new
        {
            v.Key, name, v.Login, v.Platform, v.FirstSeenUtc, v.LastSeenUtc, v.Streams, v.Minutes, v.Messages, v.Roles,
            regular = Bot.People.IsRegular(v)
        };

        object One(Viewer v)
        {
            attendees.Save();
            string key = v.Key;
            return new
            {
                person = new
                {
                    v.Key, v.Name, v.Login, v.Platform, v.Roles, regular = Bot.People.IsRegular(v),
                    v.FirstSeenUtc, v.FirstChatUtc, v.LastSeenUtc, v.FollowedUtc,
                    v.Streams, v.Minutes, v.Messages, v.FocusSessions, v.RaidsBrought, v.Streak, v.LongestStreak,
                    v.Bits, v.GiftsGiven, v.SubMonths,
                    v.NoWelcome, v.Excluded, v.OptOut, v.OptOutUtc,
                    v.Removed, v.Timeouts, v.Warnings, v.Bans,
                    editor = Bot.People.Editors.ContainsKey(key), ender = Bot.People.Enders.ContainsKey(key)
                },
                // The page reads a gift's detail as who got it, and the row has the tier there.
                support = Store.Events.Find(e => e.Viewer == key).Where(e => SupportKinds.Contains(e.Kind))
                    .OrderByDescending(e => e.Utc).Take(SupportShown)
                    .Select(e => new { e.Utc, e.StreamId, e.Kind, e.Amount, Detail = e.Kind == "gift" ? null : e.Detail }).ToList(),
                streams = Store.Attendance.Find(a => a.Viewer == key).OrderByDescending(a => a.StreamId).Take(StreamsShown).Select(Visit).ToList()
            };
        }

        object Visit(Attendance a)
        {
            StreamRecord stream = Store.Streams.FindById(a.StreamId);
            return new
            {
                a.StreamId, stream?.LocalDate, stream?.Type, a.FirstMinute, a.LastMinute, a.Minutes, a.Messages, a.Focus,
                a.FirstEver, a.AfterRaid, a.Followed, a.Bits, a.GiftsGiven, a.Sub, a.Emotes
            };
        }

        object Switch(Viewer viewer, string name, bool on)
        {
            switch (name)
            {
                case "noWelcome":
                    viewer.NoWelcome = on;
                    break;
                case "excluded":
                    viewer.Excluded = on;
                    if (on) attendees.Remove(viewer.Key);
                    break;
                case "optOut":
                    if (on && !viewer.OptOut) history.Forget(viewer.Key);
                    if (!on && viewer.OptOut) history.Remember(viewer);
                    break;
                default:
                    throw new InvalidValueException("There is no switch called " + name);
            }
            viewer = Bot.Viewers.Find(viewer.Key);
            Bot.Viewers.Changed(viewer);
            Changed();
            return One(viewer);
        }

        object Remove(Request request)
        {
            if ((string)request.Data["confirm"] != "REMOVE") throw new InvalidValueException("Type REMOVE to confirm.");
            Viewer viewer = Known((string)request.Data["key"]);
            history.Remove(viewer.Key, (bool)request.Data["modRecord"]);
            Changed();
            return new { removed = true };
        }

        void Changed() => Bot.Web.Push("people", null);

        object Export()
        {
            Bot.Viewers.Save();
            var text = new StringBuilder("Name,Login,Platform,First seen,Last seen,Streams,Minutes,Messages,Following since\r\n");
            foreach (Viewer v in Matching("").OrderByDescending(v => v.LastSeenUtc).ToEnumerable())
                text.Append(string.Join(",", Exports.Cell(v.Name), Exports.Cell(v.Login), v.Platform, Day(v.FirstSeenUtc), Day(v.LastSeenUtc),
                    v.Streams, v.Minutes, v.Messages, Day(v.FollowedUtc))).Append("\r\n");
            byte[] mark = Encoding.UTF8.GetPreamble(), body = Encoding.UTF8.GetBytes(text.ToString());
            return new FileReply { Name = $"viewers-{DateTime.Now:yyyyMMdd-HHmmss}.csv", Bytes = mark.Concat(body).ToArray() };
        }

        static string Day(DateTime? utc) => utc?.ToLocalTime().ToString("yyyy-MM-dd") ?? "";

        object Lists() => new
        {
            editors = Listed(Bot.People.Editors),
            enders = Listed(Bot.People.Enders),
            ignored = Bot.People.Ignored.OrderBy(l => l).ToList()
        };

        static object Listed(IReadOnlyDictionary<string, string> people) =>
            people.OrderBy(p => p.Value).Select(p => new { key = p.Key, name = p.Value }).ToList();

        object SetIgnored(string login, bool on)
        {
            login = Viewers.CleanLogin(login);
            if (login.Length == 0) throw new InvalidValueException("Type a name first.");
            if (Bot.People.SetIgnored(login, on))
            {
                Bot.Undo.Push("ignored accounts", () => { Bot.People.SetIgnored(login, !on); Changed(); });
                if (on && Bot.Viewers.FindByLogin(login) is Viewer viewer) attendees.Remove(viewer.Key);
                Changed();
            }
            return Lists();
        }

        // Adds by name, removes by key. The name is checked with Twitch each time, because names change hands.
        object SetListed(Request request, Func<string, string, bool, bool> set)
        {
            if (!(bool)request.Data["on"])
            {
                Set(set, (string)request.Data["key"], (string)request.Data["name"], false);
                return Lists();
            }
            return FindThen((string)request.Data["name"], person =>
                Bot.Loop.Ask(() =>
                {
                    Set(set, Viewer.KeyFor(Platform.Twitch, person.Id), person.Name, true);
                    return Lists();
                }).GetAwaiter().GetResult());
        }

        void Set(Func<string, string, bool, bool> set, string key, string name, bool on)
        {
            if (set(key, name, on)) Bot.Undo.Push("people", () => set(key, name, !on));
        }

        // then runs off the loop thread.
        Task<object> FindThen(string name, Func<Person, object> then)
        {
            if (!Bot.Twitch.Ready) throw new InvalidValueException("Connect Twitch in Streamer.bot first.");
            return Bot.Loop.Later(() => then(Bot.Twitch.FindPerson(name)
                ?? throw new InvalidValueException("Twitch has no account called " + name + ".")));
        }

        object Mods()
        {
            if (!Bot.Twitch.Ready) return new { connected = false, mods = new List<object>() };
            var mods = Bot.Cph.TwitchGetMods() ?? new();
            return new
            {
                connected = true,
                mods = mods.Where(m => m.UserId != Bot.Twitch.Broadcaster.Id).OrderBy(m => m.UserLogin).Select(m => (object)new { id = m.UserId, login = m.UserLogin, name = m.UserName }).ToList()
            };
        }

        object SetMod(Request request)
        {
            bool on = (bool)request.Data["on"];
            return FindThen((string)request.Data["name"], person =>
            {
                bool done = on ? Bot.Cph.TwitchAddModerator(person.Login) : Bot.Cph.TwitchRemoveModerator(person.Login);
                if (!done) throw new InvalidValueException("Twitch didn't accept that. They may be a VIP, banned, or already set that way.");
                return Mods();
            });
        }
    }
}
