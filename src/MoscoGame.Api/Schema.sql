-- Schema v8 (room JSON v1). The admission lock makes simultaneous cold starts safe.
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
ALTER TABLE rooms ADD COLUMN IF NOT EXISTS lab boolean NOT NULL DEFAULT false;
-- Test seats are owner-controlled projections, never login credentials.
CREATE TABLE IF NOT EXISTS lab_seats (
    room_id text NOT NULL REFERENCES rooms ON DELETE CASCADE,
    id text NOT NULL, ordinal integer NOT NULL CHECK (ordinal BETWEEN 1 AND 26),
    name text NOT NULL, television boolean NOT NULL, online boolean NOT NULL DEFAULT true,
    PRIMARY KEY (room_id,id), UNIQUE (room_id,ordinal)
);
CREATE TABLE IF NOT EXISTS participants (
    room_id text NOT NULL REFERENCES rooms ON DELETE CASCADE,
    user_id text NOT NULL REFERENCES accounts, PRIMARY KEY (room_id, user_id)
);
CREATE INDEX IF NOT EXISTS by_user ON participants(user_id);
CREATE TABLE IF NOT EXISTS sessions (
    digest text PRIMARY KEY, user_id text REFERENCES accounts, room_id text REFERENCES rooms ON DELETE CASCADE,
    expires timestamptz NOT NULL, CHECK (num_nonnulls(user_id, room_id) = 1)
);
-- Room-scoped guest identities live only as long as their session. Existing room
-- sessions with no guest_id continue to represent read-only televisions.
ALTER TABLE sessions ADD COLUMN IF NOT EXISTS guest_id text;
ALTER TABLE sessions ADD COLUMN IF NOT EXISTS guest_name text CHECK (
    (guest_id IS NULL AND guest_name IS NULL) OR
    (guest_id IS NOT NULL AND guest_name IS NOT NULL AND room_id IS NOT NULL)
);
CREATE UNIQUE INDEX IF NOT EXISTS guest_identity ON sessions(guest_id) WHERE guest_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS guest_roster ON sessions(room_id) WHERE guest_id IS NOT NULL;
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
CREATE TABLE IF NOT EXISTS chat_links (
    owner_id text PRIMARY KEY REFERENCES accounts ON DELETE CASCADE,
    digest text UNIQUE NOT NULL
);

-- A screen has a permanent identity and at most one read-only room assignment.
-- The short pairing challenge is separate from the long-lived device credential.
CREATE TABLE IF NOT EXISTS screens (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    name text NOT NULL, digest text UNIQUE, last_seen timestamptz,
    room_id text REFERENCES rooms ON DELETE SET NULL, UNIQUE(owner_id,name)
);
CREATE INDEX IF NOT EXISTS screens_room ON screens(room_id);
ALTER TABLE pairing ADD COLUMN IF NOT EXISTS screen_id text UNIQUE REFERENCES screens ON DELETE CASCADE;

-- Lease each Echo remote to at most one room during playback.
CREATE TABLE IF NOT EXISTS music_players (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    name text NOT NULL, digest text UNIQUE NOT NULL, client text, seen timestamptz,
    room_id text UNIQUE REFERENCES rooms ON DELETE SET NULL,
    UNIQUE (owner_id,name)
);
ALTER TABLE rooms ADD COLUMN IF NOT EXISTS tv_seen timestamptz;

-- Private configuration stays out of the public room state, commands and hub.
ALTER TABLE accounts ADD COLUMN IF NOT EXISTS generation_settings jsonb;
ALTER TABLE accounts ADD COLUMN IF NOT EXISTS game_settings jsonb;
ALTER TABLE rooms ADD COLUMN IF NOT EXISTS generation jsonb;
-- Materialize archive preferences in legacy boards, manual presets and repeat
-- settings. Older sources without an audience used the general profile (or the
-- separate sketch filter). The extended deck format used zero for all levels.
-- The result has no legacy -1 or deck zero, so a restart never reinterprets it.
DO $$
DECLARE
    r record;
    entry record;
    field text[];
    doc jsonb;
    level int;
BEGIN
    FOR r IN SELECT id,state,generation FROM rooms WHERE schema_version=1 AND
        (state @? '$.board.sources.* ? (@.difficulty == -1 || (@.mode == "deck" && @.difficulty == 0))'
         OR generation @? '$.preferences.* ? (@.difficulty == -1 || (@.mode == "deck" && @.difficulty == 0))'
         OR generation @? '$.repeat.sources.* ? (@.difficulty == -1 || (@.mode == "deck" && @.difficulty == 0))')
        FOR UPDATE
    LOOP
        doc := jsonb_build_object('state',r.state,'generation',r.generation);
        FOR field IN VALUES (ARRAY['state','board','sources']),
            (ARRAY['generation','repeat','sources']), (ARRAY['generation','preferences'])
        LOOP
            IF jsonb_typeof(doc #> field) IS DISTINCT FROM 'object' THEN CONTINUE; END IF;
            FOR entry IN SELECT * FROM jsonb_each(doc #> field) LOOP
                IF entry.value->>'difficulty'='-1' OR
                   (entry.value->>'mode'='deck' AND entry.value->>'difficulty'='0') THEN
                    level := 6;
                    IF entry.value->>'difficulty'='0' AND NOT (entry.value ? 'audience') THEN
                        level := CASE WHEN entry.key='sketch' THEN
                            (doc #>> (field[1:2] || ARRAY['sketchFilter','difficulty']))::int
                            WHEN field[2]='repeat' THEN (r.generation #>> '{repeat,profile,difficulty}')::int
                            ELSE (r.generation #>> '{profile,difficulty}')::int END;
                        IF level IS NULL OR level NOT BETWEEN 1 AND 3 THEN level := 6; END IF;
                    END IF;
                    doc := jsonb_set(doc,field || ARRAY[entry.key,'difficulty'],to_jsonb(level));
                END IF;
            END LOOP;
        END LOOP;
        UPDATE rooms SET state=doc->'state',generation=CASE WHEN r.generation IS NOT NULL THEN doc->'generation' END WHERE id=r.id;
    END LOOP;
END $$;

-- Only factory cards were stored here. Existing user decks and live turns are independent.
DROP TABLE IF EXISTS starter_cards;

-- Uploaded photos and the prepared sequence live in the backed-up PostgreSQL
-- volume. Neither image data nor unplayed frames are embedded in room JSON.
CREATE TABLE IF NOT EXISTS portraits (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    scope text NOT NULL CHECK(scope IN ('private','global','room')),
    room_id text REFERENCES rooms ON DELETE CASCADE,
    person_id text NOT NULL, mask boolean NOT NULL, active boolean NOT NULL,
    metadata jsonb NOT NULL, fingerprint text NOT NULL, pixels bytea NOT NULL,
    CHECK ((scope='room')=(room_id IS NOT NULL)), CHECK(octet_length(pixels)=691200)
);
-- Existing rows are raw RGB; new rows may use lossless zlib. Preserve old data.
ALTER TABLE portraits ADD COLUMN IF NOT EXISTS compressed boolean NOT NULL DEFAULT false;
ALTER TABLE portraits DROP CONSTRAINT IF EXISTS portraits_pixels_check;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid='portraits'::regclass
        AND conname='portrait_storage_size') THEN
        ALTER TABLE portraits ADD CONSTRAINT portrait_storage_size CHECK (
            (NOT compressed AND octet_length(pixels)=691200) OR
            (compressed AND octet_length(pixels) BETWEEN 1 AND 691199));
    END IF;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS portrait_image ON portraits(owner_id,scope,coalesce(room_id,''),fingerprint);
CREATE INDEX IF NOT EXISTS portrait_owner ON portraits(owner_id,room_id);
CREATE INDEX IF NOT EXISTS shared_portraits ON portraits(scope) WHERE scope='global';
CREATE TABLE IF NOT EXISTS portrait_frames (
    room_id text NOT NULL REFERENCES rooms ON DELETE CASCADE,
    frame_key text NOT NULL, pixels bytea NOT NULL,
    PRIMARY KEY (room_id,frame_key)
);

-- Playback state for activated Echo remotes. Legacy catalogs are never read.
ALTER TABLE music_players ADD COLUMN IF NOT EXISTS output_name text;
CREATE TABLE IF NOT EXISTS echo_remotes (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    name text NOT NULL, digest text UNIQUE NOT NULL, expires timestamptz,
    room_id text REFERENCES rooms ON DELETE SET NULL, UNIQUE(owner_id,name)
);

-- Older versions leased local readers to rooms. Only Echo can release a lease now.
-- The predicate is idempotent and preserves every Echo, catalog and credential.
UPDATE music_players AS p SET room_id=NULL
WHERE p.room_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM echo_remotes AS e WHERE e.id=p.id);

-- Opaque binding between an ASK device and a specific native connector output.
ALTER TABLE echo_remotes ADD COLUMN IF NOT EXISTS voice_key text;
ALTER TABLE echo_remotes ADD COLUMN IF NOT EXISTS voice_output text;
CREATE UNIQUE INDEX IF NOT EXISTS echo_voice_key ON echo_remotes(voice_key) WHERE voice_key IS NOT NULL;

-- Only the reviewed person record and committed portraits survive publication.
CREATE TABLE IF NOT EXISTS person_batches (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    options jsonb NOT NULL, target integer NOT NULL CHECK(target BETWEEN 1 AND 1000),
    state text NOT NULL DEFAULT 'queued' CHECK(state IN ('queued','running','paused','partial','complete','cancelled')),
    reason text NOT NULL DEFAULT '', attempts integer NOT NULL DEFAULT 0,
    turn_at timestamptz NOT NULL DEFAULT now(), created timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE person_batches ADD COLUMN IF NOT EXISTS generation int NOT NULL DEFAULT 1;
CREATE TABLE IF NOT EXISTS person_drafts (
    id text PRIMARY KEY, batch_id text NOT NULL REFERENCES person_batches ON DELETE CASCADE,
    sheet jsonb NOT NULL, model text NOT NULL, state text NOT NULL DEFAULT 'search',
    revision int NOT NULL DEFAULT 1, page int NOT NULL DEFAULT 0, note text NOT NULL DEFAULT '',
    created timestamptz NOT NULL DEFAULT clock_timestamp(), position timestamptz NOT NULL DEFAULT clock_timestamp(),
    CHECK(state IN ('search','ready','manual','missing','approved','rejected'))
);
CREATE INDEX IF NOT EXISTS drafts_by_batch ON person_drafts(batch_id,state);
CREATE INDEX IF NOT EXISTS drafts_waiting ON person_drafts(batch_id) WHERE state='search';
CREATE TABLE IF NOT EXISTS person_photos (
    id text PRIMARY KEY, draft_id text NOT NULL REFERENCES person_drafts ON DELETE CASCADE,
    info jsonb NOT NULL, jpeg bytea NOT NULL CHECK(octet_length(jpeg) BETWEEN 1 AND 500000)
);
CREATE INDEX IF NOT EXISTS photos_by_draft ON person_photos(draft_id);
-- Retire messages from the old search without resuming paused batches or replacing photos.
UPDATE person_drafts d SET note='Ricerca precedente interrotta. Riprova o carica una foto.'
FROM person_batches b WHERE b.id=d.batch_id AND b.state IN ('running','paused')
    AND jsonb_exists(b.options,'alternativeSources') AND d.state='missing'
    AND (d.note ILIKE '%Google%' OR d.note LIKE 'Browser della ricerca foto%');
UPDATE person_batches SET options=options-'alternativeSources',
    reason=CASE WHEN state='paused' AND (reason ILIKE '%Google%' OR reason LIKE 'Tre ricerche consecutive%'
        OR reason LIKE 'Verifica conclusa%') THEN 'Lotto in pausa. Puoi riprovare le foto mancanti o caricarle a mano.'
        ELSE reason END
WHERE jsonb_exists(options,'alternativeSources');
CREATE TABLE IF NOT EXISTS people (
    person_id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    scope text NOT NULL CHECK(scope IN ('private','global')), name_key text NOT NULL,
    sheet jsonb NOT NULL, origin text UNIQUE NOT NULL, approved timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS public_person ON people(name_key) WHERE scope='global';
CREATE UNIQUE INDEX IF NOT EXISTS owner_person ON people(owner_id,name_key);

-- One private, replaceable prefetch slot per room. Never joined by View.
CREATE TABLE IF NOT EXISTS board_jobs (
    room_id text PRIMARY KEY REFERENCES rooms ON DELETE CASCADE,
    slot int NOT NULL, game text NOT NULL, ticket text NOT NULL, payload jsonb,
    queued timestamptz NOT NULL DEFAULT now()
);
-- Keep the next rendered sequence separate from the current, playable frames.
ALTER TABLE board_jobs ADD COLUMN IF NOT EXISTS morph_frames bytea[];
CREATE INDEX IF NOT EXISTS pending_board ON board_jobs(queued) WHERE payload IS NULL;
CREATE TABLE IF NOT EXISTS seat_codes (
    digest text PRIMARY KEY, room_id text NOT NULL REFERENCES rooms ON DELETE CASCADE,
    guest_id text UNIQUE NOT NULL, expires timestamptz NOT NULL
);

-- Drawing jobs and review records are separate from imported cards. A saved
-- room keeps its active snapshot even if a future draw is withdrawn.
CREATE TABLE IF NOT EXISTS sketch_batches (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    options jsonb NOT NULL, target int NOT NULL CHECK(target BETWEEN 1 AND 1000),
    produced int NOT NULL DEFAULT 0, attempts int NOT NULL DEFAULT 0,
    state text NOT NULL DEFAULT 'queued' CHECK(state IN ('queued','running','paused','partial','complete','cancelled')),
    revision int NOT NULL DEFAULT 1, reason text NOT NULL DEFAULT '',
    created timestamptz NOT NULL DEFAULT now(), turn_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE(id,owner_id)
);
-- Generation has its own revision so a review decision does not discard an
-- in-flight drawing.
ALTER TABLE sketch_batches ADD COLUMN IF NOT EXISTS review_revision int NOT NULL DEFAULT 1;
CREATE TABLE IF NOT EXISTS sketches (
    id text PRIMARY KEY, owner_id text NOT NULL, batch_id text NOT NULL,
    FOREIGN KEY(batch_id,owner_id) REFERENCES sketch_batches(id,owner_id) ON DELETE CASCADE,
    scope text NOT NULL CHECK(scope IN ('private','global')),
    state text NOT NULL DEFAULT 'draft' CHECK(state IN ('draft','approved','redraw')),
    revision int NOT NULL DEFAULT 1, card jsonb NOT NULL, answer_key text NOT NULL,
    category text NOT NULL, difficulty int NOT NULL CHECK(difficulty BETWEEN 1 AND 3),
    audience text NOT NULL, model text NOT NULL, note text NOT NULL DEFAULT '',
    created timestamptz NOT NULL DEFAULT now(), UNIQUE(owner_id,answer_key)
);
CREATE UNIQUE INDEX IF NOT EXISTS sketch_public ON sketches(answer_key) WHERE scope='global' AND state='approved';
CREATE INDEX IF NOT EXISTS sketch_batch ON sketches(batch_id);
CREATE INDEX IF NOT EXISTS sketch_redraw ON sketches(created) WHERE state='redraw';

-- Pre-generated material. Only approved cards are eligible for play.
CREATE TABLE IF NOT EXISTS prepared_batches (
    id text PRIMARY KEY, owner_id text NOT NULL REFERENCES accounts ON DELETE CASCADE,
    kind text NOT NULL, options jsonb NOT NULL,
    target int NOT NULL CHECK(target BETWEEN 1 AND 1000),
    produced int NOT NULL DEFAULT 0 CHECK(produced BETWEEN 0 AND target), attempts int NOT NULL DEFAULT 0,
    state text NOT NULL DEFAULT 'queued' CHECK(state IN ('queued','running','paused','partial','complete','cancelled')),
    revision int NOT NULL DEFAULT 1, generation int NOT NULL DEFAULT 1, reason text NOT NULL DEFAULT '',
    created timestamptz NOT NULL DEFAULT now(), turn_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE(id,owner_id,kind)
);
ALTER TABLE prepared_batches ADD COLUMN IF NOT EXISTS last_rejection text NOT NULL DEFAULT '';
CREATE TABLE IF NOT EXISTS prepared_cards (
    id text PRIMARY KEY, owner_id text NOT NULL, kind text NOT NULL, batch_id text NOT NULL,
    scope text NOT NULL CHECK(scope IN ('private','global')),
    state text NOT NULL DEFAULT 'draft' CHECK(state IN ('draft','approved')),
    card jsonb NOT NULL, answer_key text NOT NULL, difficulty int NOT NULL CHECK(difficulty BETWEEN 1 AND 3),
    genre text NOT NULL DEFAULT '', decade int NOT NULL DEFAULT 0, amazon jsonb NOT NULL DEFAULT '{}',
    revision int NOT NULL DEFAULT 1, ordinal int NOT NULL,
    FOREIGN KEY(batch_id,owner_id,kind) REFERENCES prepared_batches(id,owner_id,kind) ON DELETE CASCADE,
    UNIQUE(owner_id,kind,answer_key), UNIQUE(batch_id,ordinal)
);
CREATE UNIQUE INDEX IF NOT EXISTS prepared_public ON prepared_cards(kind,answer_key)
    WHERE state='approved' AND scope='global';
ALTER TABLE prepared_cards ADD COLUMN IF NOT EXISTS needs_review boolean NOT NULL DEFAULT false;

-- Generation is one persistent FIFO across all three archives for each owner.
-- Keep progress and state on the original rows so card writes, invalidation of
-- late responses and activation of the next batch share one transaction.
DROP INDEX IF EXISTS pending_batch;
DROP INDEX IF EXISTS sketch_active;
DROP INDEX IF EXISTS prepared_active;
CREATE SEQUENCE IF NOT EXISTS generation_position;
CREATE TABLE IF NOT EXISTS generation_controls (
    owner_id text PRIMARY KEY REFERENCES accounts ON DELETE CASCADE,
    paused boolean NOT NULL DEFAULT false, reason text NOT NULL DEFAULT '',
    blocked_id text NOT NULL DEFAULT '', retry_at timestamptz, failures int NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS due_generation_retry ON generation_controls(retry_at) WHERE paused AND retry_at IS NOT NULL;
DO $queue$
DECLARE
    t text;
    old record;
BEGIN
    FOREACH t IN ARRAY ARRAY['prepared_batches','person_batches','sketch_batches'] LOOP
        EXECUTE format('ALTER TABLE %I
            DROP CONSTRAINT IF EXISTS %I, DROP CONSTRAINT IF EXISTS %I,
            ADD COLUMN IF NOT EXISTS queue_order bigint,
            ADD COLUMN IF NOT EXISTS started boolean NOT NULL DEFAULT false,
            ADD COLUMN IF NOT EXISTS wave text', t, t||'_target_check', t||'_state_check');
        EXECUTE format('ALTER TABLE %I
            ADD CONSTRAINT %I CHECK(target BETWEEN 1 AND 1000),
            ADD CONSTRAINT %I CHECK(state IN (''queued'',''running'',''paused'',''partial'',''complete'',''cancelled'')),
            ALTER COLUMN state SET DEFAULT ''queued'',
            ALTER COLUMN queue_order SET DEFAULT nextval(''generation_position'')',
            t,t||'_target_check',t||'_state_check');
    END LOOP;

    -- Older servers could have three running batches for the same owner.
    -- Migrate those rows once in creation order, leaving manual pauses intact.
    UPDATE person_batches b SET state='complete'
        WHERE queue_order IS NULL AND state='running'
          AND (SELECT count(*) FROM person_drafts d WHERE d.batch_id=b.id AND d.state<>'rejected')>=target
          AND NOT EXISTS(SELECT 1 FROM person_drafts d WHERE d.batch_id=b.id AND d.state='search');
    FOR old IN
        SELECT *,first_value(id) OVER (PARTITION BY owner_id,(state IN ('running','paused')) ORDER BY created,id) AS group_id,
            row_number() OVER (PARTITION BY owner_id,state ORDER BY created,id) AS position
        FROM (
            SELECT 'prepared_batches' AS src,id,owner_id,state,created FROM prepared_batches WHERE queue_order IS NULL
            UNION ALL SELECT 'person_batches',id,owner_id,state,created FROM person_batches WHERE queue_order IS NULL
            UNION ALL SELECT 'sketch_batches',id,owner_id,state,created FROM sketch_batches WHERE queue_order IS NULL
        ) legacy ORDER BY created,id
    LOOP
        EXECUTE format('UPDATE %I SET queue_order=nextval(''generation_position''),started=true,wave=$2,state=$3 WHERE id=$1',old.src)
        USING old.id,CASE WHEN old.state IN ('running','paused') THEN old.group_id ELSE old.id END,
            CASE WHEN old.state='running' AND old.position>1 THEN 'queued' ELSE old.state END;
    END LOOP;
    FOREACH t IN ARRAY ARRAY['prepared_batches','person_batches','sketch_batches'] LOOP
        EXECUTE format('ALTER TABLE %I ALTER COLUMN queue_order SET NOT NULL, ALTER COLUMN wave SET NOT NULL',t);
        EXECUTE format('CREATE INDEX IF NOT EXISTS %I ON %I(owner_id,queue_order)',t||'_fifo',t);
        EXECUTE format('CREATE UNIQUE INDEX IF NOT EXISTS %I ON %I(owner_id) WHERE state=''running''',t||'_running',t);
    END LOOP;
END $queue$;

CREATE OR REPLACE VIEW generation_queue AS
SELECT id,owner_id,kind,state,reason,options,target,produced,attempts,revision,wave,created,queue_order,started,
    (SELECT count(*)::int FROM prepared_cards c WHERE c.batch_id=b.id AND c.state='approved') AS approved
FROM prepared_batches b
UNION ALL
SELECT id,owner_id,'sketch',state,reason,options,target,produced,attempts,review_revision,wave,created,queue_order,started,
    (SELECT count(*)::int FROM sketches s WHERE s.batch_id=b.id AND s.state='approved')
FROM sketch_batches b
UNION ALL
SELECT id,owner_id,'people',state,reason,options,target,
    (SELECT count(*)::int FROM person_drafts d WHERE d.batch_id=b.id AND d.state<>'rejected'),
    attempts,generation,wave,created,queue_order,started,
    (SELECT count(*)::int FROM person_drafts d WHERE d.batch_id=b.id AND d.state='approved')
FROM person_batches b;

-- User decks. Rerunning the migration never rewrites personal cards or approvals.
ALTER TABLE prepared_batches DROP CONSTRAINT IF EXISTS prepared_batches_kind_check;
ALTER TABLE prepared_batches ADD CONSTRAINT prepared_batches_kind_check
    CHECK(kind IN ('song','words','draw','lips','quiz','discover','guillotine','mime','person','order'));
ALTER TABLE cards ADD COLUMN IF NOT EXISTS difficulty int NOT NULL DEFAULT 0 CHECK(difficulty BETWEEN 0 AND 3);
ALTER TABLE cards ADD COLUMN IF NOT EXISTS active boolean NOT NULL DEFAULT true;
ALTER TABLE cards ADD COLUMN IF NOT EXISTS revision int NOT NULL DEFAULT 1;
ALTER TABLE cards ADD COLUMN IF NOT EXISTS deck text NOT NULL DEFAULT '';
ALTER TABLE cards ADD COLUMN IF NOT EXISTS plays bigint NOT NULL DEFAULT 0;
ALTER TABLE prepared_cards ADD COLUMN IF NOT EXISTS deck text NOT NULL DEFAULT '';
ALTER TABLE prepared_cards ADD COLUMN IF NOT EXISTS plays bigint NOT NULL DEFAULT 0;
ALTER TABLE sketches ADD COLUMN IF NOT EXISTS deck text NOT NULL DEFAULT '';
ALTER TABLE sketches ADD COLUMN IF NOT EXISTS plays bigint NOT NULL DEFAULT 0;
ALTER TABLE portraits ADD COLUMN IF NOT EXISTS deck text NOT NULL DEFAULT '';
ALTER TABLE portraits ADD COLUMN IF NOT EXISTS plays bigint NOT NULL DEFAULT 0;
ALTER TABLE people ADD COLUMN IF NOT EXISTS deck text NOT NULL DEFAULT '';
ALTER TABLE people ADD COLUMN IF NOT EXISTS plays bigint NOT NULL DEFAULT 0;

-- Only people reviewed with a photo are playable. Prior releases allowed
-- several standalone uploads with the same person identifier. Link only an
-- unambiguous original, once. Others can be reviewed in the person editor.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid='people'::regclass
            AND attname='portrait_id' AND NOT attisdropped) THEN
        ALTER TABLE people ADD COLUMN portrait_id text UNIQUE
            REFERENCES portraits(id) ON UPDATE CASCADE ON DELETE SET NULL;
        UPDATE people p SET portrait_id=f.photo
        FROM (SELECT person_id,owner_id,scope,min(id) AS photo
              FROM portraits WHERE NOT mask AND room_id IS NULL
              GROUP BY person_id,owner_id,scope HAVING count(*)=1) f
        WHERE f.person_id=p.person_id AND f.owner_id=p.owner_id AND f.scope=p.scope;
        -- Re-render old queued rounds with the fixed opening and reviewed target.
        -- Current frames, saved matches and historical source files are untouched.
        UPDATE board_jobs SET payload=NULL,morph_frames=NULL WHERE game='morph';
    END IF;
END $$;

-- Existing standalone files, masks and room photos remain stored but are
-- not sources for a new game. Membership and deck come from the person.
CREATE OR REPLACE VIEW portrait_catalog AS
SELECT f.id,p.person_id,p.owner_id,p.scope,f.room_id,f.mask,f.active,f.metadata,f.plays,
    coalesce(nullif(p.deck,''),'Personaggi approvati') AS deck,true AS approved_person
FROM people p JOIN portraits f ON f.id=p.portrait_id AND f.person_id=p.person_id
    AND f.owner_id=p.owner_id AND f.scope=p.scope AND NOT f.mask AND f.room_id IS NULL;

-- One projection of the source records, never a second copy of the playable pool.
CREATE OR REPLACE VIEW deck_entries AS
SELECT 'import'::text AS origin, id, owner_id, data->>'game' AS game,
    coalesce(nullif(deck,''),'Carte importate') AS deck, 'private'::text AS scope,
    CASE WHEN active THEN 'approved' ELSE 'withdrawn' END AS state, revision, plays,
    difficulty, ''::text AS category, data AS body, NULL::text AS room_id
FROM cards WHERE data->>'game'<>'morph'
UNION ALL
SELECT CASE WHEN p.kind='song' THEN 'song' ELSE 'prepared' END, p.id, p.owner_id,
    CASE WHEN p.kind='song' THEN 'music' ELSE p.kind END,
    coalesce(nullif(p.deck,''),CASE WHEN p.kind='song' THEN 'Canzoni' ELSE 'Carte preparate' END),
    p.scope,p.state,p.revision,p.plays,p.difficulty,coalesce(nullif(p.genre,''),nullif(b.options->>'category',''),b.options->>'topic',''),p.card,NULL
FROM prepared_cards p JOIN prepared_batches b ON p.batch_id=b.id
UNION ALL
SELECT 'sketch',id,owner_id,'sketch',coalesce(nullif(deck,''),'Disegni'),scope,state,revision,plays,
    difficulty,category,card,NULL FROM sketches
UNION ALL
SELECT 'people',p.person_id,p.owner_id,g.game,coalesce(nullif(p.deck,''),'Personaggi approvati'),p.scope,
    CASE WHEN f.active THEN 'approved' ELSE 'withdrawn' END,
    1,CASE WHEN g.game='morph' THEN f.plays ELSE p.plays END,
    (p.sheet->>'difficulty')::int,p.sheet->>'category',p.sheet,NULL
FROM people p LEFT JOIN portrait_catalog f ON p.portrait_id=f.id
CROSS JOIN (VALUES ('person'),('morph')) AS g(game)
WHERE g.game='person' OR f.id IS NOT NULL;

-- Anonymous round outcomes. No account, room, participant, timestamp or submitted text.
-- A song can be used either for listening or for progressive clues.
CREATE TABLE IF NOT EXISTS card_statistics (
    origin text NOT NULL,
    card_id text NOT NULL,
    game text NOT NULL,
    plays bigint NOT NULL DEFAULT 0,
    correct bigint NOT NULL DEFAULT 0,
    incorrect bigint NOT NULL DEFAULT 0,
    skipped bigint NOT NULL DEFAULT 0,
    timeouts bigint NOT NULL DEFAULT 0,
    elapsed_ms bigint NOT NULL DEFAULT 0,
    clues_shown bigint NOT NULL DEFAULT 0,
    PRIMARY KEY (origin,card_id,game)
);

-- Persist the unused reserve and attempted subjects across a pause or restart.
CREATE TABLE IF NOT EXISTS editorial_plans (
    batch_id text PRIMARY KEY, level int NOT NULL DEFAULT 0,
    remaining text[] NOT NULL DEFAULT '{}', spent text[] NOT NULL DEFAULT '{}'
);
CREATE TABLE IF NOT EXISTS generation_stats (
    batch_id text PRIMARY KEY, stats jsonb NOT NULL
);
CREATE OR REPLACE FUNCTION delete_editorial_plan() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    DELETE FROM editorial_plans WHERE batch_id=OLD.id;
    DELETE FROM generation_stats WHERE batch_id=OLD.id;
    RETURN OLD;
END $$;
CREATE OR REPLACE TRIGGER clear_editorial_plan AFTER DELETE ON prepared_batches
    FOR EACH ROW EXECUTE FUNCTION delete_editorial_plan();
CREATE OR REPLACE TRIGGER clear_editorial_plan AFTER DELETE ON person_batches
    FOR EACH ROW EXECUTE FUNCTION delete_editorial_plan();
CREATE OR REPLACE TRIGGER clear_editorial_plan AFTER DELETE ON sketch_batches
    FOR EACH ROW EXECUTE FUNCTION delete_editorial_plan();

-- Existing/imported questions use their own prompt and answer. Invalidate the
-- original fact on a manual rewrite so a later plan never sees stale exclusions.
ALTER TABLE prepared_cards ADD COLUMN IF NOT EXISTS editorial_summary text NOT NULL DEFAULT '';
CREATE OR REPLACE FUNCTION invalidate_question_summary() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.card->>'prompt' IS DISTINCT FROM OLD.card->>'prompt' OR
       NEW.card->>'answer' IS DISTINCT FROM OLD.card->>'answer' THEN
        NEW.editorial_summary='';
    END IF;
    RETURN NEW;
END $$;
CREATE OR REPLACE TRIGGER clear_question_summary BEFORE UPDATE OF card ON prepared_cards
    FOR EACH ROW EXECUTE FUNCTION invalidate_question_summary();
