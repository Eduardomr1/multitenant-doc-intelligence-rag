namespace DocIntel.Application.Abstractions;

/// <summary>
/// Point-in-time telemetry snapshot for the multi-tenant cache.
/// </summary>
public readonly record struct TenantCacheStats(long Hits, long Misses, int ApproximateEntries);

/// <summary>
/// Multi-tenant partitioned cache enforcing strict per-tenant key namespacing
/// and O(1) tenant-scoped invalidation without impacting sibling tenants.
/// </summary>
public interface ITenantCache
{
    /// <summary>
    /// Retrieves a cached value partitioned by <paramref name="tenantId"/>, <paramref name="category"/>,
    /// and <paramref name="key"/>, invoking <paramref name="factory"/> on a cache miss or expiration.
    /// </summary>
    Task<T> GetOrCreateAsync<T>(
        Guid tenantId,
        string category,
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically invalidates all cached entries belonging to <paramref name="tenantId"/>
    /// without affecting any other tenant.
    /// </summary>
    void InvalidateTenant(Guid tenantId);

    /// <summary>
    /// Returns aggregate hit, miss, and approximate entry counts across the cache.
    /// </summary>
    TenantCacheStats GetStats();
}
