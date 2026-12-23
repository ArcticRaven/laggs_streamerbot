using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CozyBot
{
    // !endstream, for people Laggieo picked one by one.
    public sealed class EmergencyStop : Module
    {
        static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(30);
        static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(250);
        // OBS can take a while to let go of a stream, for example with a stream delay.
        const int Checks = 60;

        readonly Dictionary<string, DateTime> asked = new();
        bool stopping;

        public EmergencyStop(Bot bot) : base(bot) { }

        string Streamer => Bot.Twitch.Broadcaster?.Name ?? "Laggieo";

        public override void Start()
        {
            Command command = Bot.Router.Add("endstream", "Laggieo", "Ends the stream in an emergency. Only for people you allow by name.",
                Roles.Streamer, 0, 0, OnEndStream);
            command.RoleLocked = true;
            command.Only = Bot.People.MayEndStream;
        }

        void OnEndStream(Call call)
        {
            string[] words = call.Words;
            string word = words.Length == 0 ? "" : words[0].ToLowerInvariant();
            if (word == "allow" || word == "remove" || word == "list")
            {
                if (!call.Message.Is(Roles.Streamer)) return;
                if (word == "list") List(call.Message);
                else if (words.Length < 2) Tell(call.Message, "endstreamHelp");
                else if (word == "allow") Allow(call, words[1]);
                else Remove(call, words[1]);
                return;
            }

            string key = call.Message.ViewerKey;
            bool inTime = asked.TryGetValue(key, out DateTime until) && until > DateTime.UtcNow;
            if (!inTime || word.TrimEnd('!', '.') != "yes")
            {
                asked[key] = DateTime.UtcNow + ConfirmTime;
                Tell(call.Message, "endstreamAsk", "user", call.Message.Name, "streamer", Streamer);
                return;
            }
            asked.Remove(key);
            if (!stopping) CheckObs(call.Message);
        }

        void CheckObs(ChatMessage by)
        {
            stopping = true;
            Bot.Loop.Background(() =>
            {
                if (!Bot.Cph.ObsIsConnected()) return "endstreamNoObs";
                return Bot.Cph.ObsIsStreaming() ? null : "endstreamNotStreaming";
            }, problem =>
            {
                if (problem != null) { Report(by, problem, problem == "endstreamNoObs"); return; }
                Bot.Live.Record("emergency_stop", by.ViewerKey);
                StopObs(by);
            }, e => Unsure(by, e));
        }

        void StopObs(ChatMessage by) => Bot.Loop.Background(() =>
        {
            Bot.Cph.ObsStopStreaming();
            for (int i = 0; i < Checks; i++)
            {
                Thread.Sleep(CheckEvery);
                if (!Bot.Cph.ObsIsStreaming()) return true;
            }
            return false;
        }, stopped => Report(by, stopped ? "endstreamDone" : "endstreamStillOn", true), e => Unsure(by, e));

        void Unsure(ChatMessage by, Exception e)
        {
            Bot.Log.Error("Ending the stream failed", e);
            Report(by, "endstreamUnsure", true);
        }

        void Report(ChatMessage by, string key, bool tellHer)
        {
            stopping = false;
            Tell(by, key, "user", by.Name, "streamer", Streamer);
            if (!tellHer) return;
            string card = Bot.Wording.Pick(key == "endstreamDone" ? "endstreamCard" : "endstreamFailedCard", Platform.Twitch, "user", by.Name);
            Bot.Popups.Answer(card ?? by.Name + " used !endstream.");
        }

        void Allow(Call call, string login) => call.WithPerson(Bot, login, person =>
        {
            bool added = Bot.People.SetEnder(Viewer.KeyFor(Platform.Twitch, person.Id), person.Name, true);
            Tell(call.Message, added ? "endstreamAllowed" : "endstreamAlready", "target", person.Name);
        });

        // A name on the list is taken off even if the account is gone from Twitch.
        void Remove(Call call, string login)
        {
            string name = login.TrimStart('@');
            string key = Bot.People.Enders.FirstOrDefault(p => p.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key;
            if (key != null) TakeOff(call.Message, key, Bot.People.Enders[key]);
            else call.WithPerson(Bot, login, person => TakeOff(call.Message, Viewer.KeyFor(Platform.Twitch, person.Id), person.Name));
        }

        void TakeOff(ChatMessage her, string key, string name)
        {
            bool removed = Bot.People.SetEnder(key, name, false);
            asked.Remove(key);
            Tell(her, removed ? "endstreamRemoved" : "endstreamNotListed", "target", name);
        }

        void List(ChatMessage her)
        {
            if (Bot.People.Enders.Count == 0) Tell(her, "endstreamListEmpty");
            else Tell(her, "endstreamList", "names", Words.List(Bot.People.Enders.Values));
        }

        // The people allowed here may have no other role, and their answers must come through while the bot is muted.
        void Tell(ChatMessage to, string key, params string[] values)
        {
            if (Bot.Wording.Pick(key, to.Platform, values) is string text) Chat.Send(to.Platform, text, Voice.Tool, to.Id);
        }
    }
}
