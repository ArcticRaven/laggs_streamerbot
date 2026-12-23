using System;
using System.Collections.Generic;

namespace CozyBot
{
    // What a recorded event is called on the page.
    static class Markers
    {
        static readonly Dictionary<string, string> Names = new()
        {
            ["title"] = "Title changes",
            ["category"] = "Category changes",
            ["tags"] = "Tag changes",
            ["mode"] = "Stream type changes",
            ["raid_in"] = "Raids in",
            ["raid_out"] = "Raids out",
            ["ad"] = "Ad breaks",
            ["focus_work"] = "Focus rounds starting",
            ["focus_break"] = "Breaks starting",
            ["focus_end"] = "Focus timer ending",
            ["scene"] = "Scene changes",
            ["hype_start"] = "Hype trains starting",
            ["hype_end"] = "Hype trains ending",
            ["poll"] = "Polls",
            ["shoutout"] = "Shoutouts",
            ["marker"] = "Stream markers",
            ["clip"] = "Clips",
            ["muted"] = "Bot muted",
            ["unmuted"] = "Bot unmuted",
            ["restart"] = "Bot restarts",
            ["gap"] = "Gaps in the record"
        };

        public static bool IsMarker(string kind) => Names.ContainsKey(kind);
        public static string NameOf(string kind) => Names[kind];

        // raider is null when it isn't known.
        public static string Describe(StreamEvent e, string raider) => e.Kind switch
        {
            "title" => $"Title changed to “{e.Detail}”",
            "category" => "Category changed to " + e.Detail,
            "tags" => "Tags changed to " + e.Detail,
            "mode" => "Stream type set to " + e.Detail,
            "raid_in" => $"Raid of {e.Amount}" + (raider == null ? "" : " from " + raider),
            "raid_out" => "Raid sent out",
            "ad" => $"Ad break of {e.Amount} seconds",
            "focus_work" => "Focus round started",
            "focus_break" => "Break started",
            "focus_end" => "Focus timer ended",
            "scene" => string.IsNullOrEmpty(e.Detail) ? "Scene changed" : "Scene changed to " + e.Detail,
            "hype_start" => "Hype train started",
            "hype_end" => "Hype train ended",
            "poll" => "Poll",
            "shoutout" => "Shoutout",
            "marker" => "Stream marker",
            "clip" => "Clip made",
            "muted" => "Bot muted",
            "unmuted" => "Bot unmuted",
            "restart" => "Bot restarted",
            "gap" => $"Gap of {Words.Count(e.Amount, "minute")} in the record",
            _ => throw new ArgumentException("Not a marker: " + e.Kind)
        };
    }
}
