using System.Text.Json;
using System.Text.Json.Serialization;
using IslandSurvival.Core;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Combat;
using IslandSurvival.Core.Resources;
using IslandSurvival.Server.Api;
using IslandSurvival.Server.Auth;
using IslandSurvival.Server.Data;
using IslandSurvival.Server.Game;
using Npgsql;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// Secrets come from environment variables / server config only — never from the app bundle.
var pg = builder.Configuration.GetConnectionString("Postgres") ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured");
builder.Services.AddSingleton(NpgsqlDataSource.Create(pg));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SessionService>();
builder.Services.AddSingleton<DisasterScheduler>();
builder.Services.AddSingleton<GameService>();

var redisConn = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisConn))
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConn));
builder.Services.AddSingleton<RateLimiter>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
});

var app = builder.Build();

if (!app.Configuration.GetValue("Database:SkipMigrations", false))
    await Migrator.MigrateAsync(app.Services.GetRequiredService<NpgsqlDataSource>(), app.Logger);

if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseMiddleware<RateLimitMiddleware>();

app.MapGet("/health", async (NpgsqlDataSource db) =>
{
    await using var cmd = db.CreateCommand("SELECT 1");
    await cmd.ExecuteScalarAsync();
    return Results.Ok(new { status = "ok", time = DateTime.UtcNow });
});

app.MapGameApi();
app.Run();

public partial class Program;
