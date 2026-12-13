using LogGenius.Core;
using System.Text.RegularExpressions;

namespace LogGenius.Modules.Entries;

internal sealed class EntryMatchingState
{
    private readonly Regex? regex;
    private volatile bool timedOut;
    public string FilterPattern { get; }
    public bool IsCaseSensitive { get; }
    public bool IsRegex { get; }
    public bool TimedOut => timedOut;

    public EntryMatchingState(string pattern, bool sensitive, bool useRegex)
    {
        FilterPattern = pattern;
        IsCaseSensitive = sensitive;
        IsRegex = useRegex;
        if (useRegex)
            regex = RegexCache.Get(pattern, sensitive);
    }

    public bool Matches(string text)
    {
        if (string.IsNullOrEmpty(FilterPattern) || timedOut)
            return false;
        if (!IsRegex)
            return text.Contains(FilterPattern, IsCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        try
        {
            return regex?.IsMatch(text) == true;
        }
        catch (RegexMatchTimeoutException)
        {
            timedOut = true;
            return false;
        }
    }
}

internal sealed class EntryMatchingMetaData
{
    public EntryMatchingMetaData() { }
    public EntryMatchingState? State;
    public bool Result;

    public bool Test(Entry entry, EntryMatchingState state)
    {
        if (State != state)
        {
            Result = state.Matches(entry.Text);
            State = state;
        }
        return Result;
    }
}
