using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    // Copies of her data, and the tool that clears old data.
    public sealed class Backups : Module
    {
        public Backups(Bot bot) : base(bot) { }

        public override void Start()
        {
            Bot.Web.Get("backups", r => State());
            Bot.Web.Post("backups/create", r => { Create(); return State(); });
            Bot.Web.Post("backups/restore", r => { Restore((string)r.Data["name"], (string)r.Data["confirm"]); return State(); });
            Bot.Web.Post("backups/delete", r => { Delete(r.Data["names"]?.ToObject<List<string>>() ?? new()); return State(); });
            Bot.Web.Post("purge/preview", r => Preview(Choice(r.Data)));
            Bot.Web.Post("purge", r => Purge(Choice(r.Data), (string)r.Data["confirm"]));
        }

        static PurgeChoice Choice(JObject data) => data.ToObject<PurgeChoice>(Json.Serializer);

        internal object State() => new { sizeBytes = Store.SizeBytes, copies = Store.Copies(), live = Bot.Live.IsLive };

        internal void Create()
        {
            Bot.Viewers.Save();
            Store.Backup("manual");
        }

        // The bot starts again to read the copy, so nothing still in memory can overwrite it.
        internal void Restore(string name, string typed)
        {
            RefuseWhileLive("restore a copy");
            if (typed != "RESTORE") throw new InvalidValueException("Type RESTORE to confirm.");
            CheckName(name);
            string problem = Store.ProblemWith(name);
            if (problem != null) throw new InvalidValueException(problem);
            Store.ChooseCopy(name);
            Bot.SwapTo(Bot.Version);
        }

        internal void Delete(List<string> names)
        {
            names.ForEach(CheckName);
            names.Distinct().ToList().ForEach(Store.DeleteCopy);
        }

        void CheckName(string name)
        {
            if (Store.Copies().All(c => c.Name != name)) throw new InvalidValueException("That copy isn’t there any more.");
        }

        internal (int People, int Rows) Count(PurgeChoice choice)
        {
            Bot.Viewers.Save();
            return CozyBot.Purge.Run(Bot, choice, false);
        }

        object Preview(PurgeChoice choice)
        {
            (int people, int rows) = Count(choice);
            return new { people, rows, sizeBytes = Store.SizeBytes };
        }

        // Copies made up to now still hold what was removed, this one included. The panel offers to delete them.
        internal object Purge(PurgeChoice choice, string typed)
        {
            RefuseWhileLive("clear old data");
            if (typed != "PURGE") throw new InvalidValueException("Type PURGE to confirm.");
            Count(choice);
            long before = Store.SizeBytes;
            Store.Backup("before-purge");
            (int people, int rows) = CozyBot.Purge.Run(Bot, choice, true);
            Bot.Viewers.Forget();
            Store.Compact();
            Bot.Log.Info($"Purge {choice.What}: {people} people, {rows} rows");
            Bot.Web.Push("people", null);
            return new { people, rows, bytesBefore = before, sizeBytes = Store.SizeBytes, copiesWithOldData = Store.Copies() };
        }

        void RefuseWhileLive(string what)
        {
            if (Bot.Live.IsLive) throw new InvalidValueException("You’re live. You can " + what + " after the stream.");
        }
    }
}
