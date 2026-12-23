using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Tells her when the mic she picked has been muted in OBS for a while.
    public sealed class MicCheck : Module
    {
        const string MutedField = "inputMuted";
        static readonly string[] SoundKinds = { "wasapi_", "asio_", "dshow_" };

        DateTime? mutedSinceUtc;
        int nudgedStreamId;
        string nudgeId;
        Loop.Timer timer;

        public MicCheck(Bot bot) : base(bot) { }

        bool Watching => Options.Nudges.MicMuted && Options.Nudges.MicSource.Length > 0;

        public override void Start()
        {
            Bot.On(EventType.ObsConnected, e => Read());
            Bot.On(EventType.ObsDisconnected, e => Take(false));
            Bot.On(EventType.ObsEvent, OnObsEvent);
            Bot.Started += Read;
            Bot.Live.Started += Plan;
            Bot.Live.Ended += () => { DropNudge(); Plan(); };
            Bot.Settings.Watch("nudges.mic", Read);
            Bot.Web.Get("nudges/mics", r => Bot.Loop.Later(Inputs));
        }

        void Read()
        {
            if (!Watching) { Take(false); return; }
            string source = Options.Nudges.MicSource;
            Bot.Loop.Background(() => Bot.Cph.ObsIsConnected() && MutedIn(Bot.Cph.ObsSendRaw("GetInputMute", Json.Write(new { inputName = source }))),
                muted => { if (source == Options.Nudges.MicSource) Take(muted); },
                e => Bot.Log.Warn("Couldn't ask OBS about the mic: " + e.Message));
        }

        // OBS answers nothing for a source that no longer exists.
        static bool MutedIn(string answer) =>
            !string.IsNullOrEmpty(answer) && (bool?)JObject.Parse(answer).SelectToken("$.." + MutedField) == true;

        // The docs promise flattened names under obsEvent but not how deep, so the end of the name decides.
        void OnObsEvent(Event e)
        {
            if (!Watching) return;
            string field = e.Args.Keys.FirstOrDefault(k => k.EndsWith(MutedField, StringComparison.OrdinalIgnoreCase));
            if (field == null) return;
            string name = field.Substring(0, field.Length - MutedField.Length) + "inputName";
            if (e.Text(name) == Options.Nudges.MicSource) Take(e.Flag(field));
        }

        void Take(bool muted)
        {
            if (muted) mutedSinceUtc ??= DateTime.UtcNow;
            else
            {
                mutedSinceUtc = null;
                nudgedStreamId = 0;
                DropNudge();
            }
            Plan();
        }

        void DropNudge() => Bot.Popups.Dismiss(nudgeId);

        DateTime CountedFromUtc => mutedSinceUtc > Bot.Live.Stream.StartUtc ? mutedSinceUtc.Value : Bot.Live.Stream.StartUtc;

        void Plan()
        {
            timer?.Cancel();
            if (mutedSinceUtc == null || !Bot.Live.IsLive || nudgedStreamId == Bot.Live.StreamId) return;
            timer = Bot.Loop.At(CountedFromUtc.AddSeconds(Options.Nudges.MicSeconds), Nudge);
        }

        void Nudge()
        {
            if (Bot.Popups.Paused) { timer = Bot.Loop.At(Bot.Popups.PausedUntilUtc.Value, Nudge); return; }
            nudgedStreamId = Bot.Live.StreamId;
            nudgeId = Bot.Popups.NudgeWith("nudgeMic", "time", Words.Span(DateTime.UtcNow - CountedFromUtc));
        }

        // Runs off the loop.
        object Inputs()
        {
            if (!Bot.Cph.ObsIsConnected()) return new { connected = false, inputs = Array.Empty<string>() };
            string answer = Bot.Cph.ObsSendRaw("GetInputList", "{}");
            JToken list = string.IsNullOrEmpty(answer) ? null : JObject.Parse(answer).SelectToken("$..inputs");
            if (list == null) throw new InvalidValueException("OBS didn’t list its sources. Try again.");
            return new { connected = true, inputs = list.Where(i => HasSound((string)i["inputKind"])).Select(i => (string)i["inputName"]) };
        }

        static bool HasSound(string kind) => SoundKinds.Any(k => kind.StartsWith(k, StringComparison.Ordinal));
    }
}
