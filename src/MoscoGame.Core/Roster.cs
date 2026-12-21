namespace MoscoGame.Core;

public static partial class Engine
{
    private static bool AwaitingStart(string phase) => phase is "teamReady" or "manualReady" or "boardReady";

    private static Team ManagedTeam(Match match, string actorId, string teamId)
    {
        var team = match.Teams.Find(t=>t.Id==teamId)
            ?? throw new InvalidOperationException("La squadra non esiste.");
        Require(actorId==match.OwnerId || team.OfficialId==actorId,
            "Puoi modificare solo la formazione della tua squadra.");
        return team;
    }

    private static bool HasPair(Match match, string teamId) =>
        match.TurnMode=="team" || match.Members.Count(p=>p.TeamId==teamId && !p.Absent)>=2;

    private static void SetAvailability(Match match, string actorId, Move move, DateTimeOffset now)
    {
        var member = match.Members.Find(p=>p.Id==move.MemberId)
            ?? throw new InvalidOperationException("Giocatore non trovato.");
        var team = ManagedTeam(match,actorId,member.TeamId);
        Require(move.TeamId=="" || move.TeamId==team.Id, "Il giocatore appartiene a un’altra squadra.");
        Require(move.Value is "present" or "absent", "Indica se il giocatore è presente o assente.");
        var absent = move.Value=="absent";
        if (member.Absent==absent) return;
        Require(!absent || member.Id!=team.OfficialId,
            "Prima di segnare il caposquadra come assente, trasferisci il ruolo.");
        Require(!absent || match.Phase=="lobby" ||
            match.Members.Any(p=>p.TeamId==team.Id && p.Id!=member.Id && !p.Absent),
            "Lascia almeno una persona presente in ogni squadra.");
        member.Absent=absent;

        // A live card, timer and control handset must survive a roster change.
        if (!absent || match.Phase is not ("boardReady" or "teamReady") || IsPublic(match)) return;
        if (match.Phase=="boardReady" && match.CurrentTeamId==team.Id && WaitForPair(match,team,now)) return;
        if (match.ExecutorId==member.Id)
            ChangeExecutor(match,ResolveExecutor(match,team,Module(match.Game),""));
        else if (match.Phase=="boardReady" && match.Board?.Handoff?.Sheet==member.Id)
            // A phone from any team may already have been chosen as a drawing sheet.
            ChangeExecutor(match,match.ExecutorId);
    }

    private static bool WaitForPair(Match match, Team team, DateTimeOffset now)
    {
        if (HasPair(match,team.Id)) return false;
        // Don't consume a turn or the card while the team is short of players.
        DeferTurn(match,now);
        match.ExecutorId="";
        var board=match.Board!;
        board.Handoff=null;
        board.ReadyTeamIds.Clear();
        board.Notice=$"{team.Name} · Servono due persone presenti. Aggiorna la formazione e premi «Riprova».";
        return true;
    }
}
