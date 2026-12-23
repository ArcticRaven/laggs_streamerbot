using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface;
using Twitch.Common.Models;

namespace CozyBot
{
    public sealed class Bot
    {
        const int ErrorsPerMinute = 20;

        readonly Dictionary<EventType, List<Action<Event>>> handlers = new();
        readonly Dictionary<string, string> notices = new();
        readonly Action<string> swap;
        List<Module> modules = new();
        int errorsThisMinute;
        int failedSinceAsked;
        volatile string waitingFor = "the bot to start";

        public Bot(IInlineInvokeProxy cph, string root, string version, int loaderVersion, Action<string> swap)
        {
            Cph = cph;
            Root = root;
            Version = version;
            LoaderVersion = loaderVersion;
            this.swap = swap;
            Directory.CreateDirectory(DataFolder);
            Directory.CreateDirectory(ImagesFolder);

            Log = new Log(Path.Combine(DataFolder, "logs"));
            Loop = new Loop(Failed);
            Undo = new Undo();
            Settings = new Settings(Path.Combine(DataFolder, "settings.json"), Undo);
            Wording = new Wording(Path.Combine(VersionFolder, "defaults", "messages"), Path.Combine(DataFolder, "messages.json"), Undo);
            Store = new Store(DataFolder);
            Viewers = new Viewers(Store);
            Twitch = new Twitch(this);
            People = new People(this);
            Live = new Live(this);
            Chat = new Chat(this);
            Router = new Router(this);
            Popups = new Popups(this);
            Web = new Web(this);
        }

        public IInlineInvokeProxy Cph { get; }
        public string Root { get; }
        public string Version { get; }
        public int LoaderVersion { get; }
        public string DataFolder => Path.Combine(Root, "data");
        public string ImagesFolder => Path.Combine(Root, "assets", "images");
        public string VersionFolder => Path.Combine(Root, "bot", "versions", Version);
        public string HelperPath => Path.Combine(VersionFolder, "CozyBotHelper.exe");

        public Log Log { get; }
        public Loop Loop { get; }
        public Undo Undo { get; }
        public Settings Settings { get; }
        public Options Options => Settings.Options;
        public Wording Wording { get; }
        public Store Store { get; }
        public Viewers Viewers { get; }
        public Twitch Twitch { get; }
        public People People { get; }
        public Live Live { get; }
        public Chat Chat { get; }
        public Router Router { get; }
        public Popups Popups { get; }
        public Web Web { get; }
        public Hooks Hooks { get; } = new();
        public IReadOnlyList<Module> Modules => modules;

        // Viewer keys in chat right now. The audience recorder keeps this current.
        public HashSet<string> Present { get; } = new();

        // Tests run without the web server.
        internal bool ServePanel { get; set; } = true;

        // Moderation sets this. True means the message was removed and nothing else may see it.
        public Func<ChatMessage, bool> Judge { get; set; } = _ => false;

        // Every message that passed moderation, before commands run. Includes her own.
        public event Action<ChatMessage> Heard;

        public IReadOnlyDictionary<string, string> Notices => notices;

        public void Start(Func<Bot, IEnumerable<Module>> create)
        {
            Store.Open();
            modules = create(this).ToList();
            Twitch.Start();
            People.Start();
            Live.Subscribe();
            Chat.Start();
            On(EventType.TwitchChatMessage, OnTwitchMessage);
            On(EventType.YouTubeMessage, OnYouTubeMessage);
            foreach (Module module in modules) module.Start();
            Settings.Load();
            Settings.Watch("panel.dateLanguage", () => Dates.Language = Options.Panel.DateLanguage);
            Dates.Language = Options.Panel.DateLanguage;
            Wording.Load();
            Router.Start();

            Loop.Every(TimeSpan.FromSeconds(30), Viewers.Save);
            Loop.Every(TimeSpan.FromMinutes(1), () => errorsThisMinute = 0);
            foreach (string problem in new[] { Store.LoadProblem, Settings.LoadProblem, Wording.LoadProblem })
                if (problem != null) SetNotice("load-" + notices.Count, problem);

            if (ServePanel) Web.Start();
            Loop.Start();
            Loop.Post(() =>
            {
                Started?.Invoke();
                Live.CatchUp();
                waitingFor = null;
            });
        }

        // Settings are loaded and the loop is running.
        public event Action Started;

        public string Health()
        {
            if (waitingFor != null) return waitingFor;
            try
            {
                using var reply = (HttpWebResponse)WebRequest.CreateHttp($"http://127.0.0.1:{Web.Port}/ping").GetResponse();
                return reply.StatusCode == HttpStatusCode.NoContent ? null : "the panel server";
            }
            catch (WebException e) { return "the panel server: " + e.Message; }
        }

        public void Stop()
        {
            if (ServePanel) Web.Stop();
            Loop.Stop(() =>
            {
                foreach (Module module in modules)
                {
                    try { module.Stop(); }
                    catch (Exception e) { Log.Error(module.GetType().Name + " didn't stop cleanly", e); }
                }
                Popups.Stop();
                Viewers.Save();
                Live.Save();
                Store.Dispose();
            });
        }

        public void SwapTo(string version) => swap(version);

        public void On(EventType type, Action<Event> handle)
        {
            if (!handlers.TryGetValue(type, out List<Action<Event>> list)) handlers[type] = list = new List<Action<Event>>();
            list.Add(handle);
        }

        // Called on Streamer.bot's threads. False when something failed since the last event.
        public bool Handle(EventType type, Dictionary<string, object> args)
        {
            if (handlers.TryGetValue(type, out List<Action<Event>> list))
            {
                var e = new Event((int)type, args);
                foreach (Action<Event> handle in list) Loop.Post(() => handle(e));
            }
            return Interlocked.Exchange(ref failedSinceAsked, 0) == 0;
        }

        void Failed(Exception e)
        {
            Interlocked.Exchange(ref failedSinceAsked, 1);
            Log.Error("Something failed", e);
            if (++errorsThisMinute == ErrorsPerMinute)
                SetNotice("errors", "The bot is running into a lot of errors. Copy a report from Updates and send it to whoever looks after the bot.");
        }

        // A banner at the top of the panel. Null text removes it.
        public void SetNotice(string id, string text)
        {
            if (text == null) { if (!notices.Remove(id)) return; }
            else notices[id] = text;
            Web.Push("notices", notices);
        }

        void OnTwitchMessage(Event e)
        {
            if (e.Flag("internal") || e.Flag("fromSharedChat")) return;
            string userId = e.Text("userId"), login = e.Text("userName");
            if (userId.Length == 0 || People.IsIgnored(Platform.Twitch, userId, login)) return;
            Take(new ChatMessage
            {
                Platform = Platform.Twitch,
                Id = e.Text("msgId"),
                UserId = userId,
                Login = login,
                Name = e.Text("user", login),
                // Chatterino and 7TV add U+E0000 to a repeated message so Twitch accepts it.
                Text = e.Text("message", e.Text("rawInput")).Replace("\U000E0000", "").Trim(),
                Roles = People.RolesFor(Platform.Twitch, userId, e.Number("role"), e.Flag("isSubscribed"), e.Flag("isVip"), e.Flag("isModerator")),
                IsFirstEver = e.Flag("firstMessage"),
                Emotes = e.Raw("emotes") is IEnumerable<Emote> emotes ? emotes.Select(m => m.Name).ToList() : new List<string>(),
                Source = e
            });
        }

        void OnYouTubeMessage(Event e)
        {
            string userId = e.Text("userId"), name = e.Text("user");
            if (userId.Length == 0 || People.IsIgnored(Platform.YouTube, userId, e.Text("userName", name))) return;
            bool owner = userId == e.Text("broadcastUserId");
            Take(new ChatMessage
            {
                Platform = Platform.YouTube,
                Id = e.Text("messageId"),
                UserId = userId,
                Login = e.Text("userName", name),
                Name = name,
                Text = e.Text("message").Trim(),
                Roles = People.RolesFor(Platform.YouTube, userId, owner ? 4 : 1, e.Flag("userIsSponsor"), false, e.Flag("isModerator")),
                Source = e
            });
        }

        void Take(ChatMessage message)
        {
            if (Judge(message)) return;
            Heard?.Invoke(message);
            Router.Handle(message);
        }
    }
}
