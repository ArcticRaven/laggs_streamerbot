using System.Collections.Generic;
using System.Text;

namespace CozyBot
{
    // Reads just enough of a WebM file to list its tracks. The file is nested elements: id, size, content.
    static class WebM
    {
        const long Header = 0x1A45DFA3;
        const long DocType = 0x4282;
        const long Segment = 0x18538067;
        const long Tracks = 0x1654AE6B;
        const long TrackEntry = 0xAE;
        const long TrackType = 0x83;
        const int Video = 1;
        const int Audio = 2;

        public static bool Is(byte[] file)
        {
            if (file.Length < 4 || file[0] != 0x1A || file[1] != 0x45 || file[2] != 0xDF || file[3] != 0xA3) return false;
            foreach (var top in Children(file, 0, file.Length))
            {
                if (top.Id != Header) return false;
                foreach (var field in Children(file, top.From, top.To))
                    if (field.Id == DocType) return Encoding.ASCII.GetString(file, field.From, field.To - field.From).TrimEnd('\0') == "webm";
                return false;
            }
            return false;
        }

        public static bool HasSound(byte[] file)
        {
            bool video = false;
            foreach (var top in Children(file, 0, file.Length))
            {
                if (top.Id != Segment) continue;
                foreach (var part in Children(file, top.From, top.To))
                {
                    if (part.Id != Tracks) continue;
                    foreach (var track in Children(file, part.From, part.To))
                    {
                        if (track.Id != TrackEntry) continue;
                        int type = TypeOf(file, track.From, track.To);
                        if (type == Audio) return true;
                        video |= type == Video;
                    }
                }
            }
            return video ? false : throw Unreadable();
        }

        static int TypeOf(byte[] file, int from, int to)
        {
            foreach (var field in Children(file, from, to))
            {
                if (field.Id != TrackType) continue;
                int type = 0;
                for (int i = field.From; i < field.To; i++) type = type << 8 | file[i];
                return type;
            }
            throw Unreadable();
        }

        static IEnumerable<(long Id, int From, int To)> Children(byte[] file, int from, int to)
        {
            while (from < to)
            {
                long id = ReadNumber(file, ref from, to, true);
                long size = ReadNumber(file, ref from, to, false);
                // Live recordings leave the size open, and a cut-off file claims more than it has.
                int end = size < 0 || size > to - from ? to : from + (int)size;
                yield return (id, from, end);
                from = end;
            }
        }

        // The leading zero bits of the first byte give the length. An id keeps the marker bit after them,
        // a size drops it. A size of all ones means unknown, returned as -1.
        static long ReadNumber(byte[] file, ref int at, int to, bool keepMarker)
        {
            int first = file[at++], length = 1, marker = 0x80;
            while (marker > 0 && (first & marker) == 0) { marker >>= 1; length++; }
            if (marker == 0 || at + length - 1 > to) throw Unreadable();
            long value = keepMarker ? first : first & (marker - 1);
            bool allOnes = (first & (marker - 1)) == marker - 1;
            for (int i = 1; i < length; i++)
            {
                allOnes &= file[at] == 0xFF;
                value = value << 8 | file[at++];
            }
            return allOnes && !keepMarker ? -1 : value;
        }

        static InvalidValueException Unreadable() => new("That video couldn’t be read. Try saving it as WebM again.");
    }
}
