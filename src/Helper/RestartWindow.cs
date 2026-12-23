using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace CozyBot.Helper
{
    static class RestartWindow
    {
        const int GoodNewsMs = 8000;

        public static void Run()
        {
            // Two restarts at once could start Streamer.bot twice.
            using var only = new Mutex(true, "CozyBotHelper restart", out bool first);
            if (!first) return;

            var card = new Card(Card.Look.Quiet, Screen.PrimaryScreen, 120);
            bool finished = false;
            void Show(string text, string button)
            {
                card.Write(text, button);
                card.Center();
            }
            card.Clicked += _ => { if (finished) card.Close(); };
            card.Load += async (_, _) =>
            {
                var progress = new Progress<string>(text => { if (!finished) Show(text, null); });
                bool good = false;
                string result;
                try
                {
                    (good, result) = await Task.Run(() => new Restart(progress).Run());
                }
                catch (Exception e)
                {
                    // This window is the only place she can learn that it failed.
                    result = "The restart didn’t work. " + e.Message;
                }
                finished = true;
                // She may try again while this card is open. Releasing is not enough: the name has to be free.
                only.Dispose();
                Show(result, "Close");
                if (good) CloseLater(card);
            };
            Show("Restarting Streamer.bot…", null);
            Application.Run(card);
        }

        static void CloseLater(Card card)
        {
            var timer = new Timer { Interval = GoodNewsMs };
            timer.Tick += (_, _) => card.Close();
            timer.Start();
        }
    }
}
