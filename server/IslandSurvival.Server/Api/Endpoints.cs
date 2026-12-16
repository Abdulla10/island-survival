using IslandSurvival.Core;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Combat;
using IslandSurvival.Core.Resources;
using IslandSurvival.Server.Auth;
using IslandSurvival.Server.Game;
using Npgsql;

namespace IslandSurvival.Server.Api;

public sealed record AuthRequest(string Username, string Password, string? Device);
public sealed record BuildRequest(string Type, int X, int Y);
public sealed record BuildingRequest(int BuildingId);
public sealed record MoveRequest(int BuildingId, int X, int Y);
public sealed record TrainRequest(string Troop, int Count);
public sealed record PveRequest(int Level, Dictionary<string, int> Troops, List<string>? Heroes);
public sealed record PvpRequest(Guid TargetPlayerId, Dictionary<string, int> Troops, List<string>? Heroes);

public static class Endpoints
{
    private const string PlayerKey = "player";

    private static AuthedPlayer Player(HttpContext ctx) => (AuthedPlayer)ctx.Items[PlayerKey]!;
    private static string? Idem(HttpContext ctx) => ctx.Request.Headers["Idempotency-Key"].FirstOrDefault();
    private static string? Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString();
    private static IResult Send(Outcome o) => Results.Json(o.Body, statusCode: o.Status);

    public static void MapGameApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------------- public ----------------
        api.MapGet("/catalog", () => Results.Ok(new
        {
            buildings = BuildingCatalog.All.Select(d => new
            {
                d.Key, d.NameAr, d.NameEn, d.FunctionAr, role = d.Role.ToString(), d.Width, d.Depth, d.MaxCount, d.UnlockFireLevel,
                maxLevel = BuildingDefinition.MaxLevel,
                levels = Enumerable.Range(1, BuildingDefinition.MaxLevel).Select(l => new
                {
                    level = l, cost = d.CostForLevel(l).ToDictionary(), seconds = d.BuildSecondsForLevel(l),
                    production = d.ProductionPerHour(l), storage = d.StorageCapacity(l), housing = d.Housing(l), hp = d.MaxHp(l),
                }),
                produces = d.Produces == null ? null : ResourceInfo.Key(d.Produces.Value),
            }),
            resources = ResourceInfo.All.Select(t => new { key = ResourceInfo.Key(t), nameAr = ResourceInfo.NameAr(t) }),
            heroes = HeroCatalog.All.Select(h => new { h.Key, h.NameAr, h.NameEn, @class = h.Class.ToString(), rarity = h.Rarity.ToString(), h.StoryAr, h.SkillNameAr, h.SkillDescAr }),
        }));

        api.MapPost("/auth/register", async (AuthRequest req, NpgsqlDataSource db, SessionService sessions, GameService game, HttpContext ctx, CancellationToken ct) =>
        {
            if (!UsernameRules.IsValid(req.Username)) return Results.BadRequest(new { error = "invalid_username" });
            if (req.Password is null || req.Password.Length < 8 || req.Password.Length > 128) return Results.BadRequest(new { error = "weak_password" });
            var id = Guid.NewGuid();
            await using var conn = await db.OpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            await using (var cmd = new NpgsqlCommand(
                "INSERT INTO players(id, username, username_norm, password_hash, created_at, last_seen_at) VALUES (@i,@u,@n,@h,@now,@now) ON CONFLICT (username_norm) DO NOTHING", conn, tx))
            {
                cmd.Parameters.AddWithValue("i", id); cmd.Parameters.AddWithValue("u", req.Username.Trim());
                cmd.Parameters.AddWithValue("n", UsernameRules.Normalize(req.Username));
                cmd.Parameters.AddWithValue("h", PasswordHasher.Hash(req.Password));
                cmd.Parameters.AddWithValue("now", game.Now);
                if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Results.Conflict(new { error = "username_taken" });
            }
            await game.CreatePlayerStateAsync(conn, tx, id, ct);
            await GameService.AuditAsync(conn, tx, id, "register", null, Ip(ctx), game.Now, ct);
            await tx.CommitAsync(ct);
            var token = await sessions.CreateAsync(id, req.Device, ct);
            return Results.Ok(new { playerId = id, token, username = req.Username.Trim() });
        });

        api.MapPost("/auth/login", async (AuthRequest req, NpgsqlDataSource db, SessionService sessions, GameService game, HttpContext ctx, CancellationToken ct) =>
        {
            if (string.IsNullOrEmpty(req.Username) || string.IsNullOrEmpty(req.Password)) return Results.BadRequest(new { error = "invalid_credentials" });
            await using var cmd = db.CreateCommand("SELECT id, username, password_hash, is_banned FROM players WHERE username_norm=@n");
            cmd.Parameters.AddWithValue("n", UsernameRules.Normalize(req.Username));
            Guid id; string name, hash; bool banned;
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await r.ReadAsync(ct))
                {
                    PasswordHasher.Hash(req.Password); // equalize timing for unknown users
                    return Results.Json(new { error = "invalid_credentials" }, statusCode: 401);
                }
                id = r.GetGuid(0); name = r.GetString(1); hash = r.GetString(2); banned = r.GetBoolean(3);
            }
            if (!PasswordHasher.Verify(req.Password, hash)) return Results.Json(new { error = "invalid_credentials" }, statusCode: 401);
            if (banned) return Results.Json(new { error = "banned" }, statusCode: 403);
            var token = await sessions.CreateAsync(id, req.Device, ct);
            await using var conn = await db.OpenConnectionAsync(ct);
            await GameService.AuditAsync(conn, null, id, "login", null, Ip(ctx), game.Now, ct);
            return Results.Ok(new { playerId = id, token, username = name });
        });

        // ---------------- authenticated ----------------
        var authed = api.MapGroup("").AddEndpointFilter(async (fctx, next) =>
        {
            var ctx = fctx.HttpContext;
            var header = ctx.Request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var player = await ctx.RequestServices.GetRequiredService<SessionService>().ValidateAsync(header[7..].Trim(), ctx.RequestAborted);
            if (player == null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            ctx.Items[PlayerKey] = player;
            return await next(fctx);
        });

        authed.MapPost("/auth/logout", async (HttpContext ctx, SessionService sessions, CancellationToken ct) =>
        {
            await sessions.RevokeAsync(ctx.Request.Headers.Authorization.ToString()[7..].Trim(), ct);
            return Results.Ok(new { ok = true });
        });

        authed.MapGet("/me/state", async (HttpContext ctx, GameService game, CancellationToken ct) =>
            Send(await game.GetStateAsync(Player(ctx).Id, ct)));

        authed.MapPost("/settlement/build", async (BuildRequest req, HttpContext ctx, GameService game, CancellationToken ct) =>
        {
            if (!BuildingCatalog.TryGet(req.Type, out var def)) return Results.BadRequest(new { error = "unknown_building" });
            var p = Player(ctx);
            return Send(await game.MutateAsync(p.Id, Idem(ctx), "build:" + def.Key, Ip(ctx), (s, rep) =>
            {
                var r = BuildingRules.PlaceNew(s.Settlement, def.Type, req.X, req.Y, game.Now, out var placed);
                return r.Ok ? Outcome.Ok(new { buildingId = placed.Id, state = game.View(p.Id, s, rep) }) : Outcome.Fail(r);
            }, ct));
        });

        MapBuildingAction(authed, "/settlement/upgrade", "upgrade", (s, id, now) => BuildingRules.StartUpgrade(s.Settlement, id, now));
        MapBuildingAction(authed, "/settlement/cancel", "cancel", (s, id, _) => BuildingRules.Cancel(s.Settlement, id));
        MapBuildingAction(authed, "/settlement/repair", "repair", (s, id, _) => BuildingRules.Repair(s.Settlement, id));

        authed.MapPost("/settlement/move", async (MoveRequest req, HttpContext ctx, GameService game, CancellationToken ct) =>
        {
            var p = Player(ctx);
            return Send(await game.MutateAsync(p.Id, Idem(ctx), null, Ip(ctx), (s, rep) =>
            {
                var r = BuildingRules.Move(s.Settlement, req.BuildingId, req.X, req.Y);
                return r.Ok ? Outcome.Ok(game.View(p.Id, s, rep)) : Outcome.Fail(r);
            }, ct));
        });

        authed.MapPost("/troops/train", async (TrainRequest req, HttpContext ctx, GameService game, CancellationToken ct) =>
        {
            if (!PlayerState.TryParseTroopKey(req.Troop ?? "", out var c, out var tier)) return Results.BadRequest(new { error = ErrorCodes.InvalidArmy });
            var p = Player(ctx);
            return Send(await game.MutateAsync(p.Id, Idem(ctx), "train", Ip(ctx), (s, rep) =>
            {
                var r = ServerRules.Train(s, c, tier, req.Count, game.Now);
                return r.Ok ? Outcome.Ok(game.View(p.Id, s, rep)) : Outcome.Fail(r);
            }, ct));
        });

        authed.MapPost("/battle/pve", async (PveRequest req, HttpContext ctx, GameService game, CancellationToken ct) =>
            Send(await game.PveAsync(Player(ctx).Id, req.Level, req.Troops, req.Heroes, Idem(ctx), Ip(ctx), ct)));

        authed.MapPost("/battle/pvp", async (PvpRequest req, HttpContext ctx, GameService game, CancellationToken ct) =>
            Send(await game.PvpAsync(Player(ctx).Id, req.TargetPlayerId, req.Troops, req.Heroes, Ip(ctx), ct)));

        authed.MapGet("/battle/{id:guid}", async (Guid id, HttpContext ctx, GameService game, CancellationToken ct) =>
            await game.GetBattleAsync(Player(ctx).Id, id, ct) is { } report ? Results.Ok(report) : Results.NotFound(new { error = ErrorCodes.NotFound }));

        authed.MapGet("/leaderboard", async (NpgsqlDataSource db, CancellationToken ct) =>
        {
            await using var cmd = db.CreateCommand(
                "SELECT p.id, p.username, s.power, s.fire_level FROM player_state s JOIN players p ON p.id=s.player_id " +
                "WHERE NOT p.is_banned ORDER BY s.power DESC, p.created_at LIMIT 100");
            var list = new List<object>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            int rank = 0;
            while (await r.ReadAsync(ct))
                list.Add(new { rank = ++rank, playerId = r.GetGuid(0), username = r.GetString(1), power = r.GetInt64(2), fireLevel = r.GetInt32(3) });
            return Results.Ok(list);
        });
    }

    private static void MapBuildingAction(RouteGroupBuilder g, string route, string audit, Func<PlayerState, int, DateTime, GameResult> act)
    {
        g.MapPost(route, async (BuildingRequest req, HttpContext ctx, GameService game, CancellationToken ct) =>
        {
            var p = Player(ctx);
            return Send(await game.MutateAsync(p.Id, Idem(ctx), audit, Ip(ctx), (s, rep) =>
            {
                var r = act(s, req.BuildingId, game.Now);
                return r.Ok ? Outcome.Ok(game.View(p.Id, s, rep)) : Outcome.Fail(r);
            }, ct));
        });
    }
}
