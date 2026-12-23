using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LiteDB;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // The Moderation page: lists, terms, test box and log.
    sealed class ModerationPanel
    {
        const int PageSize = 50;
        const int NoisyAt = 3;

        readonly Bot bot;
        readonly Moderator moderator;

        public ModerationPanel(Bot bot, Moderator moderator)
        {
            this.bot = bot;
            this.moderator = moderator;
        }

        WordLists Lists => moderator.Lists;

        public void Start()
        {
            bot.Web.Get("moderation", r => State());
            bot.Web.Post("moderation/pause", r => { moderator.Pause((bool?)r.Data["on"] ?? true); return State(); });

            bot.Web.Get("moderation/list", r => Details(Id(r.Query["id"])));
            bot.Web.Post("moderation/list/add", r => Details(Lists.Create((string)r.Data["name"], FilterState.Delete).Id));
            bot.Web.Post("moderation/list/copy", r => Details(Lists.Duplicate(Id(r.Data)).Id));
            bot.Web.Post("moderation/list/save", r =>
            {
                JObject data = r.Data;
                Lists.Edit(Id(data), data);
                return Details(Id(data));
            });
            bot.Web.Post("moderation/list/reset", r => { int id = Id(r.Data); Lists.Reset(id); return Details(id); });
            bot.Web.Post("moderation/list/delete", r => { Lists.Delete(Id(r.Data)); return State(); });
            bot.Web.Post("moderation/order", r => { Lists.SetOrder(Ints(r.Data["ids"])); return State(); });

            bot.Web.Post("moderation/terms/add", r => AddTerms(r.Data));
            bot.Web.Post("moderation/terms/save", r => SaveTerm(r.Data));
            bot.Web.Post("moderation/terms/delete", r =>
            {
                JObject data = r.Data;
                int listId = Id(data);
                Lists.DeleteTerms(listId, new HashSet<int>(Ints(data["terms"])));
                return Details(listId);
            });

            bot.Web.Post("moderation/test", r => Test(r.Data));
            bot.Web.Get("moderation/log", ReadLog);
            bot.Web.Post("moderation/fine", r => MarkFine(Id(r.Data)));
            bot.Web.Post("moderation/fine/fix", r => Fix(r.Data));
        }

        static int Id(string text) => int.TryParse(text, out int id) ? id : throw new InvalidValueException("The number of the list is missing.");
        static int Id(JObject data) => (int?)data["id"] ?? throw new InvalidValueException("The number of the list is missing.");
        static List<int> Ints(JToken values) => values?.ToObject<List<int>>() ?? new List<int>();

        object State()
        {
            DateTime now = DateTime.UtcNow, today = DateTime.Today.ToUniversalTime(), month = now.AddDays(-30);
            DateTime since = bot.Live.Stream != null && bot.Live.Stream.StartUtc < month ? bot.Live.Stream.StartUtc : month;
            List<ModEntry> rows = bot.Store.ModLog.Find(m => m.Utc >= since).Where(m => !m.Fine).ToList();
            int stream = bot.Live.StreamId;
            Dictionary<int, int> hits = rows.Where(m => m.ListId != 0 && m.Utc >= month).GroupBy(m => m.ListId).ToDictionary(g => g.Key, g => g.Count());
            ManualRemovals.Counts manual = moderator.Manual.Current();
            return new
            {
                moderator.PausedUntilUtc,
                Counts = rows.GroupBy(m => (m.Filter, m.ListId)).Select(g => new
                {
                    g.Key.Filter,
                    g.Key.ListId,
                    Name = LabelOf(g.Key.Filter, g.Key.ListId),
                    Today = g.Count(m => m.Utc >= today),
                    ThisStream = stream == 0 ? 0 : g.Count(m => m.StreamId == stream)
                }).Where(c => c.Today + c.ThisStream > 0),
                ByHand = new { Today = manual.DeletedToday, ThisStream = stream == 0 ? 0 : manual.DeletedThisStream },
                HeldByTwitch = new { Today = manual.HeldToday, ThisStream = stream == 0 ? 0 : manual.HeldThisStream },
                Lists = Lists.All.Select(l =>
                {
                    List<Term> terms = Lists.TermsOf(l.Id);
                    return new
                    {
                        l.Id, l.Name, l.BuiltIn, l.State, l.Strictness, l.Scope, l.Hidden, l.Edited,
                        Terms = terms.Count(t => !t.Allow),
                        Allowed = terms.Count(t => t.Allow),
                        Hits = hits.TryGetValue(l.Id, out int count) ? count : 0,
                        Noisy = terms.Where(t => t.Fine >= NoisyAt).Select(t => new { t.Id, Text = t.Label, t.Fine })
                    };
                }),
                AllowedEverywhere = Lists.TermsOf(0).Select(t => new { t.Id, t.Text })
            };
        }

        string LabelOf(string filter, int listId) =>
            filter != "list" ? filter : Lists.All.FirstOrDefault(l => l.Id == listId)?.Name ?? "a deleted list";

        object Details(int id)
        {
            WordList list = Lists.Get(id);
            List<Term> terms = Lists.TermsOf(id);
            return new
            {
                List = list,
                Terms = terms.Where(t => !t.Allow).Select(t => new
                {
                    t.Id, Text = t.Label, Catches = t.Match == TermMatch.Pattern && (t.Phrase == null || t.Words != null) ? PatternWords.Read(t.Text) : null, t.Match, t.Note, t.Hits, t.Fine, t.Off, t.AddedUtc,
                    Noisy = t.Fine >= NoisyAt,
                    BotOnly = !t.ForTwitch().Any()
                }),
                Allowed = terms.Where(t => t.Allow).Select(t => new { t.Id, t.Text })
            };
        }

        object AddTerms(JObject data)
        {
            int id = Id(data);
            var match = data["match"]?.ToObject<TermMatch>(Json.Serializer) ?? Lists.Get(id).DefaultMatch;
            bool allow = (bool?)data["allow"] ?? id == 0;
            if (id == 0 && !allow) throw new InvalidValueException("Only allowed phrases can count for every list.");
            string text = (string)data["text"] ?? "";
            // A pattern or a single phrase may contain commas.
            List<string> pieces = (bool?)data["single"] == true ? new List<string> { text } : WordLists.Split(text);
            IEnumerable<Term> wanted = pieces.Select(p => allow
                ? new Term { Text = p.Trim().Trim('*'), Allow = true }
                : match switch
                {
                    TermMatch.Pattern or TermMatch.Exact => WordLists.Parse(p, match),
                    TermMatch.Part => PhraseRegex.Make("*" + p.Trim('*') + "*"),
                    _ => PhraseRegex.Make(p)
                });
            AddResult result = Lists.Add(id, wanted, (bool?)data["broadIsFine"] ?? false);
            return new { Added = result.Added.Count, result.Duplicates, result.Refused, result.Broad, List = Details(id) };
        }

        object SaveTerm(JObject data)
        {
            Term term = Lists.GetTerm(Id(data));
            Lists.EditTerm(term.Id, data["match"]?.ToObject<TermMatch>(Json.Serializer) ?? term.Match,
                data["note"] == null ? term.Note : (string)data["note"], (bool?)data["broadIsFine"] ?? false);
            return Details(term.ListId);
        }

        // Nothing typed here is kept.
        object Test(JObject data)
        {
            Roles roles = Roles.Everyone | (data["role"]?.ToObject<Roles>(Json.Serializer) ?? Roles.None);
            var message = new ChatMessage { UserId = "", Name = "", Login = (string)data["login"] ?? "", Text = ((string)data["text"] ?? "").Trim(), Roles = roles };
            Judged judged = moderator.ReadTest(message, (bool?)data["live"] ?? true, (bool?)data["firstTimer"] ?? false);
            bool exempt = Moderator.IsAlwaysExempt(roles);
            Caught caught = exempt ? null : moderator.Check(judged);
            return new
            {
                AlwaysExempt = exempt,
                Caught = caught == null ? null : new
                {
                    caught.Rule.Filter,
                    ListId = caught.Rule.List?.Id ?? 0,
                    Name = caught.Rule.Label,
                    Term = caught.Term?.Label,
                    caught.Word,
                    WouldDelete = caught.Rule.Options.State == FilterState.Delete && !moderator.Paused
                },
                Forms = judged.Forms.For(Strictness.Strict).Select(f => new { f.Name, Text = f.Form.ToString() })
            };
        }

        public static object Row(ModEntry m, string name) => new
        {
            m.Id, m.Utc, m.Viewer, m.Login, m.Filter, m.ListId, Name = name, m.Term, m.Action, m.Text, m.Fine
        };

        object ReadLog(Request request)
        {
            ILiteQueryable<ModEntry> query = bot.Store.ModLog.Query();
            if (int.TryParse(request.Query["before"], out int before)) query = query.Where(m => m.Id < before);
            if (int.TryParse(request.Query["list"], out int list)) query = query.Where(m => m.ListId == list);
            if (request.Query["filter"] is string filter) query = query.Where(m => m.Filter == filter);
            if (request.Query["login"] is string typed)
            {
                string login = Viewers.CleanLogin(typed);
                query = query.Where(m => m.Login == login);
            }
            if (Date(request.Query["from"]) is DateTime from) query = query.Where(m => m.Utc >= from);
            if (Date(request.Query["to"])?.AddDays(1) is DateTime to) query = query.Where(m => m.Utc < to);
            List<ModEntry> rows = query.OrderByDescending(m => m.Id).Limit(PageSize + 1).ToList();
            return new { Rows = rows.Take(PageSize).Select(m => Row(m, LabelOf(m.Filter, m.ListId))), More = rows.Count > PageSize };
        }

        // Her own dates, such as 2026-05-01.
        static DateTime? Date(string text) => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out DateTime date) ? date : null;

        ModEntry Entry(int id) => bot.Store.ModLog.FindById(id) ?? throw new InvalidValueException("That entry was deleted.");

        Term TermOf(ModEntry entry) =>
            entry.ListId == 0 ? null : Lists.TermsOf(entry.ListId).Find(t => !t.Allow && t.Label == entry.Term);

        // Takes the message off the person's record and offers what can be fixed.
        object MarkFine(int id)
        {
            ModEntry entry = Entry(id);
            Term term = TermOf(entry);
            if (!entry.Fine)
            {
                entry.Fine = true;
                bot.Store.ModLog.Update(entry);
                ModRecord.Uncount(bot, entry);
                if (term != null) Lists.CountFine(term);
                bot.Web.Push("moderation", null);
            }
            WordList list = Lists.All.FirstOrDefault(l => l.Id == entry.ListId);
            return new
            {
                Row = Row(entry, LabelOf(entry.Filter, entry.ListId)),
                Allow = entry.Filter == "links" ? entry.Term : term == null ? null : WordFor(entry, list),
                CanUseWholeWord = term?.Match is TermMatch.Part or TermMatch.Wildcard,
                CanExempt = entry.Filter != "list" || list?.IsHate == false
            };
        }

        // Null when the word isn't known. Allowing the term itself would switch it off.
        string WordFor(ModEntry entry, WordList list)
        {
            if (entry.Text == null) return null;
            var message = new ChatMessage { UserId = "", Name = "", Login = "", Text = entry.Text, Roles = Roles.Everyone };
            return moderator.CheckList(message, list.Id)?.Word;
        }

        object Fix(JObject data)
        {
            ModEntry entry = Entry(Id(data));
            string text = ((string)data["text"] ?? "").Trim();
            switch ((string)data["fix"])
            {
                case "allow" when entry.Filter == "links":
                    AddToOption("moderation.links.allowedSites", LinkFinder.HostOf(text));
                    break;
                case "allow" when entry.ListId != 0:
                    AddResult result = Lists.Add(entry.ListId, new[] { new Term { Text = text, Allow = true } }, true);
                    if (result.Refused.Count > 0) throw new InvalidValueException(result.Refused[0].Reason);
                    break;
                case "wholeWord" when TermOf(entry) is Term term:
                    Lists.EditTerm(term.Id, TermMatch.Word, term.Note, true);
                    break;
                case "exempt" when entry.ListId != 0:
                    List<string> people = Lists.Get(entry.ListId).ExemptPeople.Append(entry.Login).ToList();
                    Lists.Edit(entry.ListId, new JObject { ["exemptPeople"] = JArray.FromObject(people) });
                    break;
                case "exempt":
                    AddToOption("moderation." + entry.Filter + ".exemptPeople", entry.Login);
                    break;
                default:
                    throw new InvalidValueException("That can’t be changed anymore.");
            }
            return State();
        }

        void AddToOption(string path, string value)
        {
            var values = (JArray)bot.Settings.Get(path);
            if (value.Length == 0) throw new InvalidValueException("There is nothing to add.");
            if (values.Any(v => (string)v == value)) return;
            values.Add(value);
            bot.Settings.Set(path, values);
        }
    }
}
