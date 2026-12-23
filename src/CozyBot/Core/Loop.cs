using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CozyBot
{
    // One thread runs every event, timer and panel request, so modules need no locks.
    // It sleeps until work arrives or the next timer is due.
    public sealed class Loop
    {
        readonly BlockingCollection<Action> queue = new();
        readonly List<Timer> timers = new();
        readonly Action<Exception> onError;
        Thread thread;
        volatile bool stopping;

        public Loop(Action<Exception> onError) => this.onError = onError;

        public sealed class Timer
        {
            internal DateTime Due;
            internal TimeSpan? Repeat;
            internal Action Run;
            internal bool Cancelled;
            public void Cancel() => Cancelled = true;
        }

        public bool IsCurrent => Thread.CurrentThread == thread;

        public void Start()
        {
            thread = new Thread(Work) { IsBackground = true, Name = "CozyBot" };
            thread.Start();
        }

        // Finishes what is queued, runs last on the loop thread, then ends it.
        public void Stop(Action last)
        {
            if (thread == null) { last(); return; }
            queue.Add(() => { stopping = true; last(); });
            if (!IsCurrent) thread.Join(10000);
        }

        public void Post(Action work)
        {
            if (!stopping) queue.Add(work);
        }

        public Task<T> Ask<T>(Func<T> work)
        {
            var reply = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (stopping) reply.SetCanceled();
            else queue.Add(() =>
            {
                try { reply.SetResult(work()); }
                catch (Exception e) { reply.SetException(e); }
            });
            return reply.Task;
        }

        // Slow work (Twitch, files, GitHub) runs off the loop; done runs back on it.
        public void Background<T>(Func<T> work, Action<T> done, Action<Exception> failed = null)
        {
            Task.Run(() =>
            {
                try
                {
                    T result = work();
                    if (done != null) Post(() => done(result));
                }
                catch (Exception e)
                {
                    Post(() => (failed ?? onError)(e));
                }
            });
        }

        // For panel routes that wait on something slow.
        public Task<object> Later(Func<object> work) => Task.Run(work);

        // The timer methods may only be called on the loop thread or before Start.
        public Timer Every(TimeSpan period, Action run) => Add(DateTime.UtcNow + period, period, run);
        public Timer After(TimeSpan delay, Action run) => Add(DateTime.UtcNow + delay, null, run);
        public Timer At(DateTime dueUtc, Action run) => Add(dueUtc, null, run);

        Timer Add(DateTime due, TimeSpan? repeat, Action run)
        {
            var timer = new Timer { Due = due, Repeat = repeat, Run = run };
            timers.Add(timer);
            return timer;
        }

        void Work()
        {
            while (!stopping)
            {
                if (queue.TryTake(out Action work, RunDueTimers())) Run(work);
            }
        }

        int RunDueTimers()
        {
            DateTime now = DateTime.UtcNow, next = DateTime.MaxValue;
            for (int i = 0; i < timers.Count; i++)
            {
                Timer timer = timers[i];
                if (!timer.Cancelled && timer.Due <= now)
                {
                    if (timer.Repeat is TimeSpan period) timer.Due = now + period;
                    else timer.Cancelled = true;
                    Run(timer.Run);
                }
            }
            timers.RemoveAll(t => t.Cancelled);
            foreach (Timer timer in timers)
                if (timer.Due < next) next = timer.Due;

            if (next == DateTime.MaxValue) return Timeout.Infinite;
            double wait = (next - DateTime.UtcNow).TotalMilliseconds;
            return wait <= 0 ? 0 : (int)Math.Min(wait + 1, int.MaxValue);
        }

        void Run(Action work)
        {
            try { work(); }
            catch (Exception e) { onError(e); }
        }
    }
}
