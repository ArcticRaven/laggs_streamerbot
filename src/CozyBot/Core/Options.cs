using System;
using System.Collections.Generic;

namespace CozyBot
{
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class RangeAttribute : Attribute
    {
        public RangeAttribute(double min, double max) { Min = min; Max = max; }
        public double Min { get; }
        public double Max { get; }
    }

    // Every option in the bot with its default. data\settings.json holds only what she changed.
    // Paths are camelCase: "focus.workMinutes", "commands.so.cooldown", "moderation.links.state".
    public sealed class Options
    {
        public Dictionary<string, CommandOptions> Commands { get; set; } = new();
        public GeneralOptions General { get; set; } = new();
        public FocusOptions Focus { get; set; } = new();
        public AdOptions Ads { get; set; } = new();
        public NudgeOptions Nudges { get; set; } = new();
        public PopupOptions Popups { get; set; } = new();
        public WelcomeOptions Welcomes { get; set; } = new();
        public ThanksOptions Thanks { get; set; } = new();
        public ModerationOptions Moderation { get; set; } = new();
        public AlertOptions Alerts { get; set; } = new();
        public StatsOptions Stats { get; set; } = new();
        public YouTubeOptions YouTube { get; set; } = new();
        public PanelOptions Panel { get; set; } = new();
        public List<StreamSetup> Setups { get; set; } = new();
        public List<RedeemRule> Redeems { get; set; } = new()
        {
            new RedeemRule { Reward = "Say hi", Action = RedeemAction.Message, Text = "{user} says hi to everyone!" },
            new RedeemRule { Reward = "Spotlight", Action = RedeemAction.Alert, Text = "{user} is in the spotlight" },
            new RedeemRule { Reward = "Stretch break", Action = RedeemAction.Popup, Text = "{user} asks you to stretch" }
        };
        public List<SceneRule> Scenes { get; set; } = new();
    }

    public sealed class CommandOptions
    {
        public bool On { get; set; } = true;
        public Roles Roles { get; set; } = Roles.Everyone;
        [Range(0, 3600)] public int Cooldown { get; set; }
        [Range(0, 3600)] public int UserCooldown { get; set; }
        public List<string> Aliases { get; set; } = new();
    }

    public sealed class GeneralOptions
    {
        public bool UseBotAccount { get; set; } = true;
        public List<string> StreamTypes { get; set; } = new() { "Craft", "Coworking", "Games" };
        public Dictionary<string, string> TypeByCategory { get; set; } = new();
        [Range(1, 50)] public int RegularStreams { get; set; } = 6;
        [Range(1, 60)] public int AttendMinutes { get; set; } = 5;
        [Range(30, 1800)] public int PollSeconds { get; set; } = 120;
    }

    public sealed class FocusOptions
    {
        [Range(5, 180)] public int WorkMinutes { get; set; } = 45;
        [Range(1, 60)] public int BreakMinutes { get; set; } = 15;
        [Range(0, 12)] public int Rounds { get; set; }
        public bool PingJoined { get; set; } = true;
        public bool PauseReminders { get; set; } = true;
        public bool ClearTasksOnStream { get; set; } = true;
    }

    public sealed class AdOptions
    {
        public bool Before { get; set; } = true;
        [Range(1, 5)] public int BeforeMinutes { get; set; } = 2;
        public bool Start { get; set; } = true;
        public bool After { get; set; } = true;
    }

    public sealed class NudgeOptions
    {
        public bool SameTitle { get; set; } = true;
        public bool StaleInfo { get; set; } = true;
        [Range(1, 12)] public int StaleHours { get; set; } = 2;
        public bool Ads { get; set; } = true;
        [Range(1, 5)] public int AdMinutes { get; set; } = 2;
        public bool Break { get; set; } = true;
        [Range(15, 600)] public int BreakAfterMinutes { get; set; } = 120;
        [Range(15, 600)] public int BreakRepeatMinutes { get; set; } = 60;
        public bool MicMuted { get; set; } = true;
        public string MicSource { get; set; } = "";
        [Range(10, 900)] public int MicSeconds { get; set; } = 60;
        public bool Raid { get; set; } = true;
        public bool FollowBots { get; set; } = true;
        public bool RepeatOffender { get; set; } = true;
        [Range(1, 60)] public int MinGapMinutes { get; set; } = 3;
    }

    public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }

    public sealed class PopupOptions
    {
        public Corner Corner { get; set; } = Corner.TopRight;
        [Range(0, 8)] public int Screen { get; set; }
        [Range(80, 200)] public int SizePercent { get; set; } = 100;
        [Range(5, 60)] public int Seconds { get; set; } = 12;
    }

    public sealed class WelcomeOptions
    {
        public bool FirstTime { get; set; } = true;
        public bool Regulars { get; set; } = true;
        [Range(1, 20)] public int MaxPerFiveMinutes { get; set; } = 4;
    }

    public sealed class ThanksOptions
    {
        [Range(1, 20)] public int MaxPerMinute { get; set; } = 6;
        [Range(1, 10000)] public int MinBits { get; set; } = 1;
        public bool ShoutoutRaiders { get; set; } = true;
    }

    public enum FilterState { Off, Watch, Delete }
    public enum FilterScope { Always, Live, FirstTimers }

    public class FilterOptions
    {
        public FilterState State { get; set; }
        public Roles Exempt { get; set; } = Roles.Sub | Roles.Vip | Roles.Mod | Roles.Editor;
        public List<string> ExemptPeople { get; set; } = new();
        public FilterScope Scope { get; set; }
        [Range(0, 86400)] public int TimeoutSeconds { get; set; }
        public bool Note { get; set; }
    }

    public sealed class LinkFilterOptions : FilterOptions
    {
        public List<string> AllowedSites { get; set; } = new() { "twitch.tv", "clips.twitch.tv" };
        [Range(10, 600)] public int PermitSeconds { get; set; } = 60;
    }

    public sealed class CapsFilterOptions : FilterOptions
    {
        [Range(30, 100)] public int Percent { get; set; } = 70;
        [Range(5, 200)] public int MinLetters { get; set; } = 15;
    }

    public sealed class RepeatFilterOptions : FilterOptions
    {
        [Range(2, 20)] public int Times { get; set; } = 3;
        [Range(5, 600)] public int Seconds { get; set; } = 30;
    }

    public sealed class SymbolFilterOptions : FilterOptions
    {
        [Range(20, 100)] public int Percent { get; set; } = 60;
        [Range(5, 200)] public int MinLength { get; set; } = 15;
    }

    public sealed class EmoteFilterOptions : FilterOptions
    {
        [Range(1, 100)] public int Max { get; set; } = 12;
    }

    public sealed class ModerationOptions
    {
        public LinkFilterOptions Links { get; set; } = new() { State = FilterState.Delete, Note = true };
        public CapsFilterOptions Caps { get; set; } = new();
        public RepeatFilterOptions Repeats { get; set; } = new();
        public SymbolFilterOptions Symbols { get; set; } = new();
        public EmoteFilterOptions Emotes { get; set; } = new();
        public bool KeepText { get; set; } = true;
    }

    public sealed class AlertStyle
    {
        public bool On { get; set; } = true;
        public string Image { get; set; } = "";
        [Range(2, 30)] public int Seconds { get; set; } = 6;
        public string Position { get; set; } = "top";
        // Empty means her handwriting.
        public string Font { get; set; } = "";
        [Range(12, 120)] public int TextSize { get; set; } = 42;
        public string Color { get; set; } = "#ffffff";
        [Range(0, 100000)] public int Minimum { get; set; }
    }

    public sealed class AlertOptions
    {
        public AlertStyle Follow { get; set; } = new();
        public AlertStyle Sub { get; set; } = new();
        public AlertStyle Resub { get; set; } = new();
        public AlertStyle Gift { get; set; } = new();
        public AlertStyle GiftBomb { get; set; } = new();
        public AlertStyle Bits { get; set; } = new();
        public AlertStyle Raid { get; set; } = new();
        public AlertStyle Redeem { get; set; } = new();
    }

    public sealed class StatsOptions
    {
        [Range(30, 3650)] public int Days { get; set; } = 180;
        public bool RaidAdjusted { get; set; } = true;
        public List<PlannedStream> Plan { get; set; } = new();
        public List<string> DismissedSuggestions { get; set; } = new();
    }

    public sealed class PlannedStream
    {
        public DayOfWeek Day { get; set; }
        [Range(0, 1439)] public int StartMinute { get; set; }
        [Range(15, 1440)] public int LengthMinutes { get; set; } = 180;
        public string Type { get; set; } = "";
        public string Note { get; set; } = "";
    }

    public sealed class YouTubeOptions
    {
        public bool MirrorTitle { get; set; }
        public bool Thank { get; set; } = true;
    }

    public enum DateLanguage { English, AmericanEnglish, Dutch, French, German, Italian, Portuguese, Spanish }

    public sealed class PanelOptions
    {
        public bool PasswordOn { get; set; }
        public string PasswordHash { get; set; } = "";
        public bool HideNumbers { get; set; }
        public bool Clock24 { get; set; }
        public DateLanguage DateLanguage { get; set; } = DateLanguage.AmericanEnglish;
        public List<string> FirstSteps { get; set; } = new();
        public bool FirstStepsHidden { get; set; }
        public List<PinnedCategory> PinnedCategories { get; set; } = new();
    }

    public sealed class PinnedCategory
    {
        public string Name { get; set; } = "";
        public string Id { get; set; } = "";
    }

    public sealed class StreamSetup
    {
        public string Name { get; set; } = "";
        public string Title { get; set; } = "";
        public string Category { get; set; } = "";
        public List<string> Tags { get; set; } = new();
        public string Type { get; set; } = "";
    }

    public enum RedeemAction { Message, Alert, Popup, Break }

    public sealed class RedeemRule
    {
        public bool On { get; set; }
        public string Reward { get; set; } = "";
        public RedeemAction Action { get; set; }
        public string Text { get; set; } = "";
    }

    public enum SceneTrigger { FocusBreak, FocusWork, FocusEnd, AdStart, AdEnd, SceneLive }

    public sealed class SceneRule
    {
        public bool On { get; set; }
        public SceneTrigger When { get; set; }
        public string Scene { get; set; } = "";
        [Range(1, 600)] public int Minutes { get; set; } = 10;
    }
}
