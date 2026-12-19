using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static string[] AllGames=>[..Games,"morph","sketch"];
    private static bool Dynamic(string game)=>game!="words" && Games.Contains(game);

    private static GameSource ValidateSource(string game,GameSource? source)
    {
        if(game!="songClues" && !AllGames.Contains(game) || source==null || source.Mode is not ("deck" or "ai") ||
            source.Mode=="ai" && (!Dynamic(game) || source.Decks is {Length:>0}) ||
            source.Decks is {Length:>200} || source.Decks?.Any(name=>!ValidName(name))==true ||
            source.Topic is not {Length:<=150} || source.Topic.Any(char.IsControl) ||
            source.Instructions is not {Length:<=600} || source.Instructions.Any(c=>char.IsControl(c) && c is not ('\n' or '\t' or '\r')) ||
            source.Category is not {Length:<=100} || source.Category.Any(char.IsControl) ||
            source.Category.Length>0 && (game!="person" || source.Mode!="deck") || source.Audience is not {Length:<=100} || source.Period is not {Length:<=80} || source.Exclusions is not {Length:<=200} ||
            (source.Audience+source.Period+source.Exclusions).Any(char.IsControl) || source.Difficulty is <0 or >6 || source.Difficulty==6 && source.Mode!="ai")
            throw Fault.Invalid("Controlla la fonte, i mazzi e le istruzioni della prova.");
        return source with {Decks=source.Decks?.Select(s=>s.Trim()).Distinct().ToArray()??[]};
    }

    private static GameSource Selection(RequestInfo input,string game)
    {
        if(input.Sources!=null)
            return ValidateSource(game,input.Sources.GetValueOrDefault(game,new GameSource()));
        return new(input.Generate ? "ai":"deck",[]);
    }

    private static GameSource Selection(BoardState b,string game) =>
        b.Sources.GetValueOrDefault(game) ?? new(b.Generate && Dynamic(game) && !UsesSongSheet(b,game) ? "ai":"deck",[]);

    private static string[] Names(BoardState? board,string game) =>
        board==null ? [] : Selection(board,game).Decks??[];

    // 0 = all, 4 = easy/medium, 5 = medium/hard. For generation pick
    // a target in the requested interval. Archive queries rank the entire interval equally.
    private static int Target(int preference,int fallback) => preference switch {
        0=>fallback,6=>0,4=>Random.Shared.Next(1,3),5=>Random.Shared.Next(2,4),_=>preference
    };
    private static int Distance(int value,int preference) => preference switch {
        0=>0,4=>Math.Max(0,value-2),5=>Math.Max(0,2-value),_=>Math.Abs(value-preference)
    };
    private static PartyProfile ApplyGuide(PartyProfile profile,GameSource source)
    {
        var topic=string.Join(" · ",new[]{profile.Topic,source.Topic}.Where(v=>!string.IsNullOrWhiteSpace(v)));
        if(topic.Length>300) throw Fault.Invalid("Riduci il tema generale o quello della prova a 300 caratteri complessivi.");
        return (profile with {Topic=topic,Audience=string.IsNullOrWhiteSpace(source.Audience)?profile.Audience:source.Audience,Difficulty=Target(source.Difficulty,profile.Difficulty)}).Checked();
    }

    private static string Instructions(Settings settings,string game,GameSource source)
    {
        var text=string.Join("\n",new[]{settings.For(game),source.Instructions,
            source.Period.Length>0?"Periodo: "+source.Period:"",source.Exclusions.Length>0?"Escludi: "+source.Exclusions:""}.Where(v=>!string.IsNullOrWhiteSpace(v)));
        if(text.Length>1200) throw Fault.Invalid("Riduci le istruzioni generali e della prova a 1200 caratteri complessivi.");
        return text;
    }

    private record GuideEdit(PartyProfile? Profile=null,string? Game=null,string Instructions="",string Topic="",int Difficulty=0,string Audience="",string Period="",string Exclusions="");

    private async Task<object> Guidance(Actor actor,string id,GuideEdit? edit)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await Identity.RequireOwner(db,id,actor);
        var m=await Load(db,id,true);
        if(m.Board is not {} board) throw Fault.Invalid("Questa partita non usa il tabellone.");
        var state=await ReadDeck(db,m);
        var profile=edit?.Profile?.Checked() ?? state.Profile;
        foreach(var game in board.Options.Weights.Keys)
            board.Sources.TryAdd(game,Selection(board,game));
        if(edit!=null)
        {
            if(m.Phase=="finished") throw Fault.Invalid("Partita terminata.");
            if(!string.IsNullOrEmpty(edit.Game))
            {
                if(!board.Sources.TryGetValue(edit.Game,out var src) || src.Mode!="ai")
                    throw Fault.Invalid("La prova non usa la generazione dinamica.");
                board.Sources[edit.Game]=ValidateSource(edit.Game,src with
                    { Instructions=edit.Instructions,Topic=edit.Topic,Difficulty=edit.Difficulty,Audience=edit.Audience,Period=edit.Period,Exclusions=edit.Exclusions });
            }
            var settings=await ReadSettings(db,m.OwnerId);
            foreach(var (game,source) in board.Sources.Where(p=>p.Value.Mode=="ai"))
            {
                ApplyGuide(profile,source);
                Instructions(settings,game,source);
            }
            await SaveDeck(db,id,state with {Profile=profile});
            // Invalidate only an affected future AI job. Its old ticket can no longer publish.
            if(m.Turn<board.Schedule.Count && board.Schedule[m.Turn] is {} next && Selection(board,next).Mode=="ai" &&
                (edit.Profile!=null || edit.Game==next))
                await db.Exec("DELETE FROM board_jobs WHERE room_id=$1",id);
            await Commit(db,tx,m,actor.Id,"guidance",Identity.Id());
        }
        else await tx.CommitAsync();
        return new {board.Sources,profile};
    }
}
