using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Xunit;

namespace IslandSurvival.Server.Tests;

/// <summary>
/// Integration tests against a REAL PostgreSQL database (island_test) and the real HTTP pipeline.
/// Time is controlled with FakeTimeProvider so server-side timers can be tested without waiting.
/// </summary>
public sealed class GameFactory : WebApplicationFactory<Program>
{
    public const string TestDb = "Host=localhost;Database=island_test;Username=island;Password=island_dev_only";
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero));
    public int AuthLimit { get; init; } = 10_000;

    static GameFactory()
    {
        // Fresh schema for every test run.
        using var ds = NpgsqlDataSource.Create(TestDb);
        using var cmd = ds.CreateCommand("DROP SCHEMA public CASCADE; CREATE SCHEMA public;");
        cmd.ExecuteNonQuery();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", TestDb);
        builder.UseSetting("ConnectionStrings:Redis", "");
        builder.UseSetting("Game:DisasterSecret", "test-secret");
        builder.UseSetting("RateLimit:AuthPerMinute", AuthLimit.ToString());
        builder.UseSetting("RateLimit:ApiPerMinute", "100000");
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(Clock);
        });
    }
}

[CollectionDefinition("db", DisableParallelization = true)]
public sealed class DbCollection : ICollectionFixture<GameFactory>;

[Collection("db")]
public sealed class ServerTests(GameFactory f)
{
    private static int _n;
    private static string NewName() => "p" + Interlocked.Increment(ref _n) + "_" + Guid.NewGuid().ToString("N")[..6];

    private async Task<(HttpClient client, Guid id)> NewPlayer()
    {
        var c = f.CreateClient();
        var res = await c.PostAsJsonAsync("/api/auth/register", new { username = NewName(), password = "password123" });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        return (c, body.GetProperty("playerId").GetGuid());
    }

    private static async Task<JsonElement> State(HttpClient c) => await c.GetFromJsonAsync<JsonElement>("/api/me/state");
    private static long Res(JsonElement state, string r) => state.GetProperty("resources").GetProperty(r).GetInt64();

    private static Task<HttpResponseMessage> Post(HttpClient c, string url, object body, string? idem = null)
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (idem != null) msg.Headers.Add("Idempotency-Key", idem);
        return c.SendAsync(msg);
    }

    [Fact]
    public async Task Register_Login_WrongPassword_Duplicate()
    {
        var c = f.CreateClient();
        var name = NewName();
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/auth/register", new { username = name, password = "password123" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/auth/register", new { username = name.ToUpperInvariant(), password = "password123" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/auth/login", new { username = name, password = "password123" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/auth/login", new { username = name, password = "wrong-pass" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/auth/register", new { username = "a", password = "password123" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/auth/register", new { username = "ناجي_" + _n++, password = "password123" })).StatusCode);
    }

    [Fact]
    public async Task Requests_WithoutValidToken_AreRejected()
    {
        var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/me/state")).StatusCode);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "forged-token-forged-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/me/state")).StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesToken()
    {
        var (c, _) = await NewPlayer();
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/me/state")).StatusCode);
    }

    [Fact]
    public async Task NewPlayer_GetsStartingSettlement()
    {
        var (c, _) = await NewPlayer();
        var s = await State(c);
        Assert.Equal(600, Res(s, "wood"));
        Assert.Equal(2, s.GetProperty("buildings").GetArrayLength());
        Assert.Equal(6, s.GetProperty("population").GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Build_IdempotentReplay_DoesNotChargeTwice()
    {
        var (c, _) = await NewPlayer();
        var key = "build-" + Guid.NewGuid();
        var r1 = await Post(c, "/api/settlement/build", new { type = "farm", x = 2, y = 2 }, key);
        var r2 = await Post(c, "/api/settlement/build", new { type = "farm", x = 2, y = 2 }, key);
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var s = await State(c);
        Assert.Equal(550, Res(s, "wood"));
        Assert.Equal(3, s.GetProperty("buildings").GetArrayLength());
    }

    [Fact]
    public async Task ConcurrentBuilds_CannotDoubleSpend()
    {
        var (c, _) = await NewPlayer();
        var tasks = Enumerable.Range(0, 20).Select(i => Post(c, "/api/settlement/build", new { type = "sawmill", x = 2 + (i % 4) * 4, y = 2 + (i / 4) * 4 }, "conc-" + Guid.NewGuid()));
        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));   // one build queue slot
        Assert.Equal(19, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var s = await State(c);
        Assert.Equal(560, Res(s, "wood"));
        Assert.Equal(3, s.GetProperty("buildings").GetArrayLength());
    }

    [Fact]
    public async Task Construction_UsesServerClock_AndCompletesWhileOffline()
    {
        var (c, _) = await NewPlayer();
        var res = await Post(c, "/api/settlement/build", new { type = "farm", x = 2, y = 2 });
        var id = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("buildingId").GetInt32();
        JsonElement Farm(JsonElement s) => s.GetProperty("buildings").EnumerateArray().First(b => b.GetProperty("id").GetInt32() == id);

        Assert.Equal(0, Farm(await State(c)).GetProperty("level").GetInt32());
        f.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0, Farm(await State(c)).GetProperty("level").GetInt32());
        f.Clock.Advance(TimeSpan.FromHours(2)); // "app closed" for two hours
        var after = await State(c);
        Assert.Equal(1, Farm(after).GetProperty("level").GetInt32());
        Assert.True(after.GetProperty("sinceLastSync").GetProperty("produced").GetProperty("food").GetInt64() > 0);
    }

    [Fact]
    public async Task InvalidRequests_AreRejected()
    {
        var (c, _) = await NewPlayer();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(c, "/api/settlement/build", new { type = "castle", x = 0, y = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(c, "/api/settlement/build", new { type = "farm", x = 200, y = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(c, "/api/settlement/build", new { type = "shipyard", x = 0, y = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(c, "/api/settlement/upgrade", new { buildingId = 999 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(c, "/api/troops/train", new { troop = "dragon:1", count = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(c, "/api/troops/train", new { troop = "infantry:1", count = 5 })).StatusCode); // no camp yet
    }

    [Fact]
    public async Task Pve_Battle_AppliesLosses_Rewards_AndStoresReport()
    {
        var (c, _) = await NewPlayer();
        var locked = await Post(c, "/api/battle/pve", new { level = 3, troops = new Dictionary<string, int> { ["infantry:1"] = 40 } });
        Assert.Equal(HttpStatusCode.BadRequest, locked.StatusCode);

        var tooMany = await Post(c, "/api/battle/pve", new { level = 1, troops = new Dictionary<string, int> { ["infantry:1"] = 9999 } });
        Assert.Equal(HttpStatusCode.Conflict, tooMany.StatusCode);

        var res = await Post(c, "/api/battle/pve", new { level = 1, troops = new Dictionary<string, int> { ["infantry:1"] = 40, ["archer:1"] = 20 }, heroes = new[] { "hamad" } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        var battle = body.GetProperty("battle");
        Assert.Equal("AttackerWins", battle.GetProperty("outcome").GetString());
        var state = body.GetProperty("state");
        Assert.Equal(1, state.GetProperty("pveLevelCleared").GetInt32());

        // Troops lost in the report = troops missing from the player's army (dead + wounded).
        int startTotal = 60;
        int ready = state.GetProperty("troops").EnumerateObject().Sum(p => p.Value.GetInt32());
        int dead = battle.GetProperty("attacker").GetProperty("dead").GetInt32();
        int wounded = battle.GetProperty("attacker").GetProperty("wounded").GetInt32();
        Assert.Equal(startTotal - dead - wounded, ready);

        var id = battle.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/api/battle/{id}")).StatusCode);
        var (other, _) = await NewPlayer();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/battle/{id}")).StatusCode); // not your battle
    }

    [Fact]
    public async Task Pvp_TwoRealAccounts_ShieldThenRaid_ResourcesConserved()
    {
        var (a, aId) = await NewPlayer();
        var (d, dId) = await NewPlayer();
        var army = new Dictionary<string, int> { ["infantry:1"] = 40, ["archer:1"] = 20 };

        var shielded = await Post(a, "/api/battle/pvp", new { targetPlayerId = dId, troops = army });
        Assert.Equal(HttpStatusCode.Conflict, shielded.StatusCode); // beginner protection

        f.Clock.Advance(TimeSpan.FromDays(4));
        var aBefore = await State(a);
        var dBefore = await State(d);
        var res = await Post(a, "/api/battle/pvp", new { targetPlayerId = dId, troops = army });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var battle = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("battle");
        var dAfter = await State(d);
        var aAfter = await State(a);

        // Defender sees the same battle report.
        Assert.Equal(HttpStatusCode.OK, (await d.GetAsync($"/api/battle/{battle.GetProperty("id").GetGuid()}")).StatusCode);
        // Gold is never stolen.
        Assert.Equal(Res(dBefore, "gold"), Res(dAfter, "gold"));
        // Loot never creates resources: attacker gain ≤ what defender lost (both measured at the same server time).
        long loot = battle.GetProperty("loot").GetProperty("wood").GetInt64();
        Assert.True(Res(dBefore, "wood") - Res(dAfter, "wood") >= loot);
        Assert.True(Res(aAfter, "wood") - Res(aBefore, "wood") == loot);
        Assert.NotEqual(aId, dId);
    }

    [Fact]
    public async Task Leaderboard_ListsRealPlayersOnly()
    {
        var (c, id) = await NewPlayer();
        var list = await c.GetFromJsonAsync<JsonElement>("/api/leaderboard");
        Assert.Contains(list.EnumerateArray(), e => e.GetProperty("playerId").GetGuid() == id);
        await using var ds = NpgsqlDataSource.Create(GameFactory.TestDb);
        await using var cmd = ds.CreateCommand("SELECT count(*) FROM players");
        long players = (long)(await cmd.ExecuteScalarAsync())!;
        Assert.True(list.GetArrayLength() <= players);
    }

    [Fact]
    public async Task Training_CompletesOnServerTime()
    {
        var (c, _) = await NewPlayer();
        // Unlock fire level 2 then build an infantry camp, all through the API.
        var s = await State(c);
        int fireId = s.GetProperty("buildings").EnumerateArray().First(b => b.GetProperty("type").GetString() == "survival_fire").GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await Post(c, "/api/settlement/upgrade", new { buildingId = fireId })).StatusCode);
        f.Clock.Advance(TimeSpan.FromHours(1));
        var build = await Post(c, "/api/settlement/build", new { type = "infantry_camp", x = 2, y = 2 });
        Assert.Equal(HttpStatusCode.OK, build.StatusCode);
        f.Clock.Advance(TimeSpan.FromHours(1));
        var train = await Post(c, "/api/troops/train", new { troop = "infantry:1", count = 10 });
        Assert.Equal(HttpStatusCode.OK, train.StatusCode);
        Assert.Equal(40, (await State(c)).GetProperty("troops").GetProperty("infantry:1").GetInt32());
        f.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(50, (await State(c)).GetProperty("troops").GetProperty("infantry:1").GetInt32());
    }
}

public sealed class RateLimitTests
{
    [Fact]
    public async Task TooManyLoginAttempts_Return429()
    {
        await using var f = new GameFactory { AuthLimit = 5 };
        var c = f.CreateClient();
        var codes = new List<HttpStatusCode>();
        for (int i = 0; i < 8; i++)
            codes.Add((await c.PostAsJsonAsync("/api/auth/login", new { username = "nobody_here", password = "whatever1" })).StatusCode);
        Assert.Equal(5, codes.Count(x => x == HttpStatusCode.Unauthorized));
        Assert.Equal(3, codes.Count(x => (int)x == 429));
    }
}
