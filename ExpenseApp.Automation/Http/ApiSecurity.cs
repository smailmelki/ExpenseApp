using System.Security.Cryptography;
using System.Text;

namespace ExpenseApp.Automation.Http;

public sealed record ApiKeyEntry(string Key, PermissionScope Scope);

/// <summary>
/// Constant-time API key authenticator supporting per-scope keys via Authorization: Bearer or X-Api-Key.
/// Fail-closed: if no valid keys are configured, every protected request is rejected.
/// </summary>
public sealed class ApiKeyAuthenticator
{
    private readonly List<ApiKeyEntry> _entries;

    public ApiKeyAuthenticator(IEnumerable<ApiKeyEntry> entries)
    {
        _entries = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Key))
            .Select(e => new ApiKeyEntry(e.Key.Trim(), e.Scope))
            .ToList();
    }

    public bool HasKeys => _entries.Count > 0;

    public bool TryAuthenticate(
        IReadOnlyDictionary<string, string> headers,
        out PermissionScope grantedScope)
    {
        grantedScope = PermissionScope.ReadOnly;
        if (_entries.Count == 0)
            return false;

        string? presented = ExtractPresentedKey(headers);
        if (string.IsNullOrWhiteSpace(presented))
            return false;

        byte[] presentedBytes = Encoding.UTF8.GetBytes(presented);
        bool matched = false;
        PermissionScope highestMatched = PermissionScope.ReadOnly;

        // Always compare against every configured entry to avoid early-exit timing leaks.
        foreach (var entry in _entries)
        {
            byte[] expectedBytes = Encoding.UTF8.GetBytes(entry.Key);
            bool equal = presentedBytes.Length == expectedBytes.Length
                         && CryptographicOperations.FixedTimeEquals(presentedBytes, expectedBytes);

            if (equal && (!matched || entry.Scope > highestMatched))
            {
                matched = true;
                highestMatched = entry.Scope;
            }
        }

        if (matched)
            grantedScope = highestMatched;

        return matched;
    }

    public static string GenerateSecureKey(int numBytes = 32)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(Math.Max(16, numBytes));
        return "msk_" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string? ExtractPresentedKey(IReadOnlyDictionary<string, string> headers)
    {
        if (headers.TryGetValue("authorization", out string? auth) && !string.IsNullOrWhiteSpace(auth))
        {
            const string bearerPrefix = "Bearer ";
            if (auth.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return auth[bearerPrefix.Length..].Trim();
            }
        }

        if (headers.TryGetValue("x-api-key", out string? apiKey) && !string.IsNullOrWhiteSpace(apiKey))
        {
            return apiKey.Trim();
        }

        return null;
    }
}

/// <summary>
/// Thread-safe sliding-window per-client-IP rate limiter (zero external dependencies).
/// </summary>
public sealed class SlidingWindowRateLimiter
{
    private readonly int _maxRequests;
    private readonly TimeSpan _window;
    private readonly object _lock = new();
    private readonly Dictionary<string, Queue<DateTime>> _buckets = new(StringComparer.Ordinal);
    private DateTime _lastCleanup = DateTime.UtcNow;

    public SlidingWindowRateLimiter(int maxRequestsPerMinute = 120)
    {
        _maxRequests = Math.Clamp(maxRequestsPerMinute, 1, 10000);
        _window = TimeSpan.FromMinutes(1);
    }

    public bool TryAcquire(string clientKey, out int retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        DateTime now = DateTime.UtcNow;
        DateTime cutoff = now - _window;

        lock (_lock)
        {
            if (now - _lastCleanup > TimeSpan.FromMinutes(5))
            {
                var stale = _buckets.Where(kvp => kvp.Value.Count == 0 || kvp.Value.Peek() < cutoff)
                                    .Select(kvp => kvp.Key)
                                    .ToList();
                foreach (string key in stale)
                    _buckets.Remove(key);
                _lastCleanup = now;
            }

            if (!_buckets.TryGetValue(clientKey, out var queue))
            {
                queue = new Queue<DateTime>();
                _buckets[clientKey] = queue;
            }

            while (queue.Count > 0 && queue.Peek() <= cutoff)
                queue.Dequeue();

            if (queue.Count >= _maxRequests)
            {
                DateTime oldest = queue.Peek();
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((oldest + _window - now).TotalSeconds));
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }
}
