-- Island Survival — initial schema
CREATE TABLE IF NOT EXISTS players (
    id              uuid PRIMARY KEY,
    username        text NOT NULL,
    username_norm   text NOT NULL UNIQUE,
    password_hash   text NOT NULL,
    created_at      timestamptz NOT NULL,
    last_seen_at    timestamptz NOT NULL,
    is_banned       boolean NOT NULL DEFAULT false,
    is_admin        boolean NOT NULL DEFAULT false
);

CREATE TABLE IF NOT EXISTS sessions (
    token_hash      bytea PRIMARY KEY,
    player_id       uuid NOT NULL REFERENCES players(id) ON DELETE CASCADE,
    created_at      timestamptz NOT NULL,
    expires_at      timestamptz NOT NULL,
    device          text
);
CREATE INDEX IF NOT EXISTS ix_sessions_player ON sessions(player_id);

-- One row per player; the whole simulated state as JSON, guarded by row locks + version.
CREATE TABLE IF NOT EXISTS player_state (
    player_id       uuid PRIMARY KEY REFERENCES players(id) ON DELETE CASCADE,
    state           jsonb NOT NULL,
    version         bigint NOT NULL DEFAULT 1,
    power           bigint NOT NULL DEFAULT 0,
    fire_level      int NOT NULL DEFAULT 1,
    updated_at      timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_player_state_power ON player_state(power DESC);

-- Idempotency: a repeated request with the same key returns the stored response (no double spend).
CREATE TABLE IF NOT EXISTS idempotency (
    player_id       uuid NOT NULL REFERENCES players(id) ON DELETE CASCADE,
    key             text NOT NULL,
    status_code     int NOT NULL,
    response        jsonb NOT NULL,
    created_at      timestamptz NOT NULL,
    PRIMARY KEY (player_id, key)
);

CREATE TABLE IF NOT EXISTS battles (
    id              uuid PRIMARY KEY,
    attacker_id     uuid NOT NULL REFERENCES players(id) ON DELETE CASCADE,
    defender_id     uuid REFERENCES players(id) ON DELETE SET NULL,
    kind            text NOT NULL,
    seed            bigint NOT NULL,
    outcome         text NOT NULL,
    report          jsonb NOT NULL,
    created_at      timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_battles_attacker ON battles(attacker_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_battles_defender ON battles(defender_id, created_at DESC);

CREATE TABLE IF NOT EXISTS audit_log (
    id              bigserial PRIMARY KEY,
    player_id       uuid,
    action          text NOT NULL,
    data            jsonb,
    ip              text,
    created_at      timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_audit_player ON audit_log(player_id, created_at DESC);
