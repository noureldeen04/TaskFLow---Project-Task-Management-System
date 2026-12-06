using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace TaskFlow_Project_Managment_System.Services;

/// <summary>
/// Best-effort per-IP throttling for verification-code requests. This is a secondary layer:
/// the authoritative per-account cooldown and daily limit are persisted with the OTP state.
/// </summary>
public sealed class OtpRequestRateLimiter
{
    private static readonly TimeSpan ShortWindow = TimeSpan.FromMinutes(10);
    private const int ShortLimit = 10;
    private static readonly TimeSpan DailyWindow = TimeSpan.FromDays(1);
    private const int DailyLimit = 50;
    private const int CleanupThreshold = 10_000;

    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);

    public bool TryAcquire(string? ipAddress, DateTimeOffset now)
    {
        if (_windows.Count > CleanupThreshold) Cleanup(now);

        var key = Hash(ipAddress);
        return TryAcquire($"short:{key}", now, ShortWindow, ShortLimit) &&
               TryAcquire($"daily:{key}", now, DailyWindow, DailyLimit);
    }

    private bool TryAcquire(string key, DateTimeOffset now, TimeSpan window, int limit)
    {
        var state = _windows.GetOrAdd(key, _ => new Window(now, window));
        lock (state)
        {
            if (now - state.Start >= state.Duration)
            {
                state.Start = now;
                state.Count = 0;
            }

            if (state.Count >= limit) return false;

            state.Count++;
            return true;
        }
    }

    private void Cleanup(DateTimeOffset now)
    {
        foreach (var entry in _windows)
        {
            lock (entry.Value)
            {
                if (now - entry.Value.Start >= entry.Value.Duration)
                    _windows.TryRemove(entry.Key, out _);
            }
        }
    }

    private static string Hash(string? ipAddress) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ipAddress ?? "unknown")));

    private sealed class Window(DateTimeOffset start, TimeSpan duration)
    {
        public DateTimeOffset Start { get; set; } = start;
        public int Count { get; set; }
        public TimeSpan Duration { get; } = duration;
    }
}
