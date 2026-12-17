using MoscoGame.Core;
using Npgsql;
using NpgsqlTypes;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    // One prepared round per active room, never a queue of speculative renders.
    private static readonly SemaphoreSlim RenderSlots = new(2,2);
    private sealed record Cast(Portrait Mask,List<Portrait> Options);
    private sealed record Sequence(string MaskId,string PhotoId,byte[][] Frames) : IDisposable
    {
        public void Dispose() => RenderSlots.Release();
    }

    private static async Task<Cast> Shortlist(NpgsqlConnection db,Actor actor,Match m,Move move,
        RequestInfo input,PartyProfile profile,int limit=40)
    {
        if (move.Game!="morph" || move.Seconds is <4 or >60 || !string.IsNullOrEmpty(input.CardId) ||
            input.PortraitScope is not ("mine" or "all" or "private" or "room" or "global") ||
            input.Category is not {Length: <=80})
            throw Fault.Invalid("Controlla durata, archivio e categoria della prova.");
        if (input.Generate && !input.PortraitConsent)
            throw Fault.Invalid("Autorizza l’invio dei nomi e delle informazioni di gioco a ChatGPT.");
        var photos=await VisiblePortraits(db,actor,m.Id);
        var masks=photos.Where(p=>p.Active && p.Mask).OrderByDescending(p=>p.Mine);
        var mask=string.IsNullOrEmpty(input.MaskId)
            ? masks.FirstOrDefault() ?? throw Fault.Invalid("Aggiungi una maschera attiva per il Morphing.")
            : masks.SingleOrDefault(p=>p.Id==input.MaskId) ?? throw Fault.Denied();
        var difficulty=2*profile.Difficulty-1;
        var options=photos.Where(p=>!p.Mask && p.Active &&
                (input.PortraitScope=="all" || input.PortraitScope=="mine" && p.Mine || p.Scope==input.PortraitScope) &&
                (input.Category=="" || p.Info.Category==input.Category) &&
                Engine.CardAvailable(m,p.AsCard()))
            .OrderBy(_=>Random.Shared.Next())
            .OrderBy(p=>Math.Abs(p.Info.Difficulty-difficulty))
            .ThenByDescending(p=>new[]{p.Info.Category,p.Info.Era,p.Info.Nationality}
                .Any(s=>s.Length>0 && (profile.Topic+" "+profile.Audience).Contains(s,StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(p=>Engine.CardKey(p.AsCard()))
            .Take(limit).ToList();
        if (options.Count==0)
            throw Fault.Invalid("Nessun volto inedito disponibile. Cambia categoria o aggiungi una fotografia.");
        return new(mask,options);
    }

    private async Task<(Preparation Prepared,Sequence Sequence)> PreparePortrait(Actor actor,Cast cast,
        RequestInfo input,PartyProfile profile,string instructions,int count,CancellationToken ct)
    {
        var selected=cast.Options[0];
        Source source=new("archive","Volto selezionato dall’archivio.","",false);
        if (input.Generate)
        {
            var choices=cast.Options.Select((p,i)=>{
                var label=string.Join(" · ", new[] { $"Difficoltà {p.Info.Difficulty}/5",p.Info.Category,
                    p.Info.Era,p.Info.Nationality }.Where(s=>s.Length>0));
                if (label.Length>100) label=label[..(char.IsHighSurrogate(label[99]) ? 99 : 100)];
                return new MusicChoice($"p{i+1}",p.Info.Name,label);
            }).ToList();
            const string retry=" Disattiva «Fai scegliere il volto a ChatGPT» per usare direttamente l’archivio.";
            ReviewedDeck result;
            try { result=await chat.Generate(actor,"portrait",profile,instructions,choices,ct); }
            catch(Fault f) { throw new Fault(f.Status,f.Message+retry) {Report=f.Report}; }
            var index=choices.FindIndex(c=>c.Id==result.Cards[0].Id);
            if (index<0) throw new Fault(503,"La selezione del volto non è valida."+retry);
            selected=cast.Options[index];
            source=new("chatgpt","Personaggio scelto e verificato da ChatGPT.",result.Model,true,result.Report);
        }
        if (!await RenderSlots.WaitAsync(TimeSpan.FromSeconds(4),ct))
            throw new Fault(429,"Il server sta preparando altre prove. Riprova tra pochi secondi.");
        try
        {
            Dictionary<string,byte[]> images;
            await using (var db=await pool.OpenConnectionAsync(ct))
            {
                images=(await db.Rows("SELECT id,pixels,compressed FROM portraits WHERE id IN ($1,$2) AND active",
                    r=>(Id:r.GetString(0),Pixels:UnpackPortrait(r.GetFieldValue<byte[]>(1),r.GetBoolean(2))),cast.Mask.Id,selected.Id))
                    .ToDictionary(p=>p.Id,p=>p.Pixels);
            }
            if (images.Count!=2) throw Fault.Stale();
            var frames=await Task.Run(()=>PortraitRenderer.Render(images[cast.Mask.Id],cast.Mask.Info.Points,
                images[selected.Id],selected.Info.Points,count,ct),ct);
            var card=selected.AsCard();
            card.Explanation+=" · Elaborazione Morphing";
            var maskCredit=string.Join(" · ",new[]{cast.Mask.Info.Source,cast.Mask.Info.License}.Where(s=>s.Length>0));
            if (maskCredit.Length>0) card.Explanation+= " · Maschera: "+maskCredit;
            card.Frames=frames.Select(_=>"portrait:"+Identity.Id()).ToList();
            return (new(new(profile,source,[]),card),new(cast.Mask.Id,selected.Id,frames));
        }
        catch
        {
            RenderSlots.Release();
            throw;
        }
    }

    private static async Task StoreSequence(NpgsqlConnection db,string room,Sequence sequence,Card card,CancellationToken ct)
    {
        // Do not publish a sequence if either image was revoked during AI selection or rendering.
        var locked=await db.Rows("SELECT id FROM portraits WHERE id IN ($1,$2) AND active ORDER BY id FOR SHARE",
            r=>r.GetString(0),sequence.MaskId,sequence.PhotoId);
        if (locked.Count!=2) throw Fault.Stale();
        await using var writer=await db.BeginBinaryImportAsync(
            "COPY portrait_frames(room_id,frame_key,pixels) FROM STDIN (FORMAT BINARY)",ct);
        for (var i=0;i<sequence.Frames.Length;i++)
        {
            await writer.StartRowAsync(ct);
            await writer.WriteAsync(room,NpgsqlDbType.Text,ct);
            await writer.WriteAsync(card.Frames[i],NpgsqlDbType.Text,ct);
            await writer.WriteAsync(sequence.Frames[i],NpgsqlDbType.Bytea,ct);
        }
        await writer.CompleteAsync(ct);
    }

    private static async Task ResolveFrame(NpgsqlConnection db,string room,CardView? visible)
    {
        if (visible==null || !visible.Frame.StartsWith("portrait:",StringComparison.Ordinal)) return;
        // The key comes from the visibility projection. Clients cannot request a frame by number.
        var png=(await db.Rows("SELECT pixels FROM portrait_frames WHERE room_id=$1 AND frame_key=$2",
            r=>r.GetFieldValue<byte[]>(0),room,visible.Frame)).SingleOrDefault();
        visible.Frame=png==null ? "" : "data:image/png;base64,"+Convert.ToBase64String(png);
    }
}
