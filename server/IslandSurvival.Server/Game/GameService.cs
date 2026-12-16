using System.Text.Json;
using IslandSurvival.Core;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Combat;
using IslandSurvival.Core.Resources;
using IslandSurvival.Core.Survival;
using Npgsql;
using NpgsqlTypes;

namespace IslandSurvival.Server.Game;

public sealed record Outcome(int Status, object Body)
{
    public static Outcome Ok(object body) => new(200, body);
    public static Outcome Fail(GameResult r) => new(r.Error == ErrorCodes.NotFound ? 404 : 409, new { error = r.Error, detail = r.Detail });
    public static Outcome Bad(string error, string? detail = null) => new(400, new { error, detail });
}

/// <summary>
/// All state changes go through here: one database transaction, the player's row locked (SELECT … FOR UPDATE),
/// simulation advanced to server time, the action applied, the result saved, an audit row written,
/// and the response stored under the idempotency key. Concurrent or repeated requests can therefore
/// never spend the same resources twice.
/// </summary>
public sealed class GameService(NpgsqlDataSource db, TimeProvider clock, DisasterScheduler disasters)
{
    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task CreatePlayerStateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid playerId, CancellationToken ct)
    {
        var state = PlayerState.CreateNew(Now);
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO player_state(player_id, state, power, fire_level, updated_at) VALUES (@p, @s, @pow, 1, @now)", conn, tx);
        cmd.Parameters.AddWithValue("p", playerId);
        cmd.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Jsonb) { Value = StateSerializer.Serialize(state) });
        cmd.Parameters.AddWithValue("pow", state.Power());
        cmd.Parameters.AddWithValue("now", Now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<PlayerState?> LoadForUpdateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid playerId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT state::text FROM player_state WHERE player_id=@p FOR UPDATE", conn, tx);
        cmd.Parameters.AddWithValue("p", playerId);
        var json = (string?)await cmd.ExecuteScalarAsync(ct);
        return json == null ? null : StateSerializer.Deserialize(json);
    }

    private async Task SaveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid playerId, PlayerState s, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "UPDATE player_state SET state=@s, version=version+1, power=@pow, fire_level=@fl, updated_at=@now WHERE player_id=@p", conn, tx);
        cmd.Parameters.AddWithValue("p", playerId);
        cmd.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Jsonb) { Value = StateSerializer.Serialize(s) });
        cmd.Parameters.AddWithValue("pow", s.Power());
        cmd.Parameters.AddWithValue("fl", s.Settlement.FireLevel);
        cmd.Parameters.AddWithValue("now", Now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private SimulationReport AdvanceToNow(Guid playerId, PlayerState s)
    {
        var events = disasters.EventsBetween(playerId, s.Settlement.SimulatedUntilUtc, Now, s.Settlement.FireLevel);
        return ServerRules.Advance(s, Now, events);
    }

    public static async Task AuditAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, Guid? playerId, string action, object? data, string? ip, DateTime now, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("INSERT INTO audit_log(player_id, action, data, ip, created_at) VALUES (@p,@a,@d,@ip,@now)", conn, tx);
        cmd.Parameters.AddWithValue("p", (object?)playerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("a", action);
        cmd.Parameters.Add(new NpgsqlParameter("d", NpgsqlDbType.Jsonb) { Value = data == null ? DBNull.Value : JsonSerializer.Serialize(data, StateSerializer.Options) });
        cmd.Parameters.AddWithValue("ip", (object?)ip ?? DBNull.Value);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Read path: advances the simulation (so offline progress is applied) and returns the view.</summary>
    public Task<Outcome> GetStateAsync(Guid playerId, CancellationToken ct) =>
        MutateAsync(playerId, null, null, null, (s, rep) => Outcome.Ok(View(playerId, s, rep)), ct);

    public async Task<Outcome> MutateAsync(Guid playerId, string? idempotencyKey, string? auditAction, string? ip,
        Func<PlayerState, SimulationReport, Outcome> action, CancellationToken ct)
    {
        if (idempotencyKey != null && (idempotencyKey.Length < 8 || idempotencyKey.Length > 80))
            return Outcome.Bad("invalid_idempotency_key");

        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var state = await LoadForUpdateAsync(conn, tx, playerId, ct);
        if (state == null) return new Outcome(404, new { error = ErrorCodes.NotFound });

        if (idempotencyKey != null)
        {
            await using var q = new NpgsqlCommand("SELECT status_code, response::text FROM idempotency WHERE player_id=@p AND key=@k", conn, tx);
            q.Parameters.AddWithValue("p", playerId); q.Parameters.AddWithValue("k", idempotencyKey);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                var stored = new Outcome(r.GetInt32(0), JsonDocument.Parse(r.GetString(1)).RootElement.Clone());
                await r.CloseAsync();
                await tx.RollbackAsync(ct);
                return stored;
            }
        }

        var report = AdvanceToNow(playerId, state);
        var outcome = action(state, report);

        await SaveAsync(conn, tx, playerId, state, ct);
        if (auditAction != null) await AuditAsync(conn, tx, playerId, auditAction, new { status = outcome.Status }, ip, Now, ct);
        if (idempotencyKey != null)
        {
            await using var ins = new NpgsqlCommand(
                "INSERT INTO idempotency(player_id, key, status_code, response, created_at) VALUES (@p,@k,@s,@r,@now)", conn, tx);
            ins.Parameters.AddWithValue("p", playerId); ins.Parameters.AddWithValue("k", idempotencyKey);
            ins.Parameters.AddWithValue("s", outcome.Status);
            ins.Parameters.Add(new NpgsqlParameter("r", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(outcome.Body, StateSerializer.Options) });
            ins.Parameters.AddWithValue("now", Now);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return outcome;
    }

    // ------------------------------ battles ------------------------------

    public async Task<Outcome> PveAsync(Guid playerId, int level, Dictionary<string, int> troops, List<string>? heroes, string? idem, string? ip, CancellationToken ct)
    {
        Guid battleId = Guid.NewGuid();
        BattleRecord? record = null;
        var outcome = await MutateAsync(playerId, idem, "battle_pve", ip, (s, _) =>
        {
            if (level < 1 || level > s.PveLevelCleared + 1 || level > 60) return Outcome.Bad("pve_level_locked", "max=" + (s.PveLevelCleared + 1));
            var take = ServerRules.TakeArmy(s, troops, out var army);
            if (!take.Ok) return Outcome.Fail(take);
            // Marching costs food: 0.2 per soldier.
            var march = ResourceBag.Of((ResourceType.Food, (long)Math.Ceiling(army.TotalTroops * 0.2)));
            if (!s.Settlement.Resources.TrySubtract(march)) return Outcome.Fail(GameResult.Fail(ErrorCodes.NotEnoughResources, "food"));

            var squad = ServerRules.ResolveSquad(s, heroes);
            army.Modifiers = HeroEffects.ForSquad(squad, false, false);
            ulong seed = NewSeed();
            var result = BattleSimulator.Simulate(army, ServerRules.BeastCamp(level), Terrain.Forest, seed);
            ServerRules.ApplyLosses(s, result.AttackerStart, result.AttackerEnd, BattleSimulator.WoundedShare);

            ResourceBag reward = new();
            long xp = 0;
            if (result.Outcome == BattleOutcome.AttackerWins)
            {
                reward = ServerRules.Deposit(s.Settlement, ServerRules.BeastReward(level));
                xp = ServerRules.HeroXpFor(level);
                foreach (var h in squad) h.AddXp(xp);
                if (level > s.PveLevelCleared) s.PveLevelCleared = level;
            }
            var report = BattleReport(battleId, "pve", result, reward, xp);
            record = new BattleRecord(battleId, playerId, null, "pve", seed, result.Outcome.ToString(), report);
            return Outcome.Ok(new { battle = report, state = View(playerId, s, null) });
        }, ct);
        if (record != null) await SaveBattleAsync(record, ct);
        return outcome;
    }

    public async Task<Outcome> PvpAsync(Guid attackerId, Guid defenderId, Dictionary<string, int> troops, List<string>? heroes, string? ip, CancellationToken ct)
    {
        if (attackerId == defenderId) return Outcome.Bad("cannot_attack_self");
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        // Lock both rows in a fixed order to avoid deadlocks.
        var first = attackerId.CompareTo(defenderId) < 0 ? attackerId : defenderId;
        var second = first == attackerId ? defenderId : attackerId;
        var s1 = await LoadForUpdateAsync(conn, tx, first, ct);
        var s2 = await LoadForUpdateAsync(conn, tx, second, ct);
        if (s1 == null || s2 == null) return new Outcome(404, new { error = ErrorCodes.NotFound });
        var att = first == attackerId ? s1 : s2;
        var def = first == attackerId ? s2 : s1;
        AdvanceToNow(attackerId, att);
        AdvanceToNow(defenderId, def);

        if (def.ProtectedUntilUtc > Now) return new Outcome(409, new { error = "target_protected", detail = def.ProtectedUntilUtc });
        if (att.ProtectedUntilUtc > Now) att.ProtectedUntilUtc = Now; // attacking ends your own beginner shield

        var take = ServerRules.TakeArmy(att, troops, out var army);
        if (!take.Ok) return Outcome.Fail(take);
        army.Modifiers = HeroEffects.ForSquad(ServerRules.ResolveSquad(att, heroes), false, false);
        var defArmy = ServerRules.DefendingArmy(def);

        ulong seed = NewSeed();
        var result = BattleSimulator.Simulate(army, defArmy, Terrain.Settlement, seed);
        ServerRules.ApplyLosses(att, result.AttackerStart, result.AttackerEnd, BattleSimulator.WoundedShare);
        if (defArmy.TotalTroops > 0)
            ServerRules.ApplyLosses(def, result.DefenderStart, result.DefenderEnd, BattleSimulator.WoundedShare + 0.15);

        var loot = new ResourceBag();
        if (result.Outcome == BattleOutcome.AttackerWins)
        {
            var possible = BattleSimulator.ComputeLoot(result.AttackerEnd, def.Settlement.Resources, def.Settlement.ProtectedAmount);
            if (!def.Settlement.Resources.TrySubtract(possible)) throw new InvalidOperationException("loot exceeds stock");
            loot = ServerRules.Deposit(att.Settlement, possible);
            // Anything the attacker could not store is lost in transit (never duplicated).
            def.ProtectedUntilUtc = Now.AddHours(4); // short peace shield after being raided
        }

        var battleId = Guid.NewGuid();
        var report = BattleReport(battleId, "pvp", result, loot, 0);
        await SaveAsync(conn, tx, attackerId, att, ct);
        await SaveAsync(conn, tx, defenderId, def, ct);
        await InsertBattleAsync(conn, tx, new BattleRecord(battleId, attackerId, defenderId, "pvp", seed, result.Outcome.ToString(), report), ct);
        await AuditAsync(conn, tx, attackerId, "battle_pvp", new { defenderId, outcome = result.Outcome.ToString() }, ip, Now, ct);
        await tx.CommitAsync(ct);
        return Outcome.Ok(new { battle = report, state = View(attackerId, att, null) });
    }

    private static ulong NewSeed() => BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));

    private sealed record BattleRecord(Guid Id, Guid Attacker, Guid? Defender, string Kind, ulong Seed, string Outcome, object Report);

    private async Task SaveBattleAsync(BattleRecord r, CancellationToken ct)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await InsertBattleAsync(conn, null, r, ct);
    }

    private async Task InsertBattleAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, BattleRecord r, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO battles(id, attacker_id, defender_id, kind, seed, outcome, report, created_at) VALUES (@i,@a,@d,@k,@s,@o,@r,@now) ON CONFLICT DO NOTHING", conn, tx);
        cmd.Parameters.AddWithValue("i", r.Id); cmd.Parameters.AddWithValue("a", r.Attacker);
        cmd.Parameters.AddWithValue("d", (object?)r.Defender ?? DBNull.Value);
        cmd.Parameters.AddWithValue("k", r.Kind); cmd.Parameters.AddWithValue("s", unchecked((long)r.Seed));
        cmd.Parameters.AddWithValue("o", r.Outcome);
        cmd.Parameters.Add(new NpgsqlParameter("r", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(r.Report, StateSerializer.Options) });
        cmd.Parameters.AddWithValue("now", Now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<object?> GetBattleAsync(Guid playerId, Guid battleId, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT report::text FROM battles WHERE id=@i AND (attacker_id=@p OR defender_id=@p)");
        cmd.Parameters.AddWithValue("i", battleId); cmd.Parameters.AddWithValue("p", playerId);
        var json = (string?)await cmd.ExecuteScalarAsync(ct);
        return json == null ? null : JsonDocument.Parse(json).RootElement.Clone();
    }

    private static object BattleReport(Guid id, string kind, BattleResult r, ResourceBag loot, long heroXp) => new
    {
        id, kind, outcome = r.Outcome.ToString(), seed = r.Seed.ToString(),
        attacker = new { start = Stacks(r.AttackerStart), end = Stacks(r.AttackerEnd), dead = r.AttackerDead, wounded = r.AttackerWounded },
        defender = new { start = Stacks(r.DefenderStart), end = Stacks(r.DefenderEnd), dead = r.DefenderDead, wounded = r.DefenderWounded },
        rounds = r.Rounds.Select(x => new { x.Round, x.AttackerLosses, x.DefenderLosses, x.AttackerCrits, x.DefenderCrits }),
        loot = loot.ToDictionary(), heroXp,
    };

    private static object Stacks(Army a) => a.Stacks.Select(s => new { troop = PlayerState.TroopKey(s.Class, s.Tier), count = s.Count });

    // ------------------------------ client view ------------------------------

    public object View(Guid playerId, PlayerState s, SimulationReport? rep)
    {
        var st = s.Settlement;
        var warn = DisasterScheduler.WarningHours(st);
        var upcoming = warn <= 0 ? new List<ActiveEvent>() : disasters.EventsBetween(playerId, Now, Now.AddHours(warn), st.FireLevel);
        return new
        {
            serverTimeUtc = Now,
            resources = st.Resources.ToDictionary(),
            storageCaps = ResourceInfo.All.Where(t => !ResourceInfo.IsPremium(t)).ToDictionary(ResourceInfo.Key, st.StorageCap),
            buildings = st.Buildings.Select(b => new
            {
                b.Id, type = b.Def.Key, b.Level, b.X, b.Y, b.Hp, maxHp = b.MaxHp,
                visualStage = BuildingDefinition.VisualStage(b.Level),
                construction = b.Construction == null ? null : new { b.Construction.TargetLevel, b.Construction.StartUtc, b.Construction.EndUtc },
            }),
            buildQueueSlots = BuildingRules.BuildQueueSlots(st),
            population = new
            {
                count = st.Population.DisplayCount, housing = st.HousingCapacity,
                sick = (int)st.Population.Sick, injured = (int)st.Population.Injured,
                hunger = Math.Round(st.Population.Hunger, 1), thirst = Math.Round(st.Population.Thirst, 1),
                health = Math.Round(st.Population.Health, 1), energy = Math.Round(st.Population.Energy, 1),
                fatigue = Math.Round(st.Population.Fatigue, 1), morale = Math.Round(st.Population.Morale, 1),
                shelter = Math.Round(st.Population.ShelterQuality, 1),
            },
            troops = s.Troops, wounded = s.Wounded,
            training = s.Training.Select(t => new { troop = PlayerState.TroopKey(t.Class, t.Tier), t.Count, t.StartUtc, t.EndUtc }),
            heroes = s.Heroes.Select(h => new { h.Key, h.Level, h.Stars, h.Xp, h.SkillLevel, attack = Math.Round(h.Attack), defense = Math.Round(h.Defense), hp = Math.Round(h.Hp) }),
            activeEvents = disasters.EventsBetween(playerId, Now, Now.AddSeconds(1), st.FireLevel).Where(e => e.IsActiveAt(Now)).Select(EventView),
            upcomingEvents = upcoming.Where(e => e.StartUtc > Now).Select(EventView),
            protectedUntilUtc = s.ProtectedUntilUtc,
            pveLevelCleared = s.PveLevelCleared,
            power = s.Power(),
            sinceLastSync = rep == null ? null : new
            {
                produced = rep.Produced.ToDictionary(), consumed = rep.Consumed.ToDictionary(),
                lostToStorageCap = rep.LostToCap.ToDictionary(), lostToEvents = rep.LostToEvents.ToDictionary(),
                completedBuildings = rep.CompletedBuildingIds, buildingDamage = rep.BuildingDamage,
                newSurvivors = Math.Round(rep.NewSurvivors, 2), survivorsLost = Math.Round(rep.SurvivorsLost, 2),
            },
        };
    }

    private static object EventView(ActiveEvent e) => new { type = e.Type.ToString(), nameAr = DisasterInfo.NameAr(e.Type), e.StartUtc, e.EndUtc, e.Severity };
}
