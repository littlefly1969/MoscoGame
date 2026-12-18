using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    // Private launch parameters for a manual repeat. Only the server can supply
    // them. In particular we never honour a new deck, game or player in "repeat".
    private static RequestInfo RepeatSettings(RequestInfo request, string game, GameSource source,
        PartyProfile profile, string[] decks) =>
        new("",null,source.Mode=="ai",null,null,null,Provider:request.Provider,Profile:profile,
            PlayerId:game=="music" ? request.PlayerId : null,MusicConsent:game=="music" && request.MusicConsent,
            LabMusicConsent:game=="music" && request.LabMusicConsent,
            EchoSong:request.EchoSong,SongArchive:request.SongArchive,SongClues:request.SongClues,
            PersonArchive:request.PersonArchive,Portraits:request.Portraits,
            MaskId:request.Portraits ? request.MaskId : "",PortraitScope:request.PortraitScope,
            Category:request.Portraits ? request.Category : "",MorphImports:game=="morph" && !request.Portraits,
            SketchFilter:game=="sketch" ? request.SketchFilter : null,
            Sources:new() { [game]=source with {Decks=decks} });

    // Called after updating the next scheduled game but before committing. A lack
    // of spare cards must leave the recap, scores and next job untouched.
    private static async Task CheckRepeatCapacity(NpgsqlConnection db,Match m)
    {
        var b=m.Board!;
        var game=m.Game;
        var remaining=b.Schedule.Skip(m.Turn).Count(g=>g==game);
        var source=Selection(b,game);
        var profile=(await ReadDeck(db,m)).Profile;
        if(UsesSongSheet(b,game))
            await PickSong(db,m,profile,"",b.Player,b.EchoSong,0,b.MusicConsent);
        else if(game=="music")
        {
            if(!b.EchoSong && (await Choices(db,m,b.Player,0)).Count<remaining)
                throw Fault.Invalid("Servono altri brani per ripetere la prova e completare il tabellone.");
        }
        else if(source.Mode!="ai")
        {
            var enough=game switch
            {
                "morph" when !b.MorphImports => (await Shortlist(db,new Actor(m.OwnerId,"","user",""),m,
                    new Move {Game="morph",Seconds=30},PortraitRequest(b),profile,remaining)).Options.Count>=remaining,
                "morph" => (await ImportedMorphs(db,m)).Count>=remaining,
                "sketch" => await PickSketch(db,m,b.SketchFilter,remaining)!=null,
                _ => await DrawCard(db,m,game,profile,Names(b,game),remaining)!=null
            };
            if(!enough) throw Fault.Invalid($"Per ripetere e completare il tabellone servono ancora {remaining} carte diverse di {GameName(game)}.");
        }
    }
}
