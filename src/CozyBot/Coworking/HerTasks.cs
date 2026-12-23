using System;
using System.Collections.Generic;
using System.Linq;
using LiteDB;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // Finished tasks stay in the database for her year in review. Clearing only hides them.
    public sealed class HerTask
    {
        public int Id { get; set; }
        public string Text { get; set; }
        public int Order { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? DoneUtc { get; set; }
        public int StreamId { get; set; }
        public bool Hidden { get; set; }
    }

    public sealed class HerTasks : Module
    {
        const int MaxOpen = 10;
        const int MaxLength = 120;
        const int Shown = 5;
        const string ClearedKey = "tasksClearedForStream";
        static readonly TimeSpan HintGap = TimeSpan.FromMinutes(10);
        // Tasks she added while getting ready are kept when the stream starts.
        static readonly TimeSpan Fresh = TimeSpan.FromHours(12);

        // Everything on the list, finished or not.
        List<HerTask> tasks;
        DateTime nextHintUtc;

        public HerTasks(Bot bot) : base(bot) { }

        ILiteCollection<HerTask> Rows => Store.Of<HerTask>("tasks");
        List<HerTask> Open => tasks.Where(t => t.DoneUtc == null).OrderBy(t => t.Order).ToList();
        string Streamer => Bot.Twitch.Broadcaster?.Name ?? "Laggieo";

        public override void Start()
        {
            tasks = Rows.Find(t => !t.Hidden).ToList();
            Bot.Live.Started += OnLive;
            // Stream ids begin again at 1.
            Bot.Hooks.Signaled += name => { if (name == "startOver") Store.SetState(ClearedKey, Bot.Live.StreamId); };

            Router router = Bot.Router;
            router.Add("tasks", "Everyone", "Shows her open tasks and how many are done.", Roles.Everyone, 15, 30, OnTasks).YouTube = true;
            router.Add("task", "Laggieo", "Adds a task to your list. Viewers get a gentle line instead.", Roles.Everyone, 0, 0, c => ForHer(c, OnAdd))
                .RoleLocked = true;
            router.Add("done", "Laggieo", "Ticks off a task by its number.", Roles.Everyone, 0, 0, c => ForHer(c, OnDone)).RoleLocked = true;
            router.Add("edit", "Laggieo", "Rewrites a task: its number, then the new text.", Roles.Streamer, 0, 0, OnEdit);
            router.Add("remove", "Laggieo", "Removes a task without counting it as done.", Roles.Streamer, 0, 0, OnRemove);
            router.Add("cleartasks", "Laggieo", "Empties your list.", Roles.Streamer, 0, 0, c => { ClearAll(); c.Reply("tasksCleared"); });
            router.Add("cleardone", "Laggieo", "Hides finished tasks.", Roles.Streamer, 0, 0, c => { ClearDone(); c.Reply("tasksDoneCleared"); });
            AddRoutes();
        }

        void AddRoutes()
        {
            Bot.Web.Get("tasks", r => State());
            Bot.Web.Post("tasks/add", r =>
            {
                string text = TextFrom(r.Data);
                Refuse(Open.Count >= MaxOpen ? "taskFull" : ProblemWith(text), text);
                Add(text);
                return State();
            });
            Bot.Web.Post("tasks/edit", r =>
            {
                JObject data = r.Data;
                string text = TextFrom(data);
                Refuse(ProblemWith(text), text);
                Edit(ById(data), text);
                return State();
            });
            Bot.Web.Post("tasks/tick", r =>
            {
                JObject data = r.Data;
                bool done = (bool)data["done"];
                Refuse(!done && Open.Count >= MaxOpen ? "taskFull" : null, "");
                Tick(ById(data), done);
                return State();
            });
            Bot.Web.Post("tasks/remove", r => { Remove(ById(r.Data)); return State(); });
            Bot.Web.Post("tasks/reorder", r => { Reorder(r.Data["ids"].ToObject<List<int>>()); return State(); });
            Bot.Web.Post("tasks/clear", r =>
            {
                if ((bool?)r.Data["doneOnly"] == true) ClearDone(); else ClearAll();
                return State();
            });
        }

        static string TextFrom(JObject data) => ((string)data["text"] ?? "").Trim();

        HerTask ById(JObject data)
        {
            int id = (int)data["id"];
            return tasks.Find(t => t.Id == id) ?? throw new InvalidValueException("That task isn’t on the list any more.");
        }

        void Refuse(string key, string text)
        {
            if (key == null) return;
            throw new InvalidValueException(Bot.Wording.Pick(key, Platform.Twitch, "length", text.Length.ToString()) ?? "That doesn’t fit on the list.");
        }

        object State() => new
        {
            open = Open.Select(t => new { t.Id, t.Text }),
            done = tasks.Where(t => t.DoneUtc != null).OrderBy(t => t.DoneUtc).Select(t => new { t.Id, t.Text, t.DoneUtc })
        };

        // Live.Started also runs after a restart or a dropped connection, which isn't a new stream.
        void OnLive()
        {
            if (Store.GetState<int>(ClearedKey) == Bot.Live.StreamId) return;
            Store.SetState(ClearedKey, Bot.Live.StreamId);
            if (Options.Focus.ClearTasksOnStream) Clear(t => t.StreamId != 0 || t.CreatedUtc < DateTime.UtcNow - Fresh);
        }

        void ForHer(Call call, Action<Call> run)
        {
            if (call.Message.Is(Roles.Streamer)) { run(call); return; }
            if (DateTime.UtcNow < nextHintUtc) return;
            nextHintUtc = DateTime.UtcNow + HintGap;
            call.Reply("taskViewer", Words.About(Bot.Viewers.Find(call.Message.ViewerKey), "user", call.Message.Name, "streamer", Streamer));
        }

        void OnTasks(Call call)
        {
            if (Open.Count == 0) call.Reply("taskListEmpty", "streamer", Streamer);
            else call.Reply("taskList", "streamer", Streamer, "tasks", ListFor(call.Message.Platform), "done", tasks.Count(t => t.DoneUtc != null).ToString());
        }

        void OnAdd(Call call)
        {
            if (call.Input.Length == 0) { OnTasks(call); return; }
            string problem = Open.Count >= MaxOpen ? "taskFull" : ProblemWith(call.Input);
            if (problem == null) Add(call.Input);
            call.Reply(problem ?? "taskAdded", "text", call.Input, "length", call.Input.Length.ToString());
        }

        void OnDone(Call call)
        {
            List<HerTask> open = Open;
            HerTask task = call.Input.Length == 0 && open.Count == 1 ? open[0] : ByNumber(open, call.Input);
            if (task == null) { AskWhich(call); return; }
            Tick(task, true);
            call.Reply("taskDone", "text", task.Text);
        }

        void OnEdit(Call call)
        {
            string[] parts = call.Input.Split(new[] { ' ' }, 2);
            HerTask task = ByNumber(Open, parts[0]);
            string text = parts.Length > 1 ? parts[1].Trim() : "";
            if (task == null || text.Length == 0) { AskWhich(call); return; }
            string problem = ProblemWith(text);
            if (problem == null) Edit(task, text);
            call.Reply(problem ?? "taskEdited", "text", text, "length", text.Length.ToString());
        }

        void OnRemove(Call call)
        {
            HerTask task = ByNumber(Open, call.Input);
            if (task == null) { AskWhich(call); return; }
            Remove(task);
            call.Reply("taskRemoved", "text", task.Text);
        }

        void AskWhich(Call call)
        {
            if (Open.Count == 0) call.Reply("taskListEmpty", "streamer", Streamer);
            else call.Reply("taskWhich", "tasks", ListFor(call.Message.Platform, MaxOpen));
        }

        static HerTask ByNumber(List<HerTask> open, string number) =>
            int.TryParse(number.TrimStart('#'), out int n) && n >= 1 && n <= open.Count ? open[n - 1] : null;

        // Long tasks are shortened so the whole list fits in one chat line.
        string ListFor(Platform platform, int shown = Shown)
        {
            List<HerTask> open = Open;
            int room = (platform == Platform.YouTube ? 125 : 375) / Math.Min(shown, open.Count);
            string list = string.Join(", ", open.Take(shown).Select((t, i) => i + 1 + ". " + Short(t.Text, room)));
            return open.Count > shown ? list + " +" + (open.Count - shown) + " more" : list;
        }

        static string Short(string text, int max) => text.Length <= max ? text : text.Substring(0, max - 1).TrimEnd() + "…";

        static string ProblemWith(string text) => text.Length == 0 ? "taskNoText" : text.Length > MaxLength ? "taskTooLong" : null;

        void Add(string text)
        {
            var task = new HerTask
            {
                Text = text,
                Order = tasks.Count == 0 ? 0 : tasks.Max(t => t.Order) + 1,
                CreatedUtc = DateTime.UtcNow,
                StreamId = Bot.Live.StreamId
            };
            Rows.Insert(task);
            tasks.Add(task);
            Changed();
        }

        void Edit(HerTask task, string text)
        {
            task.Text = text;
            Rows.Update(task);
            Changed();
        }

        void Tick(HerTask task, bool done)
        {
            task.DoneUtc = done ? DateTime.UtcNow : null;
            Rows.Update(task);
            Changed();
        }

        void Remove(HerTask task)
        {
            Rows.Delete(task.Id);
            tasks.Remove(task);
            Changed();
        }

        void Reorder(List<int> ids)
        {
            List<HerTask> open = Open;
            if (ids.Count != open.Count || open.Any(t => !ids.Contains(t.Id)))
                throw new InvalidValueException("The list changed in the meantime. Try again.");
            foreach (HerTask task in open) task.Order = ids.IndexOf(task.Id);
            Rows.Update(open);
            Changed();
        }

        void ClearAll() => Clear(t => true);

        void Clear(Func<HerTask, bool> which)
        {
            foreach (HerTask task in Open.Where(which))
            {
                Rows.Delete(task.Id);
                tasks.Remove(task);
            }
            ClearDone();
        }

        void ClearDone()
        {
            List<HerTask> done = tasks.Where(t => t.DoneUtc != null).ToList();
            foreach (HerTask task in done) task.Hidden = true;
            Rows.Update(done);
            tasks.RemoveAll(t => t.Hidden);
            Changed();
        }

        void Changed() => Bot.Web.Push("tasks", State());
    }
}
