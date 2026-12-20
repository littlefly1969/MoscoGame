#!/usr/bin/env bash
# Isolated fixture only. Never resolve a Compose project or use a caller's database.
set -euo pipefail
cd "$(dirname "$0")/../.."
bash -n deploy/reset-content.sh
image=$(awk '$1=="image:" && $2 ~ /^postgres:/ {print $2; exit}' deploy/compose.yaml)
[[ $image =~ ^postgres:18@sha256:[0-9a-f]{64}$ ]]
db=$(docker run -d --network none --tmpfs /var/lib/postgresql:rw,size=512m \
    -e POSTGRES_DB=mosco -e POSTGRES_PASSWORD=fixture -e MOSCO_DB_PASSWORD=fixture "$image")
[[ $db =~ ^[0-9a-f]{64}$ ]]
trap 'docker rm -fv "$db" >/dev/null' EXIT
for i in {1..30}; do
    if docker exec "$db" pg_isready -h 127.0.0.1 -U postgres -d mosco >/dev/null; then break; fi
    sleep 1
done
docker exec -i "$db" psql -Xq -v ON_ERROR_STOP=1 -U postgres -d mosco < scripts/init-postgres.sql
sql() { docker exec -i "$db" psql -XqAt -v ON_ERROR_STOP=1 -U mosco -d mosco "$@"; }
sql --single-transaction -f - < src/MoscoGame.Api/Schema.sql
sql <<'SQL'
INSERT INTO accounts(id,name,normalized,hash,can_invite,generation_settings)
    VALUES ('a','Alice','alice','h1',true,'{"model":"test"}'),('b','Bob','bob','h2',false,NULL);
INSERT INTO registration_invites(digest,issuer) VALUES ('invite','a');
INSERT INTO chat_links VALUES ('a','chat');
INSERT INTO service_clock VALUES (1,now());
INSERT INTO rooms(id,owner_id,code,state) VALUES ('room','a','ABCD','{"score":42}');
INSERT INTO screens(id,owner_id,name,digest,room_id) VALUES ('tv','a','TV','screen-secret','room');
INSERT INTO controllers(id,owner_id,name,digest) VALUES ('esp','a','ESP32','esp-secret');
INSERT INTO devices(digest,room_id,team_id,controller_id,binding_id) VALUES ('device','room','team','esp','nonce');
-- Existing deployments retain their old catalogs even though new ones use Echo only.
ALTER TABLE music_players ADD COLUMN IF NOT EXISTS tracks jsonb NOT NULL DEFAULT '[]';
INSERT INTO music_players(id,owner_id,name,digest,client,tracks,room_id,output_name)
    VALUES ('player','a','Echo','player-secret','pc','[{"title":"keep"}]','room','Echo Sala');
INSERT INTO echo_remotes(id,owner_id,name,digest,voice_key,voice_output,room_id)
    VALUES ('player','a','Echo','echo-secret','voice','output','room');
INSERT INTO pairing(digest,code,screen_id) VALUES ('pending','1234','tv');
INSERT INTO pairing(digest,code,room_id) VALUES ('temporary','5678','room');
INSERT INTO sessions(digest,user_id,expires) VALUES ('login','a',now()+interval '1 day');
INSERT INTO sessions(digest,room_id,expires) VALUES ('temporary','room',now()+interval '1 day');
INSERT INTO lab_seats(room_id,id,ordinal,name,television) VALUES ('room','s',1,'Test',false);
INSERT INTO participants VALUES ('room','b');
INSERT INTO seat_codes VALUES ('code','room','guest',now());
INSERT INTO commands(room_id,actor,request_id,kind,revision) VALUES ('room','a','req','test',1);
INSERT INTO board_jobs(room_id,slot,game,ticket) VALUES ('room',1,'morph','ticket');
INSERT INTO portrait_frames VALUES ('room','frame','pixels');
INSERT INTO generation_usage(account_id,day,game) VALUES ('a',current_date,'quiz');
INSERT INTO generation_controls(owner_id,paused,blocked_id) VALUES ('a',true,'p');
INSERT INTO cards(id,owner_id,data,deck,plays) VALUES ('imp','b','{"game":"quiz"}','Deck',5);
INSERT INTO portraits(id,owner_id,scope,person_id,mask,active,metadata,fingerprint,pixels,compressed)
    VALUES ('img','a','global','person',false,true,'{}','x','pixels',true);
INSERT INTO people(person_id,owner_id,scope,name_key,sheet,origin,portrait_id)
    VALUES ('person','a','global','person','{}','origin','img');
INSERT INTO person_batches(id,owner_id,options,target,wave) VALUES ('p','a','{}',1,'p');
INSERT INTO person_drafts(id,batch_id,sheet,model) VALUES ('draft','p','{}','test');
INSERT INTO person_photos VALUES ('jpeg','draft','{}','photo');
INSERT INTO sketch_batches(id,owner_id,options,target,wave) VALUES ('s','b','{}',1,'s');
INSERT INTO sketches(id,owner_id,batch_id,scope,card,answer_key,category,difficulty,audience,model)
    VALUES ('draw','b','s','private','{}','answer','cat',1,'all','test');
INSERT INTO prepared_batches(id,owner_id,kind,options,target,wave) VALUES ('batch','a','song','{}',1,'batch');
INSERT INTO prepared_cards(id,owner_id,kind,batch_id,scope,state,card,answer_key,difficulty,ordinal)
    VALUES ('song','a','song','batch','global','approved','{}','song',1,1);
INSERT INTO editorial_plans(batch_id,remaining) VALUES ('batch',ARRAY['next']);
INSERT INTO generation_stats(batch_id,stats) VALUES ('batch','{"proposed":2,"saved":1,"reasons":{"duplicate":1}}');
INSERT INTO card_statistics(origin,card_id,game,plays) VALUES ('import','imp','quiz',5);
SQL

reset_sql() { sql -v confirmation=CANCELLA-CONTENUTI < deploy/reset-content.sql; }
must_fail() {
    local output
    if output=$(reset_sql 2>&1) || [[ $output != *"$1"* ]]; then
        echo "Expected reset failure: $1" >&2
        echo "$output" >&2
        exit 1
    fi
}
check_unchanged() {
    [[ $(sql -c "SELECT count(*) FROM accounts WHERE generation_settings->>'model'='test'") == 1 ]]
    [[ $(sql -c "SELECT count(*) FROM music_players WHERE tracks->0->>'title'='keep' AND room_id='room'") == 1 ]]
    [[ $(sql -c 'SELECT count(*) FROM cards') == 1 ]]
    [[ $(sql -c 'SELECT count(*) FROM person_photos') == 1 ]]
    [[ $(sql -c 'SELECT count(*) FROM generation_queue') == 3 ]]
    [[ $(sql -c "SELECT stats->>'saved' FROM generation_stats WHERE batch_id='batch'") == 1 ]]
}
sql < deploy/reset-content.sql
check_unchanged
sql -c 'CREATE TABLE new_configuration (room text REFERENCES rooms ON DELETE CASCADE)'
must_fail 'Schema inatteso'
sql -c 'DROP TABLE new_configuration'
sql <<'SQL'
CREATE FUNCTION simulate_damage() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    UPDATE accounts SET generation_settings=NULL;
    UPDATE music_players SET tracks='[]';
    RETURN OLD;
END $$;
CREATE TRIGGER damage AFTER DELETE ON cards FOR EACH ROW EXECUTE FUNCTION simulate_damage();
SQL
must_fail 'Configurazione modificata'
check_unchanged
sql -c 'DROP TRIGGER damage ON cards'
reset_sql
reset_sql
sql <<'SQL'
DO $$
DECLARE
    t text;
    rows_left bigint;
BEGIN
    FOR t IN SELECT tablename FROM pg_tables WHERE schemaname='public' AND tablename NOT IN
        ('accounts','registration_invites','chat_links','screens','controllers','music_players',
         'echo_remotes','service_clock','pairing','sessions')
    LOOP
        EXECUTE format('SELECT count(*) FROM %I',t) INTO rows_left;
        IF rows_left<>0 THEN RAISE EXCEPTION 'Residual rows in %',t; END IF;
    END LOOP;
    IF EXISTS (SELECT FROM deck_entries) OR EXISTS (SELECT FROM portrait_catalog)
        OR EXISTS (SELECT FROM generation_queue)
        OR (SELECT count(*) FROM accounts) <> 2
        OR NOT EXISTS (SELECT FROM accounts WHERE hash='h1' AND can_invite AND generation_settings->>'model'='test')
        OR NOT EXISTS (SELECT FROM registration_invites WHERE digest='invite')
        OR NOT EXISTS (SELECT FROM chat_links WHERE digest='chat')
        OR NOT EXISTS (SELECT FROM controllers WHERE digest='esp-secret')
        OR NOT EXISTS (SELECT FROM screens WHERE digest='screen-secret' AND room_id IS NULL)
        OR NOT EXISTS (SELECT FROM echo_remotes WHERE digest='echo-secret' AND voice_key='voice'
            AND voice_output='output' AND room_id IS NULL)
        OR NOT EXISTS (SELECT FROM music_players WHERE digest='player-secret' AND client='pc' AND output_name='Echo Sala'
            AND tracks->0->>'title'='keep' AND room_id IS NULL)
        OR NOT EXISTS (SELECT FROM service_clock)
        OR (SELECT count(*) FROM sessions)<>1 OR NOT EXISTS (SELECT FROM sessions WHERE digest='login')
        OR (SELECT count(*) FROM pairing)<>1 OR NOT EXISTS (SELECT FROM pairing WHERE digest='pending')
    THEN RAISE EXCEPTION 'Unexpected reset result'; END IF;
END $$;
SQL
echo 'Content reset, rollback and device preservation OK'
