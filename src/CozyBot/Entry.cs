using System;
using System.Collections.Generic;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface;

namespace CozyBot
{
    // The loader finds these four methods by name. Their shape can't change without a loader change.
    public static class Entry
    {
        static Bot bot;

        public static void Start(object cph, string root, string version, int generation, int loaderVersion, string notice, Action<string> swap)
        {
            bot = new Bot((IInlineInvokeProxy)cph, root, version, loaderVersion, swap);
            bot.Start(Modules.Create);
            if (notice != null) bot.Loop.Post(() => bot.SetNotice("version", notice));
            bot.Log.Info($"Version {version} started (load {generation})");
        }

        public static bool Handle(object type, Dictionary<string, object> args) => bot.Handle((EventType)type, args);
        public static string Health() => bot.Health();
        public static void Stop() => bot?.Stop();
    }
}
