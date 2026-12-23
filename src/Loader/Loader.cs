// Pasted into the one C# step of Streamer.bot's CozyBot action. Bot logic belongs in CozyBot.dll,
// because changing this file means a manual import on her PC.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

public class CPHInline
{
    public const int LoaderVersion = 1;

    const int HealthTimeoutMs = 20000;
    const int TurnTimeoutMs = 25000;
    const int EarlyWatchMinutes = 10;
    const int EarlyWatchMinEvents = 10;

    sealed class Copy
    {
        public string Version;
        public Func<object, Dictionary<string, object>, bool> Handle;
        public Action Stop;
        public Func<string> Health;
    }

    readonly object gate = new object();
    string root;
    volatile Copy running;
    string lastGood;
    int generation;
    DateTime retryAfter;

    DateTime watchUntil;
    string watchFallback;
    int watchEvents;
    int watchErrors;

    // Streamer.bot can load this code twice at start, in two app domains that can't see each other.
    // Only the copy holding the turn runs the bot. A copy that receives an event asks for the turn.
    Semaphore turn;
    EventWaitHandle giveUp;
    RegisteredWaitHandle waiting;

    public void Init()
    {
        root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
        string name = "Local\\CozyBot-" + Process.GetCurrentProcess().Id;
        turn = new Semaphore(1, 1, name);
        giveUp = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-give-up");
        EnsureStarted(false);
    }

    public void Dispose()
    {
        GiveUpTurn();
    }

    public bool Execute()
    {
        Copy bot = running ?? EnsureStarted(true);
        if (bot == null) return true;

        bool ok;
        try { ok = bot.Handle(CPH.GetEventType(), args); }
        catch (Exception e)
        {
            CPH.LogError("CozyBot: event failed: " + e);
            ok = false;
        }
        if (watchFallback != null) WatchNewVersion(ok);
        return true;
    }

    Copy EnsureStarted(bool takeTurn)
    {
        lock (gate)
        {
            if (running != null || DateTime.UtcNow < retryAfter) return running;
            // A swap that left nothing running still holds the turn.
            if (waiting == null && !turn.WaitOne(0))
            {
                if (!takeTurn) return null;
                giveUp.Set();
                if (!turn.WaitOne(TurnTimeoutMs))
                {
                    retryAfter = DateTime.UtcNow.AddSeconds(30);
                    return null;
                }
            }
            giveUp.Reset();
            string wanted = ReadLine("current.txt");
            string previous = ReadLine("previous.txt");
            if (!TryStart(wanted, null) && previous != wanted)
                TryStart(previous, "Version " + wanted + " did not start, so " + previous + " is running.");
            if (running == null)
            {
                retryAfter = DateTime.UtcNow.AddSeconds(30);
                if (waiting != null) waiting.Unregister(null);
                waiting = null;
                turn.Release();
            }
            else if (waiting == null) waiting = ThreadPool.RegisterWaitForSingleObject(giveUp, (state, timedOut) => GiveUpTurn(), null, Timeout.Infinite, true);
            return running;
        }
    }

    void GiveUpTurn()
    {
        lock (gate)
        {
            if (waiting == null) return;
            waiting.Unregister(null);
            waiting = null;
            StopRunning();
            turn.Release();
        }
    }

    // Called by the bot on its own thread, so the old copy can finish answering the panel first.
    void Swap(string version)
    {
        new Thread(() =>
        {
            Thread.Sleep(500);
            lock (gate)
            {
                string old = running != null ? running.Version : lastGood;
                StopRunning();
                if (TryStart(version, null))
                {
                    if (version == old) return;
                    WriteLine("previous.txt", old);
                    WriteLine("current.txt", version);
                    watchEvents = watchErrors = 0;
                    watchUntil = DateTime.UtcNow.AddMinutes(EarlyWatchMinutes);
                    watchFallback = old;
                }
                else TryStart(old, "The update to " + version + " didn't work, so you're back on " + old + ". Nothing was lost.");
            }
        }) { IsBackground = true, Name = "CozyBot swap" }.Start();
    }

    void WatchNewVersion(bool ok)
    {
        int events = Interlocked.Increment(ref watchEvents);
        int errors = ok ? watchErrors : Interlocked.Increment(ref watchErrors);
        string fallback = watchFallback;
        if (fallback == null) return;
        if (DateTime.UtcNow > watchUntil) { watchFallback = null; return; }
        if (events < EarlyWatchMinEvents || errors * 2 <= events) return;

        watchFallback = null;
        CPH.LogError("CozyBot: new version is failing, going back to " + fallback);
        new Thread(() =>
        {
            lock (gate)
            {
                StopRunning();
                if (TryStart(fallback, "The new version kept failing, so you're back on " + fallback + "."))
                    WriteLine("current.txt", fallback);
            }
        }) { IsBackground = true }.Start();
    }

    bool TryStart(string version, string notice)
    {
        if (string.IsNullOrEmpty(version)) return false;
        string file = Path.Combine(root, "bot", "versions", version, "CozyBot.dll");
        try
        {
            Type entry = Assembly.Load(File.ReadAllBytes(file)).GetType("CozyBot.Entry", true);
            var copy = new Copy
            {
                Version = version,
                Handle = Bind<Func<object, Dictionary<string, object>, bool>>(entry, "Handle"),
                Stop = Bind<Action>(entry, "Stop"),
                Health = Bind<Func<string>>(entry, "Health")
            };
            var start = Bind<Action<object, string, string, int, int, string, Action<string>>>(entry, "Start");
            try { start(CPH, root, version, ++generation, LoaderVersion, notice, Swap); }
            catch { copy.Stop(); throw; }

            string problem = WaitForHealth(copy);
            if (problem != null)
            {
                copy.Stop();
                throw new InvalidOperationException(problem);
            }
            running = copy;
            lastGood = version;
            CPH.LogInfo("CozyBot: version " + version + " is running");
            return true;
        }
        catch (Exception e)
        {
            CPH.LogError("CozyBot: version " + version + " did not start: " + e);
            return false;
        }
    }

    // Health returns null when ready, or what it is still waiting for.
    static string WaitForHealth(Copy copy)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(HealthTimeoutMs);
        string waiting;
        while ((waiting = copy.Health()) != null && DateTime.UtcNow < deadline) Thread.Sleep(200);
        return waiting;
    }

    void StopRunning()
    {
        Copy bot = running;
        running = null;
        if (bot == null) return;
        try { bot.Stop(); }
        catch (Exception e) { CPH.LogError("CozyBot: stop failed: " + e); }
    }

    static T Bind<T>(Type entry, string method) where T : class
    {
        return (T)(object)Delegate.CreateDelegate(typeof(T), entry, method);
    }

    string ReadLine(string name)
    {
        string path = Path.Combine(root, "bot", name);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }

    // Runs on threads of its own, where an exception would end Streamer.bot.
    void WriteLine(string name, string value)
    {
        string path = Path.Combine(root, "bot", name);
        try
        {
            File.WriteAllText(path + ".new", value, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(path + ".new", path, null);
            else File.Move(path + ".new", path);
        }
        catch (IOException e) { CPH.LogError("CozyBot: " + name + " was not written: " + e); }
        catch (UnauthorizedAccessException e) { CPH.LogError("CozyBot: " + name + " was not written: " + e); }
    }
}
