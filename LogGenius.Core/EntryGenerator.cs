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

        public List<Entry> Push(Memory<char> Buffer, int Length)
        {
            List<Entry> entries = new();
            foreach (char ch in Buffer.Span[..Length])
            {
                if (SkipLf)
                {
                    SkipLf = false;
                    if (ch == LF)
                        continue;
                }
                if (ch == CR || ch == LF)
                {
                    entries.Add(new Entry(LineBuilder.ToString()));
                    LineBuilder.Clear();
                    SkipLf = ch == CR;
                }
                else
                {
                    LineBuilder.Append(ch);
                }
            }
            if (!LastFinished)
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
