using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static (string Origin,string Id) ArchiveKey(string id,string game) => id switch
    {
        _ when id.StartsWith("word-") || id.StartsWith("prep-") => ("prepared",id[5..]),
        _ when id.StartsWith("person-") => ("people",id[7..]),
        _ when id.StartsWith("face-") => ("people",id[5..]),
        _ when id.StartsWith("song-") => ("song",id[5..]),
        _ when game=="sketch" => ("sketch",id),
        _ => ("import",id)
    };

    // Called with the room lock in the same transaction as the state update.
    // Only completed rounds count. Undo the whole turn on a late cancellation.
    private static async Task RecordStatistics(NpgsqlConnection db,Match match)
    {
        if (match.CardSamples.Count==0 || match.RoundOutcome.Length==0) return;
        var cancelled=match.RoundOutcome=="cancelled";
        if (match.SamplesRecorded!=cancelled) return;
        var delta=cancelled ? -1 : 1;
        var samples=match.CardSamples;
        var keys=samples.Select(s=>ArchiveKey(s.CardId,match.Game)).ToArray();
        // Join the canonical archive to exclude generated one-off cards.
        // Lock aggregate rows in deterministic order for concurrent rooms.
        await db.Exec("""
            INSERT INTO card_statistics AS totals
                (origin,card_id,game,plays,correct,incorrect,skipped,timeouts,elapsed_ms,clues_shown)
            SELECT s.origin,s.id,$1,$2,$2*(s.outcome='correct')::int,$2*(s.outcome='wrong')::int,
                $2*(s.outcome='skipped')::int,$2*(s.outcome='timeout')::int,$2*s.ms,$2*s.clues
            FROM unnest($3::text[],$4::text[],$5::text[],$6::int[],$7::int[]) AS s(origin,id,outcome,ms,clues)
            JOIN deck_entries d ON d.origin=s.origin AND d.id=s.id AND d.game=CASE WHEN s.origin='song' THEN 'music' ELSE $1 END
            WHERE EXISTS (SELECT 1 FROM rooms WHERE id=$8 AND NOT lab)
            ORDER BY s.origin,s.id
            ON CONFLICT (origin,card_id,game) DO UPDATE SET
                plays=totals.plays+excluded.plays, correct=totals.correct+excluded.correct,
                incorrect=totals.incorrect+excluded.incorrect, skipped=totals.skipped+excluded.skipped,
                timeouts=totals.timeouts+excluded.timeouts, elapsed_ms=totals.elapsed_ms+excluded.elapsed_ms,
                clues_shown=totals.clues_shown+excluded.clues_shown
            """, match.Game,delta,keys.Select(k=>k.Origin).ToArray(),keys.Select(k=>k.Id).ToArray(),
            samples.Select(s=>s.Outcome).ToArray(),samples.Select(s=>s.ElapsedMs).ToArray(),
            samples.Select(s=>s.Clues).ToArray(),match.Id);
        match.SamplesRecorded=!cancelled;
    }
}
