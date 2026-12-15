using System.Collections.Concurrent;
using DocIntel.Application.Abstractions;

namespace DocIntel.Infrastructure.Caching;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="ITenantCache"/> backed by
/// <see cref="ConcurrentDictionary{TKey, TValue}"/> with strict per-tenant key namespacing
/// (<c>t:{tenantId:N}:g:{generation}:{category}:{key}</c>) and O(1) atomic generation invalidation.
/// </summary>
public sealed class InMemoryTenantCache : ITenantCache
{
    private static readonly TimeSpan FallbackDefaultTtl = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, CacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, TenantGeneration> _generations = new();
    private readonly TimeSpan _defaultTtl;
    private readonly TimeProvider _timeProvider;

    private long _hits;
    private long _misses;

    public InMemoryTenantCache(TimeSpan? defaultTtl = null, TimeProvider? timeProvider = null)
    {
        _defaultTtl = defaultTtl is { } ttl && ttl > TimeSpan.Zero ? ttl : FallbackDefaultTtl;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Formats the canonical tenant-isolated cache key.
    /// </summary>
    public static string BuildCacheKey(Guid tenantId, long generation, string category, string key) =>
        $"t:{tenantId:N}:g:{generation}:{category}:{key}";

    /// <summary>
    /// Returns the current invalidation generation for <paramref name="tenantId"/>.
    /// </summary>
    public long GetTenantGeneration(Guid tenantId) =>
        _generations.TryGetValue(tenantId, out var state) ? state.Current : 0L;

    public async Task<T> GetOrCreateAsync<T>(
        Guid tenantId,
        string category,
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);

        cancellationToken.ThrowIfCancellationRequested();

        long generation = GetTenantGeneration(tenantId);
        string cacheKey = BuildCacheKey(tenantId, generation, category, key);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_entries.TryGetValue(cacheKey, out var existing))
        {
            if (existing.ExpiresAt > now)
            {
                if (existing.Value is T typedValue)
                {
                    Interlocked.Increment(ref _hits);
                    return typedValue;
                }

                if (existing.Value is null && default(T) is null)
                {
                    Interlocked.Increment(ref _hits);
                    return default!;
                }
            }
            else
            {
                _entries.TryRemove(new KeyValuePair<string, CacheEntry>(cacheKey, existing));
            }
        }

        Interlocked.Increment(ref _misses);

        T computed = await factory(cancellationToken).ConfigureAwait(false);
        TimeSpan effectiveTtl = ttl ?? _defaultTtl;

        // Avoid repopulating stale generation entries if InvalidateTenant ran concurrently.
        if (effectiveTtl > TimeSpan.Zero && GetTenantGeneration(tenantId) == generation)
        {
            DateTimeOffset expiresAt = _timeProvider.GetUtcNow().Add(effectiveTtl);
            _entries[cacheKey] = new CacheEntry(tenantId, generation, expiresAt, computed);
        }

        return computed;
    }

    public void InvalidateTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
        }

        // O(1) instant logical invalidation for the target tenant only.
        var generationState = _generations.GetOrAdd(tenantId, static _ => new TenantGeneration());
        long newGeneration = generationState.Increment();

        // Prune stale keys belonging exclusively to older generations of this tenant.
        foreach (var kvp in _entries)
        {
            if (kvp.Value.TenantId == tenantId && kvp.Value.Generation < newGeneration)
            {
                _entries.TryRemove(kvp);
            }
        }
    }

    public TenantCacheStats GetStats() =>
        new(
            Interlocked.Read(ref _hits),
            Interlocked.Read(ref _misses),
            _entries.Count);

    private sealed class TenantGeneration
    {
        private long _value;

        public long Current => Volatile.Read(ref _value);

        public long Increment() => Interlocked.Increment(ref _value);
    }

    private sealed record CacheEntry(
        Guid TenantId,
        long Generation,
        DateTimeOffset ExpiresAt,
        object? Value);
}
