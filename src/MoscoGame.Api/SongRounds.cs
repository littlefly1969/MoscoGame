using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static Source SongSource() => new("archive","Scheda dall’archivio delle canzoni approvate.","",false);

    private static bool UsesSongSheet(BoardState board,string game) =>
        game=="person" && board.SongClues || game=="music" && board.SongArchive;

    private static RequestInfo ValidateSongSource(RequestInfo info,Move move)
    {
        if(!info.SongClues && !info.SongArchive) return info;
        bool Includes(string game) => move.Type=="start" && move.Game==game ||
            move.Type=="board" && move.Board?.Weights?.ContainsKey(game)==true;
        if(info.SongClues && !Includes("person") || info.SongArchive && !Includes("music") ||
            move.Type=="start" && (info.Portraits || info.PersonArchive || !string.IsNullOrEmpty(info.CardId)))
            throw Fault.Invalid("Seleziona un’unica sorgente per la prova della canzone.");
        if(info.SongArchive && !info.MusicConsent)
            throw Fault.Invalid("Autorizza la riproduzione delle canzoni dall’archivio durante la partita.");
        // The global board toggle can still apply to unrelated activities.
        return move.Type=="start" ? info with { Generate=false } : info;
    }

    private sealed record SongCandidate(string Id,string Title,string Artist,int Revision,bool Verified);

    // Check capacity at setup, then draw under the room lock when the turn actually starts.
    // In a mixed board, reserve enough playable titles for the remaining listening rounds.
    private static async Task<Card?> PickSong(NpgsqlConnection db,Match m,PartyProfile profile,string game,
        string player,bool echo,int seconds,bool consent)
    {
        var board=m.Board;
        var listen=game=="music";
        var audio=board==null ? (listen ? 1 : 0) :
            board.SongArchive ? board.Schedule.Skip(m.Turn).Count(g=>g=="music") : 0;
        var clues=board==null ? (listen ? 0 : 1) :
            board.SongClues ? board.Schedule.Skip(m.Turn).Count(g=>g=="person") : 0;
        if(audio+clues==0) return null;
        List<MusicChoice> tracks=[];
        if(audio>0)
        {
            if(!consent) throw Fault.Invalid("Autorizza la riproduzione dei brani.");
            if(!echo && await db.Scalar("SELECT id FROM echo_remotes WHERE id=$1",player)!=null)
                throw Fault.Invalid("Seleziona la modalità Echo per utilizzare questo lettore.");
            if(game=="" || listen) tracks=await Choices(db,m,player,seconds,echo);
            else if(!echo)
            {
                // A clues round must not require a live player or issue commands.
                var catalog=await db.Scalar("SELECT tracks::text FROM music_players WHERE id=$1 AND owner_id=$2",player,m.OwnerId);
                if(catalog!=null)
                    tracks=JsonSerializer.Deserialize<Track[]>(catalog,Db.Json)!
                        .Where(t=>t.DurationMs>=(m.Timings.Find(t=>t.Game=="music")?.Seconds ?? 30)*1000L)
                        .Select(t=>new MusicChoice(t.Id,t.Title,t.Artist)).ToList();
            }
        }
        var entries=await db.Rows("""
            SELECT id,card->>'title',card->>'artist',revision,
                   coalesce(amazon->>'status' IN ('matched','manual'),false)
              FROM prepared_cards
             WHERE kind='song' AND state='approved' AND (owner_id=$1 OR scope='global')
             ORDER BY abs(difficulty-$2), random()
            """,r=>new SongCandidate(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetBoolean(4)),
            m.OwnerId,profile.Difficulty);
        var available=new Dictionary<string,SongCandidate>();
        var playable=new Dictionary<string,(SongCandidate Entry,MusicChoice? Track)>();
        foreach(var entry in entries)
        {
            var stub=new Card{Id="song-"+entry.Id,Game="music",Answer=entry.Title,Explanation=entry.Artist};
            if(!Engine.CardAvailable(m,stub)) continue;
            var key=Engine.CardKey(stub);
            available.TryAdd(key,entry);
            if(audio==0) continue;
            var local=echo ? null : tracks.Find(t=>t.Title.Equals(entry.Title,StringComparison.OrdinalIgnoreCase)
                && t.Artist.Equals(entry.Artist,StringComparison.OrdinalIgnoreCase));
            if(echo ? entry.Verified : local!=null) playable.TryAdd(key,(entry,local));
        }
        if(playable.Count<audio && game!="person") throw Fault.Invalid(echo
            ? $"Servono {audio} brani approvati e verificati su Amazon Music."
            : $"Servono {audio} brani approvati con titolo e artista corrispondenti sul lettore.");
        if(available.Count<clues+audio)
            throw Fault.Invalid($"Servono {clues+audio} canzoni diverse approvate in archivio.");
        if(game=="") return null;
        var selected=listen ? playable.Values.First().Entry :
            available.FirstOrDefault(e=>!playable.ContainsKey(e.Key)).Value ?? available.Values.First();
        var raw=await db.Scalar("""
            SELECT card::text FROM prepared_cards WHERE id=$1 AND kind='song' AND state='approved'
              AND (owner_id=$2 OR scope='global') AND revision=$3
              AND (NOT $4 OR amazon->>'status' IN ('matched','manual')) FOR SHARE
            """,selected.Id,m.OwnerId,selected.Revision,listen && echo)
            ?? throw Fault.Invalid("Archivio canzoni aggiornato. Riprova.");
        SongSheet sheet;
        try
        {
            sheet=JsonSerializer.Deserialize<SongSheet>(raw,Db.Json) ?? throw new JsonException();
            sheet.Validate();
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException)
        {
            throw Fault.Invalid("Scheda canzone non valida. Controlla l’archivio.");
        }
        var track=listen ? playable.Values.First().Track : null;
        var card=new Card
        {
            Id=track?.Id ?? "song-"+selected.Id,Game=game,Answer=track?.Title ?? sheet.Title,
            Explanation=track?.Artist ?? sheet.Artist,SongFacts=sheet.Facts,
            Prompt=listen ? "Ascolta il brano" : PartyGameRules.SongPrompt,
            Items=listen ? [] : [..sheet.Clues]
        };
        return listen ? await Acquire(db,m,player,seconds,false,card,echo) : card;
    }
}
