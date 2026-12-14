namespace JavaMaster.Api.Services;

/// <summary>
/// A small in-memory lockout for one username. Three failed logins inside
/// fifteen minutes lock that username for fifteen minutes, so guessing a
/// password is slow even without a shared cache. In a multi-server setup this
/// would move to a distributed store.
/// </summary>
public sealed class LoginThrottle
{
    private const int MaxFailures = 3;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    private sealed class Entry
    {
        public int Failures;
        public DateTime FirstFailureUtc;
        public DateTime LockedUntilUtc;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private DateTime _nextSweepUtc;

    public bool IsLocked(string key)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry)) return false;

            var now = DateTime.UtcNow;
            if (IsSpent(entry, now))
            {
                _entries.Remove(key);
                return false;
            }

            return entry.LockedUntilUtc > now;
        }
    }

    public void RecordFailure(string key)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (!_entries.TryGetValue(key, out var entry) || IsSpent(entry, now))
            {
                entry = new Entry { FirstFailureUtc = now };
                _entries[key] = entry;
            }

            entry.Failures++;
            if (entry.Failures >= MaxFailures)
                entry.LockedUntilUtc = now.Add(Window);

            CleanUp(now);
        }
    }

    public void Reset(string key)
    {
        lock (_gate) _entries.Remove(key);
    }

    // Nothing is left to remember: the lock has run out, or it never became a
    // lock and the counting window has closed.
    private static bool IsSpent(Entry entry, DateTime now)
    {
        if (entry.LockedUntilUtc > now) return false;
        if (entry.LockedUntilUtc != default) return true;
        return now - entry.FirstFailureUtc > Window;
    }

    private void CleanUp(DateTime now)
    {
        if (now < _nextSweepUtc) return;
        _nextSweepUtc = now.Add(SweepInterval);

        var spent = _entries.Where(pair => IsSpent(pair.Value, now))
                            .Select(pair => pair.Key)
                            .ToList();
        foreach (var key in spent) _entries.Remove(key);
    }
}
