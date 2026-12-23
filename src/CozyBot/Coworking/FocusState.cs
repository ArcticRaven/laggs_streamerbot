using System;
using Newtonsoft.Json;

namespace CozyBot
{
    public enum FocusPhase { None, Work, Break }

    // Kept under one name in the database, so the timer picks up after a restart.
    public sealed class FocusState
    {
        public const string Key = "focus";

        public FocusPhase Phase { get; set; }
        public int Round { get; set; }
        // 0 means until stopped.
        public int Rounds { get; set; }
        // 0 for a single break without a timer around it.
        public int WorkMinutes { get; set; }
        public int BreakMinutes { get; set; }
        public DateTime PhaseEndsUtc { get; set; }
        public int? PausedSeconds { get; set; }
        // The stream it last ran in. 0 when it only ran offline.
        public int StreamId { get; set; }

        [JsonIgnore] public bool Paused => PausedSeconds != null;
        [JsonIgnore] public bool Working => Phase == FocusPhase.Work && !Paused;
        [JsonIgnore] public bool SingleBreak => WorkMinutes == 0;
        [JsonIgnore] public bool LastRound => Rounds > 0 && Round >= Rounds;
        [JsonIgnore] public TimeSpan Left => PausedSeconds is int seconds ? TimeSpan.FromSeconds(seconds) : PhaseEndsUtc - DateTime.UtcNow;
    }

    public sealed class Joiner
    {
        public string Name { get; set; }
        public DateTime Utc { get; set; }
    }
}
