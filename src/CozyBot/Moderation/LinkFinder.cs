using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CozyBot
{
    // Finds the sites a message links to.
    public static class LinkFinder
    {
        const RegexOptions Style = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled;
        const string Endings =
            "com|net|org|tv|gg|io|co|ly|app|dev|xyz|info|biz|ru|uk|de|fr|eu|ca|au|jp|nl|pl|se|es|br|cc|ws|fm|gl|vip|tk";
        // Also ordinary words, so a forgotten space after a full stop would look like a link. They need a / after them.
        const string WordEndings =
            "me|be|to|it|in|is|us|so|am|art|games|top|club|pro|fun|world|today|gift|gifts|page|space|website|team|" +
            "shop|store|online|site|live|stream|click|link|win|bet";

        static readonly Regex Full = new(@"\b(?:https?://|www\.)\S+", Style);
        static readonly Regex Bare = new(
            @"(?<![\w.-])(?:[\p{L}\d](?:[\p{L}\d-]*[\p{L}\d])?\.)+(?:(?:" + Endings + @")(?![\w-])|(?:" + WordEndings + @")/)", Style);
        static readonly Regex Spelled = new(@"(?<![\w-])([\w-]+)\s*[(\[]?\s*\bdot\b\s*[)\]]?\s*(com|net|org|tv|gg)\b", Style);
        // "fun game. gg" and "lag again. net is bad" are everyday chat.
        static readonly Regex Spaced = new(@"(?<![\w-])([\w-]+)(?:\s+\.\s*|\.\s+(?!net\b))(com|net|org|gg(?=/))\b", Style);

        public static List<string> SitesIn(string text)
        {
            string folded = TextForm.Fold(text).ToString();
            var sites = new List<string>();
            // Most messages have none of these, and the patterns are slow by comparison.
            if (folded.IndexOf('.') >= 0 || folded.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                foreach (Match link in Full.Matches(folded)) sites.Add(HostOf(link.Value));
                foreach (Match link in Bare.Matches(folded)) sites.Add(HostOf(link.Value));
                foreach (Match link in Spaced.Matches(folded)) sites.Add(link.Groups[1].Value + "." + link.Groups[2].Value);
            }
            if (folded.IndexOf("dot", StringComparison.Ordinal) >= 0)
                foreach (Match link in Spelled.Matches(folded)) sites.Add(link.Groups[1].Value + "." + link.Groups[2].Value);
            return sites;
        }

        // The site a browser would open, so twitch.tv@example.com counts as example.com.
        public static string HostOf(string link)
        {
            string host = link.Trim().ToLowerInvariant();
            int scheme = host.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) host = host.Substring(scheme + 3);
            int end = host.IndexOfAny(new[] { '/', '?', '#', '\\' });
            if (end >= 0) host = host.Substring(0, end);
            host = host.Substring(host.LastIndexOf('@') + 1);
            int port = host.IndexOf(':');
            if (port >= 0) host = host.Substring(0, port);
            host = host.TrimEnd('.', ',', ';', '!', ')', ']', '}', '>', '*', '"', '\'');
            foreach (string start in new[] { "www.", "m." })
                if (host.StartsWith(start, StringComparison.Ordinal)) host = host.Substring(start.Length);
            return host;
        }
    }
}
