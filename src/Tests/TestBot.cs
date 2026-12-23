using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface;
using Streamer.bot.Plugin.Interface.Model;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CozyBot.Tests
{
    // A real bot in a temporary folder, with a stand-in for Streamer.bot that records every call.
    public sealed class TestBot : IDisposable
    {
        readonly string root = Path.Combine(Path.GetTempPath(), "cozybot-test-" + Guid.NewGuid().ToString("N"));

        public TestBot(params Func<Bot, Module>[] modules) : this(null, modules) { }

        public TestBot(Action<FakeStreamerBot> prepare, params Func<Bot, Module>[] modules)
        {
            string version = Path.Combine(root, "bot", "versions", "test", "defaults");
            Copy(Path.Combine(Source(), "Defaults"), version);
            Streamerbot = new FakeStreamerBot();
            prepare?.Invoke(Streamerbot);
            Bot = new Bot((IInlineInvokeProxy)Streamerbot.GetTransparentProxy(), root, "test", 1, v => Swapped = v) { ServePanel = false };
            Bot.Start(b => modules.Select(m => m(b)));
            Settle();
        }

        public Bot Bot { get; }
        public FakeStreamerBot Streamerbot { get; }
        public string Root => root;
        public string Swapped { get; private set; }

        // Lines sent to chat so far.
        public List<string> Said => Streamerbot.Calls.Where(c => c.Name is "SendMessage" or "TwitchReplyToMessage" or "SendYouTubeMessageToLatestMonitored").Select(c => (string)c.Args[0]).ToList();

        static string Source([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), ".."));

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(to, file.Substring(from.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
        }

        // Runs work on the bot's loop thread and waits for it.
        public T On<T>(Func<T> work) => Bot.Loop.Ask(work).GetAwaiter().GetResult();
        public void On(Action work) => On(() => { work(); return true; });

        // Lets queued and background work finish.
        public void Settle()
        {
            for (int i = 0; i < 4; i++) { On(() => { }); Thread.Sleep(15); }
        }

        public void Fire(EventType type, params object[] args)
        {
            var values = new Dictionary<string, object>();
            for (int i = 0; i < args.Length; i += 2) values[(string)args[i]] = args[i + 1];
            Bot.Handle(type, values);
            Settle();
        }

        // role: 1 viewer, 2 VIP, 3 mod, 4 broadcaster. The user id is "id-" plus the name.
        public void Say(string user, string text, int role = 1, params object[] more) =>
            Fire(EventType.TwitchChatMessage, new object[]
            {
                "userId", "id-" + user.ToLowerInvariant(), "userName", user.ToLowerInvariant(), "user", user,
                "message", text, "msgId", Guid.NewGuid().ToString(), "role", role
            }.Concat(more).ToArray());

        public void GoLive() => Fire(EventType.TwitchStreamOnline, "startedAt", DateTime.UtcNow, "game", "Art", "gameId", "509660");

        public void Dispose()
        {
            Bot.Stop();
            Directory.Delete(root, true);
        }
    }

    public sealed class FakeStreamerBot : RealProxy
    {
        public sealed class Record
        {
            public string Name;
            public object[] Args;
        }

        public FakeStreamerBot() : base(typeof(IInlineInvokeProxy))
        {
            Answers["TwitchGetBroadcaster"] = _ => new TwitchUserInfo { UserId = "id-laggieo", UserLogin = "laggieo", UserName = "Laggieo" };
            Answers["TwitchGetBot"] = _ => new TwitchUserInfo { UserId = "id-cozybot", UserLogin = "cozybot", UserName = "CozyBot" };
        }

        public ConcurrentQueue<Record> Calls { get; } = new();

        // Function name to answer. Functions without one return false, 0 or null.
        public ConcurrentDictionary<string, Func<object[], object>> Answers { get; } = new();

        public override IMessage Invoke(IMessage message)
        {
            var call = (IMethodCallMessage)message;
            Calls.Enqueue(new Record { Name = call.MethodName, Args = call.Args });
            object result = null;
            Type type = ((MethodInfo)call.MethodBase).ReturnType;
            if (Answers.TryGetValue(call.MethodName, out Func<object[], object> answer)) result = answer(call.Args);
            else if (type.IsValueType && type != typeof(void)) result = Activator.CreateInstance(type);
            return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
        }
    }
}
