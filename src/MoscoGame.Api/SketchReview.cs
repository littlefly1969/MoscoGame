using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record SketchDecision(int Revision);

    private readonly DateTime reviewSessionStart=DateTime.UtcNow;

    // Every explicit card operation increments revision, including withdrawal,
    // a stopped redraw and a failed redraw. Never reverse one of those decisions.
    private const string FreshSketch="""
        (s.state='draft' AND s.revision=1 AND s.note='' AND b.state<>'cancelled'
         AND s.scope=b.options->>'scope' AND NOT EXISTS (
             SELECT 1 FROM sketches pub WHERE pub.scope='global'
             AND pub.state='approved' AND pub.answer_key=s.answer_key))
        """;

    private static async Task CheckArchiveScope(NpgsqlConnection db,Actor actor,string scope,bool publishing)
    {
        if(scope=="private") return;
        if(scope!="global" || !actor.CanInvite ||
            await db.Scalar("SELECT id FROM accounts WHERE id=$1 AND can_invite FOR SHARE",actor.Id)==null)
            throw Fault.Denied();
        // Serialize public approvals across owners so a concurrent duplicate can
        // be skipped without rolling back every other approval in a batch.
        if(publishing) await db.Exec("SELECT pg_advisory_xact_lock(46732495)");
    }

    private static bool ValidSketch(string raw,string key)
    {
        try
        {
            var card=Decode<Card>(raw);
            if(card?.Game!="sketch") return false;
            var parsed=PlanCards.Parse("sketch",Encode(new {card.Game,card.Answer,card.Variants,
                card.Ink,review=card.Explanation}));
            return PersonSheet.Key(parsed.Answer)==key;
        }
        catch(Exception ex) when(ex is InvalidOperationException or JsonException or ArgumentException)
        { return false; }
    }
}
