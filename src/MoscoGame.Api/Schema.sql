-- Schema v3 (room JSON v1). The admission lock makes simultaneous cold starts safe.
SELECT pg_advisory_xact_lock(46732491);
CREATE TABLE IF NOT EXISTS accounts (
    id text PRIMARY KEY, name text NOT NULL, normalized text UNIQUE NOT NULL, hash text NOT NULL,
    created timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE accounts ADD COLUMN IF NOT EXISTS can_invite boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS registration_invites (
    digest text PRIMARY KEY, expires timestamptz NOT NULL DEFAULT now() + interval '24 hours',
    issuer text REFERENCES accounts ON DELETE CASCADE, manager boolean NOT NULL DEFAULT false,
    CHECK (manager = (issuer IS NULL))
);
CREATE INDEX IF NOT EXISTS invite_issuer ON registration_invites(issuer);
CREATE TABLE IF NOT EXISTS rooms (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts, code text UNIQUE NOT NULL,
    state jsonb NOT NULL, updated timestamptz NOT NULL DEFAULT now(), due timestamptz,
    schema_version int NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS due_rooms ON rooms(due) WHERE due IS NOT NULL;
CREATE INDEX IF NOT EXISTS owned_rooms ON rooms(owner_id);
CREATE TABLE IF NOT EXISTS participants (
    room_id text NOT NULL REFERENCES rooms ON DELETE CASCADE,
    user_id text NOT NULL REFERENCES accounts, PRIMARY KEY (room_id, user_id)
);
CREATE INDEX IF NOT EXISTS by_user ON participants(user_id);
CREATE TABLE IF NOT EXISTS sessions (
    digest text PRIMARY KEY, user_id text REFERENCES accounts, room_id text REFERENCES rooms ON DELETE CASCADE,
    expires timestamptz NOT NULL, CHECK (num_nonnulls(user_id, room_id) = 1)
);
CREATE INDEX IF NOT EXISTS expiry ON sessions(expires);
CREATE TABLE IF NOT EXISTS pairing (
    digest text PRIMARY KEY, code text UNIQUE NOT NULL, room_id text REFERENCES rooms ON DELETE CASCADE,
    expires timestamptz NOT NULL DEFAULT now() + interval '3 minutes'
);
CREATE TABLE IF NOT EXISTS devices (
    digest text PRIMARY KEY, room_id text NOT NULL REFERENCES rooms ON DELETE CASCADE, team_id text NOT NULL,
    expires timestamptz NOT NULL DEFAULT now() + interval '12 hours', UNIQUE(room_id,team_id)
);
-- Existing temporary credentials remain temporary. Only a fresh enrolment
-- creates a reusable controller. A binding has its own nonce per assignment.
CREATE TABLE IF NOT EXISTS controllers (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    name text NOT NULL, digest text UNIQUE NOT NULL, last_seen timestamptz,
    UNIQUE (owner_id,name)
);
ALTER TABLE devices ADD COLUMN IF NOT EXISTS controller_id text UNIQUE REFERENCES controllers ON DELETE CASCADE;
ALTER TABLE devices ADD COLUMN IF NOT EXISTS binding_id text;
CREATE INDEX IF NOT EXISTS finished_rooms ON rooms(updated) WHERE state->>'phase'='finished';
CREATE TABLE IF NOT EXISTS commands (
    room_id text NOT NULL REFERENCES rooms ON DELETE CASCADE, actor text NOT NULL, request_id text NOT NULL,
    kind text NOT NULL, revision bigint NOT NULL, result jsonb, created timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (room_id,actor,request_id)
);
CREATE TABLE IF NOT EXISTS cards (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts, data jsonb NOT NULL,
    created timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS card_owner ON cards(owner_id);
-- One active login per account, so two phones cannot both represent the same official.
CREATE UNIQUE INDEX IF NOT EXISTS active_login ON sessions(user_id) WHERE user_id IS NOT NULL;
CREATE TABLE IF NOT EXISTS service_clock (
    id int PRIMARY KEY CHECK(id=1), last_seen timestamptz NOT NULL
);
CREATE TABLE IF NOT EXISTS generation_usage (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    account_id text NOT NULL REFERENCES accounts, day date NOT NULL,
    game text NOT NULL, created timestamptz NOT NULL DEFAULT now(),
    status text NOT NULL DEFAULT 'reserved', tokens int
);
CREATE INDEX IF NOT EXISTS generation_by_day ON generation_usage(day);
