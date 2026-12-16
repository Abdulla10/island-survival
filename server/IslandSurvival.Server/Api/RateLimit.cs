using System.Collections.Concurrent;
using StackExchange.Redis;

namespace IslandSurvival.Server.Api;

/// <summary>
/// Fixed-window rate limiter. Uses Redis when configured (shared across all server instances),
/// otherwise an in-process counter (single instance / tests).
/// </summary>
public sealed class RateLimiter(IServiceProvider sp, TimeProvider clock, ILogger<RateLimiter> log)
{
    private readonly IConnectionMultiplexer? _redis = sp.GetService<IConnectionMultiplexer>();
    private readonly ConcurrentDictionary<string, (long window, int count)> _local = new();

    public async Task<bool> AllowAsync(string bucket, int limitPerMinute)
    {
        long window = clock.GetUtcNow().ToUnixTimeSeconds() / 60;
        string key = $"rl:{bucket}:{window}";
        if (_redis != null)
        {
            try
            {
                var db = _redis.GetDatabase();
                long n = await db.StringIncrementAsync(key);
                if (n == 1) await db.KeyExpireAsync(key, TimeSpan.FromSeconds(90));
                return n <= limitPerMinute;
            }
            catch (RedisException e)
            {
                log.LogWarning(e, "Redis unavailable, falling back to local rate limit");
            }
        }
        var v = _local.AddOrUpdate(bucket, _ => (window, 1), (_, old) => old.window == window ? (window, old.count + 1) : (window, 1));
        return v.count <= limitPerMinute;
    }
}

public sealed class RateLimitMiddleware(RequestDelegate next, RateLimiter limiter, IConfiguration cfg)
{
    private readonly int _authLimit = cfg.GetValue("RateLimit:AuthPerMinute", 20);
    private readonly int _apiLimit = cfg.GetValue("RateLimit:ApiPerMinute", 240);

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (path.StartsWith("/api/"))
        {
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            bool isAuth = path.StartsWith("/api/auth/");
            string bucket = isAuth ? "auth:" + ip : "api:" + (ctx.Request.Headers.Authorization.ToString() is { Length: > 20 } a ? Convert.ToHexString(IslandSurvival.Server.Auth.SessionService.HashToken(a), 0, 8) : ip);
            if (!await limiter.AllowAsync(bucket, isAuth ? _authLimit : _apiLimit))
            {
                ctx.Response.StatusCode = 429;
                ctx.Response.Headers.RetryAfter = "60";
                await ctx.Response.WriteAsJsonAsync(new { error = "rate_limited" });
                return;
            }
        }
        await next(ctx);
    }
}
