using System.Text;

namespace LogGenius.Core
{
    public class EntryGenerator
    {
        private StringBuilder LineBuilder = new();

        public static char CR = '\r';
        public static char LF = '\n';

        public bool LastFinished => LineBuilder.Length == 0;

        private bool SkipLf;

        public List<Entry> Push(Memory<char> Buffer, int Length, bool includePreview = true)
        {
            List<Entry> entries = new();
            var remaining = Buffer.Span[..Length];
            if (SkipLf && !remaining.IsEmpty)
            {
                if (remaining[0] == LF)
                    remaining = remaining[1..];
                SkipLf = false;
            }

            while (!remaining.IsEmpty)
            {
                int end = remaining.IndexOfAny(CR, LF);
                if (end < 0)
                {
                    LineBuilder.Append(remaining);
                    break;
                }

                var line = remaining[..end];
                if (LineBuilder.Length == 0)
                    entries.Add(new Entry(line.ToString()));
                else
                {
                    LineBuilder.Append(line);
                    entries.Add(new Entry(LineBuilder.ToString()));
                    LineBuilder.Clear();
                }

                bool cr = remaining[end] == CR;
                remaining = remaining[(end + 1)..];
                SkipLf = cr && remaining.IsEmpty;
                if (cr && !remaining.IsEmpty && remaining[0] == LF)
                    remaining = remaining[1..];
            }
            if (includePreview && !LastFinished)
                entries.Add(new Entry(LineBuilder.ToString()));
            return entries;
        }

        public void Clear()
        {
            SkipLf = false;
            LineBuilder.Clear();
        }
    }
}
