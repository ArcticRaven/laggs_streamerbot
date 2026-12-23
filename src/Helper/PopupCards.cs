using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace CozyBot.Helper
{
    // One line of JSON from the bot, written by Popups.cs.
    sealed class CardRequest
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        public string Text { get; set; }
        public string Button { get; set; }
        public string Corner { get; set; }
        public int Screen { get; set; }
        public int SizePercent { get; set; }
        public int Seconds { get; set; }
    }

    sealed class PopupCards : ApplicationContext
    {
        const int IdleMs = 60000;
        const int SosLines = 5;
        const int FadeStepMs = 30;

        readonly List<(Card Card, string Corner)> stack = new();
        readonly List<CardRequest> sosWaiting = new();
        readonly Timer idle = new() { Interval = IdleMs };
        readonly SynchronizationContext window = new WindowsFormsSynchronizationContext();
        readonly Stream answers = Console.OpenStandardOutput();
        Card sos;

        public PopupCards()
        {
            idle.Tick += (_, _) => Environment.Exit(0);
            idle.Start();
            new Thread(ReadLines) { IsBackground = true }.Start();
        }

        void ReadLines()
        {
            var json = new JavaScriptSerializer();
            using var lines = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            while (lines.ReadLine() is string line)
            {
                var request = json.Deserialize<CardRequest>(line);
                window.Post(_ => Show(request), null);
            }
            window.Post(_ => ExitThread(), null);
        }

        void Show(CardRequest request)
        {
            idle.Stop();
            if (request.Kind == "sos") ShowSos(request);
            else ShowSmall(request);
        }

        // Screen 0 is the main one, 1 and up follow Windows' own order.
        static Screen ScreenFor(CardRequest request) =>
            Screen.AllScreens.ElementAtOrDefault(request.Screen - 1) ?? Screen.PrimaryScreen;

        void ShowSmall(CardRequest request)
        {
            var card = new Card(Card.Look.Quiet, ScreenFor(request), request.SizePercent);
            card.Write(request.Text, request.Button);
            card.Clicked += pressed =>
            {
                Answer(request.Id, pressed ? "press" : "dismiss");
                card.Close();
            };
            card.FormClosed += (_, _) =>
            {
                stack.RemoveAll(s => s.Card == card);
                Arrange();
                RestIfEmpty();
            };
            stack.Add((card, request.Corner));
            MakeRoom(card, request.Corner);
            Arrange();
            FadeAfter(card, request.Seconds);
            card.Show();
        }

        static int Gap(Card card) => card.Width / 24;

        List<Card> InPlace(Card card, string corner) =>
            stack.Where(s => s.Corner == corner && s.Card.Area == card.Area).Select(s => s.Card).ToList();

        // The oldest cards leave early when the screen is full. Their banners stay on Home.
        void MakeRoom(Card card, string corner)
        {
            List<Card> cards = InPlace(card, corner);
            while (cards.Count > 1 && cards.Sum(c => c.Height + Gap(c)) + Gap(card) > card.Area.Height)
            {
                cards[0].Close();
                cards.RemoveAt(0);
            }
        }

        void Arrange()
        {
            foreach (var place in stack.GroupBy(s => (s.Corner, s.Card.Area)))
            {
                bool left = place.Key.Corner.EndsWith("Left"), top = place.Key.Corner.StartsWith("top");
                int used = 0;
                foreach (var (card, _) in place)
                {
                    int gap = Gap(card);
                    used += gap;
                    card.Left = left ? card.Area.Left + gap : card.Area.Right - card.Width - gap;
                    card.Top = top ? card.Area.Top + used : card.Area.Bottom - used - card.Height;
                    used += card.Height;
                }
            }
        }

        static void FadeAfter(Card card, int seconds)
        {
            var timer = new Timer { Interval = seconds * 1000 };
            timer.Tick += (_, _) =>
            {
                timer.Interval = FadeStepMs;
                if (card.Opacity > 0.1) card.Opacity -= 0.08;
                else card.Close();
            };
            card.FormClosed += (_, _) => timer.Dispose();
            timer.Start();
        }

        void ShowSos(CardRequest request)
        {
            sosWaiting.Add(request);
            bool first = sos == null;
            if (first)
            {
                sos = new Card(Card.Look.Urgent, ScreenFor(request), request.SizePercent);
                sos.Clicked += _ => sos.Close();
                sos.FormClosed += (_, _) => SosSeen();
            }
            // Newest first, because a card taller than the screen loses its end.
            sos.Write(string.Join("\n\n", sosWaiting.Skip(sosWaiting.Count - SosLines).Reverse().Select(s => s.Text)), "Got it");
            sos.Center();
            if (!first) return;
            sos.Show();
            PlaySosSound();
        }

        void SosSeen()
        {
            sos = null;
            foreach (CardRequest seen in sosWaiting) Answer(seen.Id, "dismiss");
            sosWaiting.Clear();
            RestIfEmpty();
        }

        // The only sound in the project. Without a playable file the card still shows.
        static void PlaySosSound()
        {
            string file = Path.Combine(Program.Root, "assets", "sounds", "sos.wav");
            if (!File.Exists(file)) return;
            try
            {
                new SoundPlayer(file).Play();
            }
            catch (Exception e) when (e is InvalidOperationException or IOException)
            {
                // Not a plain WAV, or in use. The card matters more than the sound.
            }
        }

        void RestIfEmpty()
        {
            if (stack.Count == 0 && sos == null) idle.Start();
        }

        void Answer(string id, string action)
        {
            byte[] line = Encoding.UTF8.GetBytes($"{{\"id\":\"{id}\",\"action\":\"{action}\"}}\n");
            try
            {
                answers.Write(line, 0, line.Length);
                answers.Flush();
            }
            catch (IOException)
            {
                // The bot has gone. Its closed input ends this program.
            }
        }
    }
}
