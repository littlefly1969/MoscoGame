-- Invoke via reset-content.sh. No confirmation means inventory only.
\set ON_ERROR_STOP on
\if :{?confirmation}
    SELECT :'confirmation' = 'CANCELLA-CONTENUTI' AS apply_reset \gset
\else
    \set apply_reset false
\endif
\if :apply_reset
    BEGIN;
    SET LOCAL mosco.apply_reset = 'yes';
\else
    BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
\endif
SET LOCAL search_path = pg_catalog, public;
SET LOCAL lock_timeout = '5s';

DO $reset$
DECLARE
    applying constant boolean := current_setting('mosco.apply_reset',true) = 'yes'
        AND current_setting('transaction_read_only') = 'off';
    -- Delete children before parents. No schema or sequence changes.
    content text[] := ARRAY[
        'board_jobs','portrait_frames','person_photos','person_drafts','person_batches',
        'sketches','sketch_batches','prepared_cards','prepared_batches','people','portraits',
        'cards','generation_usage','lab_seats','participants','commands','seat_codes','devices','rooms'];
    retained constant text[] := ARRAY[
        'accounts','registration_invites','chat_links','controllers','screens','music_players',
        'echo_remotes','service_clock','sessions','pairing'];
    -- Hash the complete preserved rows in memory, including credentials and
    -- device catalogs. Only temporary room assignments may change.
    snapshot constant text := $query$
        SELECT array_agg(digest ORDER BY digest) FROM (
            SELECT sha256(convert_to(jsonb_build_array(source,record_data)::text,'UTF8')) AS digest
            FROM (
                SELECT 'accounts' AS source,to_jsonb(a) AS record_data FROM accounts a
                UNION ALL SELECT 'registration_invites',to_jsonb(i) FROM registration_invites i
                UNION ALL SELECT 'chat_links',to_jsonb(c) FROM chat_links c
                UNION ALL SELECT 'controllers',to_jsonb(c) FROM controllers c
                UNION ALL SELECT 'screens',to_jsonb(s)-'room_id' FROM screens s
                UNION ALL SELECT 'music_players',to_jsonb(p)-'room_id' FROM music_players p
                UNION ALL SELECT 'echo_remotes',to_jsonb(e)-'room_id' FROM echo_remotes e
                UNION ALL SELECT 'service_clock',to_jsonb(t) FROM service_clock t
                UNION ALL SELECT 'sessions',to_jsonb(s) FROM sessions s WHERE room_id IS NULL
                UNION ALL SELECT 'pairing',to_jsonb(p) FROM pairing p WHERE room_id IS NULL OR screen_id IS NOT NULL
            ) protected_rows
        ) fingerprints
    $query$;
    original bytea[];
    result bytea[];
    tbl text;
    n bigint;
BEGIN
    IF current_database() <> 'mosco' OR current_user <> 'mosco' THEN
        RAISE EXCEPTION 'Database o utente di servizio inatteso.';
    END IF;
    IF applying AND NOT pg_try_advisory_xact_lock(46732492) THEN
        RAISE EXCEPTION 'Server MoscoGame ancora attivo.';
    END IF;
    -- The v7 installation has none of these tables.
    FOREACH tbl IN ARRAY ARRAY['generation_controls','editorial_plans','generation_stats','card_statistics'] LOOP
        IF to_regclass('public.'||tbl) IS NOT NULL THEN
            content := array_prepend(tbl,content);
        END IF;
    END LOOP;
    FOREACH tbl IN ARRAY (content || retained) LOOP
        IF NOT EXISTS (SELECT FROM pg_class WHERE oid=to_regclass('public.'||tbl)
                       AND relkind='r' AND relowner=current_user::regrole AND NOT relrowsecurity) THEN
            RAISE EXCEPTION 'Tabella assente o proprietario inatteso: %',tbl;
        END IF;
        IF applying THEN
            EXECUTE format('LOCK TABLE public.%I IN SHARE ROW EXCLUSIVE MODE',tbl);
        END IF;
    END LOOP;
    -- Reject unreviewed tables and cross-schema dependent rows, even if a
    -- new FK would silently cascade into them.
    IF EXISTS (SELECT FROM pg_class WHERE relnamespace='public'::regnamespace
               AND relkind IN ('r','p','f') AND relname::text <> ALL(content || retained))
       OR EXISTS (SELECT FROM pg_constraint k JOIN pg_class p ON p.oid=k.confrelid
                  WHERE k.contype='f' AND p.relnamespace='public'::regnamespace
                  AND k.connamespace<>'public'::regnamespace) THEN
        RAISE EXCEPTION 'Schema inatteso. Controllare le dipendenze prima della pulizia.';
    END IF;
    FOREACH tbl IN ARRAY content LOOP
        EXECUTE format('SELECT count(*) FROM public.%I',tbl) INTO n;
        RAISE NOTICE '%: %',tbl,n;
    END LOOP;
    RAISE NOTICE 'Sessioni di stanza: %, codici di stanza: %',
        (SELECT count(*) FROM sessions WHERE room_id IS NOT NULL),
        (SELECT count(*) FROM pairing WHERE room_id IS NOT NULL);
    IF applying IS NOT TRUE THEN RETURN; END IF;

    EXECUTE snapshot INTO original;
    DELETE FROM sessions WHERE room_id IS NOT NULL;
    DELETE FROM pairing WHERE room_id IS NOT NULL AND screen_id IS NULL;
    FOREACH tbl IN ARRAY content LOOP
        EXECUTE format('DELETE FROM public.%I',tbl);
    END LOOP;
    -- rooms releases only the room_id FK on screens, players and remotes.
    SET CONSTRAINTS ALL IMMEDIATE;
    EXECUTE snapshot INTO result;
    IF result IS DISTINCT FROM original THEN
        RAISE EXCEPTION 'Configurazione modificata. Pulizia annullata.';
    END IF;
    FOREACH tbl IN ARRAY content LOOP
        EXECUTE format('SELECT count(*) FROM public.%I',tbl) INTO n;
        IF n <> 0 THEN RAISE EXCEPTION 'Residui in %. Pulizia annullata.',tbl; END IF;
    END LOOP;
    IF EXISTS (SELECT FROM sessions WHERE room_id IS NOT NULL)
        OR EXISTS (SELECT FROM pairing WHERE room_id IS NOT NULL)
        OR EXISTS (SELECT FROM screens WHERE room_id IS NOT NULL)
        OR EXISTS (SELECT FROM music_players WHERE room_id IS NOT NULL)
        OR EXISTS (SELECT FROM echo_remotes WHERE room_id IS NOT NULL) THEN
        RAISE EXCEPTION 'Associazioni di stanza residue. Pulizia annullata.';
    END IF;
END
$reset$;
COMMIT;
\if :apply_reset
    \echo Pulizia completata. Contenuti vuoti e configurazioni verificate.
\endif
