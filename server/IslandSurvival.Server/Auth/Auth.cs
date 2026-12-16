using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;

namespace IslandSurvival.Server.Auth;

/// <summary>PBKDF2-SHA256, 210k iterations, per-password salt. Format: v1$iter$salt$hash (base64).</summary>
public static class PasswordHasher
{
    private const int Iterations = 210_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"v1${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "v1") return false;
        int iter = int.Parse(parts[1]);
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

public static partial class UsernameRules
{
    // Arabic letters, Latin letters, digits, underscore. 3–20 chars.
    [GeneratedRegex(@"^[\p{IsArabic}A-Za-z0-9_]{3,20}$")]
    private static partial Regex Allowed();

    public static bool IsValid(string? name) => name != null && Allowed().IsMatch(name);
    public static string Normalize(string name) => name.Trim().ToLowerInvariant();
}

public sealed record AuthedPlayer(Guid Id, string Username, bool IsAdmin);

/// <summary>
/// Opaque bearer tokens: 32 random bytes sent to the client, only the SHA-256 hash is stored.
/// A stolen database therefore cannot be used to impersonate players.
/// </summary>
public sealed class SessionService(NpgsqlDataSource db, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public async Task<string> CreateAsync(Guid playerId, string? device, CancellationToken ct)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = clock.GetUtcNow();
        await using var cmd = db.CreateCommand("INSERT INTO sessions(token_hash, player_id, created_at, expires_at, device) VALUES (@h,@p,@c,@e,@d)");
        cmd.Parameters.AddWithValue("h", HashToken(token));
        cmd.Parameters.AddWithValue("p", playerId);
        cmd.Parameters.AddWithValue("c", now);
        cmd.Parameters.AddWithValue("e", now + Lifetime);
        cmd.Parameters.AddWithValue("d", (object?)device?[..Math.Min(device.Length, 100)] ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
        return token;
    }

    public async Task<AuthedPlayer?> ValidateAsync(string token, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(
            "SELECT p.id, p.username, p.is_admin FROM sessions s JOIN players p ON p.id = s.player_id " +
            "WHERE s.token_hash=@h AND s.expires_at > @now AND NOT p.is_banned");
        cmd.Parameters.AddWithValue("h", HashToken(token));
        cmd.Parameters.AddWithValue("now", clock.GetUtcNow());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new AuthedPlayer(r.GetGuid(0), r.GetString(1), r.GetBoolean(2));
    }

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("DELETE FROM sessions WHERE token_hash=@h");
        cmd.Parameters.AddWithValue("h", HashToken(token));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
