using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static Source SongSource() => new("archive","Scheda dall’archivio delle canzoni approvate.","",false);

    private static bool UsesSongSheet(BoardState board,string game) =>
        game=="songClues" || game=="person" && board.SongClues || game=="music" && board.SongArchive;

    private static RequestInfo ValidateSongSource(RequestInfo info,Move move)
    {
        if(!info.SongClues && !info.SongArchive) return info;
        bool Includes(string game) => move.Type=="start" && move.Game==game ||
            move.Type=="board" && move.Board?.Weights?.ContainsKey(game)==true;
        if(info.SongClues && !Includes("person") && !Includes("songClues") || info.SongArchive && !Includes("music") ||
            move.Type=="start" && (info.PersonArchive || !string.IsNullOrEmpty(info.CardId)))
            throw Fault.Invalid("Seleziona un’unica sorgente per la prova della canzone.");
        if(info.SongArchive && !info.MusicConsent)
            throw Fault.Invalid("Autorizza la riproduzione delle canzoni dall’archivio durante la partita.");
        // The global board toggle can still apply to unrelated activities.
        return move.Type=="start" ? info with { Generate=false } : info;
    }

    private sealed record SongCandidate(string Id,string Title,string Artist,int Revision,string Deck);

    // Check capacity at setup, then draw under the room lock when the turn actually starts.
    // In a mixed board, reserve enough playable titles for the remaining listening rounds.
    private static async Task<Card?> PickSong(NpgsqlConnection db,Match m,PartyProfile profile,string game,
        string player,bool echo,int seconds,bool consent,string[]? names=null,int? preference=null)
    {
        var board=m.Board;
        var listen=game=="music";
        var audio=board==null ? (listen ? 1 : 0) :
            board.SongArchive ? board.Schedule.Skip(m.Turn).Count(g=>g=="music") : 0;
        var clues=board==null ? (listen ? 0 : 1) :
            board.Schedule.Skip(m.Turn).Count(g=>g=="songClues" || board.SongClues && g=="person");
        if(audio+clues==0) return null;
        if(audio>0 && (game=="" || listen))
        {
            if(!echo || !consent) throw Fault.Invalid("Autorizza la riproduzione su Echo.");
            await EchoHistory(db,m,player);
        }
        var (low,high)=SourceDifficulty.Bounds(preference ??
            (board==null || game=="" ? profile.Difficulty : Selection(board,game).Difficulty));
        var entries=await db.Rows("""
            SELECT id,card->>'title',card->>'artist',revision,coalesce(nullif(deck,''),'Canzoni')
              FROM prepared_cards
             WHERE kind='song' AND state='approved' AND (owner_id=$1 OR scope='global')
             ORDER BY greatest(0,$2-difficulty,difficulty-$3),random()
            """,r=>new SongCandidate(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4)),
            m.OwnerId,low,high);
        var audioDecks=names??Names(board,"music");
        var clueDecks=names??Names(board,board?.SongClues==true?"person":"songClues");
        var available=new Dictionary<string,SongCandidate>();
        var cluesPool=new Dictionary<string,SongCandidate>();
        foreach(var entry in entries)
        {
            var stub=new Card{Id="song-"+entry.Id,Game="music",Answer=entry.Title,Explanation=entry.Artist};
            if(!Engine.CardAvailable(m,stub)) continue;
            var key=Engine.CardKey(stub);
            if(clues>0 && (clueDecks.Length==0 || clueDecks.Contains(entry.Deck))) cluesPool.TryAdd(key,entry);
            if(audio==0 || audioDecks.Length>0 && !audioDecks.Contains(entry.Deck)) continue;
            available.TryAdd(key,entry);
        }
        var listening=available;
        if(listening.Count<audio || cluesPool.Count<clues || listening.Keys.Union(cluesPool.Keys).Count()<audio+clues)
            throw Fault.Invalid($"Servono {clues+audio} canzoni diverse approvate nei mazzi scelti.");
        if(game=="") return null;
        var pool=listen ? listening : cluesPool;
        var other=listen ? cluesPool : listening;
        var chosen=other.Count>(listen?clues:audio) ? pool.First() : pool.First(e=>!other.ContainsKey(e.Key));
        var selected=chosen.Value;
        var raw=await db.Scalar("""
            SELECT card::text FROM prepared_cards WHERE id=$1 AND kind='song' AND state='approved'
              AND (owner_id=$2 OR scope='global') AND revision=$3 AND coalesce(nullif(deck,''),'Canzoni')=$4 FOR UPDATE
            """,selected.Id,m.OwnerId,selected.Revision,selected.Deck)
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
        await db.Exec("UPDATE prepared_cards SET plays=plays+1 WHERE id=$1",selected.Id);
        var card=new Card
        {
            Id="song-"+selected.Id,Game=game,Answer=sheet.Title,
            Explanation=sheet.Artist,SongFacts=sheet.Facts,
            Prompt=listen ? "Ascolta il brano" : PartyGameRules.SongPrompt,
            Items=listen ? [] : [..sheet.Clues]
        };
        if (listen) card=await Acquire(db,m,player,seconds,false,card);
        card.ArchiveSongId=selected.Id;
        return card;
    }
}
