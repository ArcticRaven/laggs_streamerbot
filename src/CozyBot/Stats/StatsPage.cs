using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // The Stats page. It never speaks in chat and never shows a pop-up.
    // Each view starts on the loop, reads through StreamHistory, and is worked out on another thread.
    public sealed class StatsPage : Module
    {
        const int ViewerPage = 300;
        readonly StreamHistory history;

        public StatsPage(Bot bot) : base(bot) => history = new StreamHistory(bot);

        LiteDB.ILiteCollection<Experiment> ExperimentRows => Store.Of<Experiment>("experiments");
        LiteDB.ILiteCollection<Goal> GoalRows => Store.Of<Goal>("goals");

        public override void Start()
        {
            Bot.Web.Get("stats/lists", r => Lists());
            Bot.Web.Get("stats/streams", r => Streams());
            Bot.Web.Post("stats/stream", ChangeStream);
            View("stats/report", async c => await Report(c).ConfigureAwait(false));
            View("stats/compare", async c => await Compare(c).ConfigureAwait(false));
            View("stats/moments", async c => await Moments(c).ConfigureAwait(false));
            View("stats/planner", Planner);
            Bot.Web.Post("stats/suggestions/dismiss", Dismiss);
            View("stats/experiments", async c => await Experiments(c).ConfigureAwait(false));
            Bot.Web.Post("stats/experiments/save", SaveExperiment);
            Bot.Web.Post("stats/experiments/remove", r => Remove(ExperimentRows, r));
            View("stats/goals", async c => await Goals(c).ConfigureAwait(false));
            Bot.Web.Post("stats/goals/save", SaveGoal);
            Bot.Web.Post("stats/goals/remove", r => Remove(GoalRows, r));
            View("stats/community", async c => await People().ConfigureAwait(false));
            Bot.Web.Post("stats/export", r => Export(new Choices(r, Options)));

            Bot.Hooks.TypeRenamed += FollowType;
            // The stream's row is saved after the last Ended handler, so tell the panel one step later.
            Bot.Live.Ended += () => Bot.Loop.Post(Changed);
        }

        void FollowType(string from, string to)
        {
            foreach (Experiment experiment in ExperimentRows.Find(e => e.CompareType == from).ToList())
            {
                experiment.CompareType = to;
                ExperimentRows.Update(experiment);
            }
            Changed();
        }

        void View(string path, Func<Choices, Task<object>> make) => Bot.Web.Get(path, r => make(new Choices(r, Options)));

        void Changed() => Bot.Web.Push("stats", null);

        object Lists() => new
        {
            Metrics = Metric.All.Select(m => new { m.Key, m.Label, m.Unit, m.Adds }),
            Groupings = Grouping.All.Select(g => new { g.Key, g.Label }),
            Types = Options.General.StreamTypes,
            Options.Stats.Days,
            Options.Stats.RaidAdjusted
        };

        async Task<object> Streams()
        {
            List<PastStream> past = await history.Load().ConfigureAwait(false);
            return past.AsEnumerable().Reverse().Select(p => new
            {
                p.Record.Id, p.Record.StartUtc, Date = p.Record.LocalDate, p.Record.Type, p.Record.Segments.LastOrDefault()?.Title,
                Category = Grouping.MainCategory(p.Record), p.Record.LengthMinutes, p.Record.Complete, p.Record.Exclude, p.Comparable,
                Note = p.Record.Note ?? "", p.Figures.Known, p.Figures.Whole.TypicalViewers
            });
        }

        // Later streams' return rates notice a left-out stream by themselves, so nothing stored has to be cleared here.
        internal object ChangeStream(Request request)
        {
            JObject data = request.Data;
            int id = new Choices(request, Options).Id();
            StreamRecord stream = id == Bot.Live.StreamId ? Bot.Live.Stream : Store.Streams.FindById(id);
            if (stream == null) throw new InvalidValueException("That stream isn’t in the record anymore.");
            if (data["exclude"] != null) stream.Exclude = (bool)data["exclude"];
            if (data["note"] != null) stream.Note = ((string)data["note"] ?? "").Trim();
            Store.Streams.Update(stream);
            Changed();
            return new { stream.Id, stream.Exclude, stream.Note };
        }

        internal async Task<StreamReport> Report(Choices choices)
        {
            int running = Bot.Live.StreamId;
            List<PastStream> past = await history.Load().ConfigureAwait(false);
            int id = choices.Number("id") ?? (running > 0 ? running : past.LastOrDefault()?.Record.Id ?? 0);
            if (id == 0) return null;
            StreamRows rows = await history.Rows(id).ConfigureAwait(false);
            PastStream stream = id == running
                ? await history.LoadRunning(id, rows).ConfigureAwait(false)
                : past.Find(p => p.Record.Id == id) ?? throw new InvalidValueException("That stream isn’t in the record anymore.");
            Dictionary<string, string> raiders = await Bot.Loop.Ask(() => NamesOfRaiders(rows)).ConfigureAwait(false);
            return StreamReport.Make(stream, rows, past, raiders, choices);
        }

        Dictionary<string, string> NamesOfRaiders(StreamRows rows)
        {
            var names = new Dictionary<string, string>();
            foreach (StreamEvent e in rows.Events)
                if (e.Kind == "raid_in" && e.Viewer != null && Bot.Viewers.Find(e.Viewer)?.Name is string name) names[e.Viewer] = name;
            return names;
        }

        internal async Task<Comparison> Compare(Choices choices)
        {
            Metric metric = Metric.Find(choices.Text("metric") ?? "typicalViewers");
            Grouping by = Grouping.Find(choices.Text("by") ?? "type");
            return Comparison.Make(await history.Load().ConfigureAwait(false), metric, by, choices);
        }

        async Task<List<MomentKind>> Moments(Choices choices) =>
            MomentView.Make(await history.Load().ConfigureAwait(false), choices);

        internal async Task<Suggestions> Suggest(Choices choices)
        {
            // A tag can be spelled Cozy on one stream and cozy on the next.
            var dismissed = new HashSet<string>(Options.Stats.DismissedSuggestions, StringComparer.OrdinalIgnoreCase);
            return Suggestions.Make(await history.Load().ConfigureAwait(false), choices, dismissed);
        }

        async Task<object> Planner(Choices choices) => new { Suggestions = await Suggest(choices).ConfigureAwait(false) };

        internal object Dismiss(Request request)
        {
            string id = new Choices(request, Options).Text("id") ?? throw new InvalidValueException("Pick one first.");
            if (!Options.Stats.DismissedSuggestions.Contains(id))
                Bot.Settings.Set("stats.dismissedSuggestions", new JArray(Options.Stats.DismissedSuggestions.Append(id)));
            Changed();
            return new { id };
        }

        async Task<List<ExperimentResult>> Experiments(Choices choices)
        {
            List<Experiment> rows = ExperimentRows.FindAll().ToList();
            List<PastStream> past = await history.Load().ConfigureAwait(false);
            return rows.OrderByDescending(e => e.StartUtc).Select(e => ExperimentResult.Make(e, past, choices)).ToList();
        }

        object SaveExperiment(Request request)
        {
            Experiment experiment = request.Data.ToObject<Experiment>(Json.Serializer);
            experiment.Name = (experiment.Name ?? "").Trim();
            if (experiment.Name.Length == 0) throw new InvalidValueException("Give it a name first.");
            Metric.Find(experiment.Metric);
            experiment.StartUtc = StartOf(experiment.StartUtc);
            experiment.EndUtc = EndOf(experiment.EndUtc, experiment.StartUtc);
            ExperimentRows.Upsert(experiment);
            Changed();
            return experiment;
        }

        async Task<List<GoalProgress>> Goals(Choices choices)
        {
            List<Goal> rows = GoalRows.FindAll().ToList();
            List<PastStream> past = await history.Load().ConfigureAwait(false);
            return rows.Select(g => GoalProgress.Make(g, past, choices)).ToList();
        }

        // Percentages are stored as shares, so 40% arrives as 0.4.
        object SaveGoal(Request request)
        {
            Goal goal = request.Data.ToObject<Goal>(Json.Serializer);
            Metric metric = Metric.Find(goal.Metric);
            if (!(goal.Target > 0)) throw new InvalidValueException("Use a target above 0.");
            if (metric.Unit == Unit.Percent && goal.Target > 1) throw new InvalidValueException("Use a target up to 100%.");
            goal.StartUtc = StartOf(goal.StartUtc);
            goal.EndUtc = EndOf(goal.EndUtc, goal.StartUtc);
            GoalRows.Upsert(goal);
            Changed();
            return goal;
        }

        static DateTime StartOf(DateTime sent) => sent == default ? DateTime.UtcNow : sent.ToUniversalTime();

        static DateTime? EndOf(DateTime? sent, DateTime start)
        {
            DateTime? end = sent?.ToUniversalTime();
            return end <= start ? throw new InvalidValueException("The end has to be after the start.") : end;
        }

        object Remove<T>(LiteDB.ILiteCollection<T> rows, Request request)
        {
            int id = new Choices(request, Options).Id();
            if (!rows.Delete(id)) throw new InvalidValueException("That one is already gone.");
            Changed();
            return new { id };
        }

        internal async Task<Community> People()
        {
            int regularStreams = Options.General.RegularStreams, running = Bot.Live.StreamId;
            List<PastStream> past = await history.Load().ConfigureAwait(false);
            var attendees = new List<HashSet<string>>();
            foreach (PastStream stream in StreamHistory.Attendable(past))
            {
                HashSet<string> people = await history.Attendees(stream.Record.Id).ConfigureAwait(false);
                // People came, but a purge removed who.
                if (people.Count == 0 && stream.Figures.Known > 0) continue;
                attendees.Add(people);
                if (attendees.Count == Community.StreamsNeeded) break;
            }
            HashSet<string> hereNow = running > 0 ? await history.Attendees(running).ConfigureAwait(false) : new();
            return Community.Make(await AllViewers().ConfigureAwait(false), attendees, hereNow, past, regularStreams);
        }

        async Task<List<Viewer>> AllViewers()
        {
            var attended = new List<Viewer>();
            for (string last = ""; ;)
            {
                string after = last;
                List<Viewer> page = await Bot.Loop.Ask(() =>
                    Store.Viewers.Query().Where("_id > @0", after).OrderBy("_id").Limit(ViewerPage).ToList()).ConfigureAwait(false);
                if (page.Count == 0) return attended;
                last = page[page.Count - 1].Key;
                attended.AddRange(page.Where(v => v.Streams > 0));
            }
        }

        internal async Task<object> Export(Choices choices)
        {
            string table = choices.Text("table") ?? "everything";
            var exports = new Exports(Bot.DataFolder);
            switch (table)
            {
                case "report":
                    exports.Write(await Report(choices).ConfigureAwait(false) ?? throw new InvalidValueException("There are no streams to export yet."));
                    break;
                case "compare": exports.Write(await Compare(choices).ConfigureAwait(false)); break;
                case "moments": exports.Write(await Moments(choices).ConfigureAwait(false)); break;
                case "suggestions": exports.Write(await Suggest(choices).ConfigureAwait(false)); break;
                case "experiments": exports.Write(await Experiments(choices).ConfigureAwait(false)); break;
                case "goals": exports.Write(await Goals(choices).ConfigureAwait(false)); break;
                case "community": exports.Write(await People().ConfigureAwait(false)); break;
                case "streams": exports.WriteStreams(await history.Load().ConfigureAwait(false), choices.RaidAdjusted); break;
                case "everything":
                    await exports.WriteEverything(await history.Load().ConfigureAwait(false), choices.RaidAdjusted, history).ConfigureAwait(false);
                    break;
                default: throw new InvalidValueException("There is no table with that name.");
            }
            return new { exports.Folder, exports.Files };
        }
    }
}
