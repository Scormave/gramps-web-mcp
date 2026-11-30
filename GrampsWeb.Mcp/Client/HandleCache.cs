namespace GrampsWeb.Mcp.Client;

/// <summary>Bounded cache of successful Gramps ID lookups, shared across tool calls.</summary>
public sealed class HandleCache
{
    internal static HandleCache Shared { get; } = new(1024, TimeProvider.System);
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

    private readonly int _capacity;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _handles = new();
    private readonly Queue<(string Key, long Timestamp)> _insertionOrder = new();
    private readonly Dictionary<string, Lazy<Task<string?>>> _pending = new();

    internal HandleCache(int capacity, TimeProvider clock)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _clock = clock;
    }

    /// <summary>Builds a cache scope key from API URL and tree ID.</summary>
    public static string BuildScopeKey(string apiUrl, string treeId) =>
        $"{apiUrl.TrimEnd('/')}|{treeId}";

    /// <summary>Builds a full cache key from the scope and case-sensitive Gramps ID.</summary>
    public static string BuildCacheKey(string scopeKey, string grampsId) =>
        $"{scopeKey}|{grampsId}";

    internal Task<string?> GetOrResolveAsync(string key, Func<Task<string?>> lookup)
    {
        Lazy<Task<string?>> read;
        lock (_gate)
        {
            while (_insertionOrder.TryPeek(out var oldest) && _clock.GetElapsedTime(oldest.Timestamp) >= CacheTtl)
                RemoveOldest();

            if (_handles.TryGetValue(key, out var handle))
                return Task.FromResult<string?>(handle);

            if (!_pending.TryGetValue(key, out read!))
            {
                read = new(() => ResolveAsync(key, lookup));
                _pending.Add(key, read);
            }
        }

        // Start or join the lookup outside the lock so other IDs can resolve independently.
        return read.Value;
    }

    private async Task<string?> ResolveAsync(string key, Func<Task<string?>> lookup)
    {
        string? handle = null;
        try
        {
            handle = await lookup().ConfigureAwait(false);
            return handle;
        }
        finally
        {
            lock (_gate)
            {
                _pending.Remove(key);
                if (handle is not null)
                {
                    if (_handles.Count == _capacity)
                        RemoveOldest();
                    _handles.Add(key, handle);
                    _insertionOrder.Enqueue((key, _clock.GetTimestamp()));
                }
            }
        }
    }

    private void RemoveOldest() => _handles.Remove(_insertionOrder.Dequeue().Key);

    internal (int Cached, int Pending) Counts
    {
        get { lock (_gate) return (_handles.Count, _pending.Count); }
    }

    /// <summary>Invalidates all cached entries. Intended for tests and administrative use.</summary>
    public static void Invalidate()
    {
        lock (Shared._gate)
        {
            Shared._handles.Clear();
            Shared._insertionOrder.Clear();
        }
    }
}
