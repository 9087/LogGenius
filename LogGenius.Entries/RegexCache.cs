using System.Text.RegularExpressions;

namespace LogGenius.Modules.Entries;

internal static class RegexCache
{
    private const int Capacity = 64;
    private static readonly Dictionary<(string, bool), Regex?> Items = new();
    private static readonly LinkedList<(string, bool)> Recent = new();

    public static Regex? Get(string pattern, bool sensitive)
    {
        var key = (pattern, sensitive);
        lock (Items)
        {
            if (Items.TryGetValue(key, out var cached))
            {
                Recent.Remove(key);
                Recent.AddFirst(key);
                return cached;
            }
            pattern = pattern.TrimStart('|');
            while (pattern.EndsWith('|') && !pattern.EndsWith(@"\|"))
                pattern = pattern[..^1];

            Regex? regex = null;
            try
            {
                if (pattern.Length > 0)
                    regex = new Regex(pattern, sensitive ? RegexOptions.None : RegexOptions.IgnoreCase,
                        TimeSpan.FromMilliseconds(100));
            }
            catch (RegexParseException) { /* Cache invalid expressions while editing. */ }
            if (Items.Count == Capacity)
            {
                Items.Remove(Recent.Last!.Value);
                Recent.RemoveLast();
            }
            Recent.AddFirst(key);
            return Items[key] = regex;
        }
    }
}
