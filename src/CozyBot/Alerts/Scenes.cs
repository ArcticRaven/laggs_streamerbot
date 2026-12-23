using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Her rules that switch OBS scenes, or nudge her when one has been on stream for long.
    public sealed class Scenes : Module
    {
        readonly List<Loop.Timer> nudges = new();
        string scene = "";
        DateTime sceneSinceUtc;
        DateTime liveSinceUtc;

        public Scenes(Bot bot) : base(bot) { }

        public override void Start()
        {
            Bot.Hooks.Signaled += OnSignal;
            Bot.On(EventType.ObsSceneChanged, e =>
            {
                SetScene(e.Text("obs.sceneName"));
                Bot.Live.Record("scene", detail: scene);
            });
            Bot.On(EventType.ObsConnected, e => ReadScene());
            Bot.On(EventType.ObsDisconnected, e => SetScene(""));
            Bot.Started += ReadScene;
            Bot.Live.Started += () => { liveSinceUtc = DateTime.UtcNow; PlanNudges(); };
            Bot.Live.Ended += CancelNudges;
            Bot.Settings.Watch("scenes", PlanNudges);
            Bot.Web.Get("scenes", _ => Bot.Loop.Later(List));
        }

        object List()
        {
            string reply = Bot.Cph.ObsIsConnected() ? Bot.Cph.ObsSendRaw("GetSceneList", "{}") : null;
            if (string.IsNullOrEmpty(reply)) throw new InvalidValueException("Connect OBS in Streamer.bot to list your scenes.");
            // OBS lists them from the bottom up.
            return JObject.Parse(reply)["scenes"].OrderByDescending(s => (int)s["sceneIndex"]).Select(s => (string)s["sceneName"]).ToList();
        }

        void OnSignal(string name)
        {
            if (!Enum.TryParse(name, true, out SceneTrigger trigger)) return;
            SceneRule rule = Options.Scenes.Find(r => r.On && r.When == trigger && r.Scene.Length > 0);
            if (rule == null) return;
            string target = rule.Scene;
            Bot.Loop.Background(() =>
            {
                if (Bot.Cph.ObsIsConnected()) Bot.Cph.ObsSetScene(target);
                return true;
            }, null);
        }

        void ReadScene() => Bot.Loop.Background(() => Bot.Cph.ObsIsConnected() ? Bot.Cph.ObsGetCurrentScene() : null, now => SetScene(now ?? ""));

        void SetScene(string name)
        {
            if (name == scene) return;
            scene = name;
            sceneSinceUtc = DateTime.UtcNow;
            PlanNudges();
        }

        void PlanNudges()
        {
            CancelNudges();
            if (!Bot.Live.IsLive || scene.Length == 0) return;
            DateTime since = sceneSinceUtc > liveSinceUtc ? sceneSinceUtc : liveSinceUtc;
            foreach (SceneRule rule in Options.Scenes)
            {
                if (!rule.On || rule.When != SceneTrigger.SceneLive || rule.Scene != scene) continue;
                TimeSpan length = TimeSpan.FromMinutes(rule.Minutes);
                // A time already past was either nudged about or belongs to a rule she just made.
                if (since + length > DateTime.UtcNow) nudges.Add(Bot.Loop.At(since + length, () =>
                    Bot.Popups.NudgeWith("sceneLong", "scene", scene, "time", Words.Span(length))));
            }
        }

        void CancelNudges()
        {
            foreach (Loop.Timer timer in nudges) timer.Cancel();
            nudges.Clear();
        }
    }
}
