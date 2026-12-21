using System.Text.Json;
using MoscoGame.Core;

var tests = new (string Name, Action Run)[]
{
    ("Via manuale, conto alla rovescia e proclamazione", ManualStart),
    ("Un solo via a carta coperta sul tabellone", SingleStart),
    ("Annullamento in corso alla scadenza finale", PendingCancellation),
    ("Giocatori senza telefono e permessi della sala", OfflinePlayers),
    ("Rotazione manuale e telefono di controllo", PlayerRotation),
    ("Squadre aperte, composizione e presenza dei giocatori", Rosters),
    ("Cambio di formazione prima del via e ripresa del turno", RosterBoard),
    ("Trasferimento del telefono ufficiale prima del via", TransferBeforeStart),
    ("Turno per squadra e soluzione privata", TeamTurn),
    ("Regia unica, tabellone e Parole vietate", OrganizerBoard),
    ("Segreti in regia, anche nei profili salvati", OrganizerSecrecy),
    ("Statistiche della carta e tempi effettivi", CardStatistics),
    ("Regia unica, Disegno e conferma avversaria", OrganizerDrawing),
    ("Regia unica con esecutore collegato e organizzatore in squadra", OrganizerHandsets),
    ("Regia unica, prenotazioni e voti delle squadre", OrganizerVotes),
    ("Regia unica, ordine simultaneo per squadra", OrganizerOrder),
    ("Avvio delle prove di squadra a carta coperta", TeamReadiness),
    ("La visibilità del testo non svela il soggetto", SecretPrompt),
    ("Correzione dell’ultimo errore e compensazione una sola volta", Correction),
    ("Quiz, valutazione automatica e rotazione", QuizAndRotation),
    ("Ripresa automatica e salto di una finestra", ProgressiveWindows),
    ("Scadenza, avviso e ripresa dopo ritardi o riavvio", FeedbackRecovery),
    ("Conversione dei verdetti già salvati senza doppio punteggio", LegacyDecisions),
    ("Ripetizione solo in regia, turno successivo e punti conservati", RepeatRound),
    ("Ripetizione sul tabellone e nuove conferme", RepeatBoard),
    ("Penalità di base, eccezioni e validazione", SharedPolicyRules),
    ("Esclusioni multiple e precedenza alla più vecchia", ManySkippedWindows),
    ("Fase finale, timer e riammissione unica", FinalWindow),
    ("Fotogrammi, tempo extra e conferme musicali", FinalMorphAndMusic),
    ("Pausa respinta e sospensione persistente", RejectedPauseAndSuspension),
    ("Pausa a maggioranza stretta con quattro squadre", ApprovedPause),
    ("Annullamento unanime e compensazione dei punti", UnanimousCancellation),
    ("5000 tabelloni, riservatezza e conferme", BoardTests),
    ("Traguardo a punti, annullamento, penalità e parità", ScoreTarget),
    ("Tabellone a punti senza limite di giri", ScoreTargetBoard),
    ("Parole vietate, carta privata e conferma orale", WordVisibility),
    ("Parole vietate, privacy configurabile e regia caposquadra", WordCaptains),
    ("Prove a voce, verifica riservata e rifiuto senza riavviare il tempo", OralVerdict),
    ("Parole vietate, contestazione e orologio", WordDisputes),
    ("Parole vietate, salti configurabili per turno", WordPasses),
    ("Disegno, foglio digitale e risposta orale", Drawing),
    ("Disegno su carta, scadenza e recupero dei vecchi turni", DrawingTimeout),
    ("Lettura delle labbra e telefono ufficiale", LipReading),
    ("Scova la parola, tabellone e soluzione esatta", Discovery),
    ("Tolleranza di un solo refuso, varianti e numeri", TypoTolerance),
    ("Disegno AI, rivelazione, prenotazione e ripresa", SketchRound),
    ("Morphing, fotogrammi e orologi indipendenti", Morphing),
    ("Canzoni, indizi progressivi e curiosità alla soluzione", SongClues),
    ("Musica, articolo iniziale e refusi nel titolo", MusicTitles),
    ("Musica, conferme audio e segretezza dei titoli", MusicPlayback),
    ("Musica, titolo effettivo confermato da Echo", MusicReplacement),
    ("Musica, salto prima dell'avvio e dopo il blocco di Echo", MusicSkip),
    ("Musica, voti e sospensioni senza riavvio automatico", MusicHolds),
    ("Musica, scadenze e annullamento senza dispositivo", MusicDeadlines),
    ("Nessuna carta implicita e nessuna riserva", ExplicitSources),
    ("Contenuto non ripetuto e chiusura prima dell'avvio", DuplicateAndEmptyMatch),
    ("Nuove prove: indizi e mimo segreto", PartyRounds),
    ("Ordinamento simultaneo, persistenza e punteggio atomico", SimultaneousOrder),
};

foreach (var test in tests)
{
    test.Run();
    Console.WriteLine($"OK {test.Name}");
}

static void Correction()
{
    var room=new TestRoom();
    room.Start("quiz",0);
    room.Send("p1","buzz",1);
    room.Send("p1","submit",2,"altro");
    room.SaveAndLoad();
    Equal(-1,room.Score(1));
    foreach(var actor in new[]{"p0","p1","tv"})
    {
        Equal("",room.View(actor,2).CorrectionTeamId);
        room.Illegal(actor,"correctLast",2);
    }
    Equal(room.Team(1),room.View("owner",2).CorrectionTeamId);
    True(Engine.Tick(room.Match,room.At(4)));
    room.Send("owner","correctLast",5);
    Equal("roundEnd",room.Match.Phase);
    Equal(2,room.Score(1));
    Equal("Corretta dalla regia",room.Match.Moves.Last().Reason);
    Equal("owner",room.Match.Moves.Last().ActorId);
    Equal(room.Match.Moves[0].Id,room.Match.Moves[1].Reverses);
    Equal("",room.View("tv",5).Submission);
    room.Illegal("owner","correctLast",5);
    room.Send("p0","cancel",6);
    room.Send("p1","yes",7);
    Equal(0,room.Score(1));

    var next=new TestRoom();
    next.Start("quiz",0,responseSeconds:3);
    next.Send("p0","buzz",1);
    next.Send("p0","submit",2,"altro");
    next.Send("p1","buzz",4);
    next.Illegal("owner","correctLast",4);
    True(Engine.Tick(next.Match,next.At(7)));
    next.Illegal("owner","correctLast",7);

    var free=new TestRoom();
    free.Match.PoliciesConfigured=true;
    free.Match.Policies.Defaults.PenaltyPoints=0;
    free.Start("quiz",0);
    free.Send("p0","buzz",1);
    free.Send("p0","submit",2,"altro");
    free.Send("owner","correctLast",2);
    Equal(3,free.Score(0));
    Equal(1,free.Match.Moves.Count);
}

static void QuizAndRotation()
{
    var room = new TestRoom(teams: 3);
    room.Join("mate", 0);
    room.Start("quiz", at: 0, rounds: 1);
    Equal(room.Team(0), room.Match.CurrentTeamId);
    True(room.View("tv", 0).Card!.Answer.Length == 0);
    True(room.View("tv", 0).Actions.Count == 0);
    room.Illegal("mate", "buzz", 1);
    room.Send("p0", "official", 1, member: "mate");
    room.Illegal("p0", "buzz", 1);
    room.Send("mate", "buzz", 1);
    room.Illegal("p1", "buzz", 1);
    room.Send("mate", "submit", 2, value: "  séi !");
    Equal(true, room.View("p1", 2).AnswerMatches);
    room.Illegal("mate", "propose", 2, value: "correct");
    room.Illegal("p1", "propose", 2, value: "wrong");
    room.Illegal("mate", "submit", 2, value: "Sei");
    room.Illegal("mate", "accept", 2);
    True(room.View("tv", 2).Proposal is null);
    Equal("system", room.Match.Moves.Single().ActorId);
    Equal("correct", room.Match.RoundOutcome);
    Equal(3, room.Score(0));
    Equal("Sei", room.View("tv", 4).Card!.Answer);
    Equal("roundEnd", room.Match.Phase);
    room.Start("quiz", at: 5);
    Equal(room.Team(1), room.Match.CurrentTeamId);
    True(Engine.Tick(room.Match, room.At(35)));
    room.Start("quiz", at: 36);
    Equal(room.Team(2), room.Match.CurrentTeamId);
    True(Engine.Tick(room.Match, room.At(66)));
    Equal("finished", room.Match.Phase);
    Equal(room.Team(0), room.View("tv", 66).Winners.Single());
}

static void ProgressiveWindows()
{
    var room = new TestRoom();
    room.Start("quiz", at: 0, skip: true, seconds: 17);
    var firstWindow = room.Match.Window;
    room.Send("p1", "buzz", 1);
    room.Send("p1", "submit", 2, value: "Cinque");
    Equal(-1, room.Score(1));
    Equal("feedback", room.Match.Phase);
    Equal(room.At(3.5), Engine.FeedbackDue(room.Match));
    room.SaveAndLoad();
    foreach (var actor in new[] { "owner", "tv", "p0", "p1" })
    {
        var view = room.View(actor, 3);
        Equal("", view.Submission);
        Equal("", view.Card!.Answer);
        Equal(room.Team(1), view.AnswerTeamId);
        True(view.AnswerMatches is null && view.Proposal is null && !view.TimedOut);
        True(!view.Actions.Any(a => a is "propose" or "accept" or "resume" or "buzz" or "submit"));
        True(!JsonSerializer.Serialize(view).Contains("Cinque"));
    }
    room.Illegal("p0", "resume", 3);
    room.Illegal("p0", "buzz", 3);
    True(!Engine.Tick(room.Match, room.At(3.499)));
    True(Engine.Tick(room.Match, room.At(3.5)));
    True(!Engine.Tick(room.Match, room.At(3.5)));
    Equal(2, room.Match.WindowNumber);
    True(firstWindow != room.Match.Window);
    Equal(16_000, room.View("tv", 3.5).RemainingMs);
    Equal(room.Team(0), room.View("tv", 5).EligibleTeamIds.Single());
    room.Illegal("p1", "buzz", 5);
    room.Send("p0", "buzz", 6);
    room.Send("p0", "submit", 7, value: "Sette");
    True(Engine.Tick(room.Match, room.At(8.5)));
    Equal(3, room.Match.WindowNumber);
    Equal(room.Team(1), room.View("tv", 8.5).EligibleTeamIds.Single());
    room.Send("p1", "buzz", 9);
    room.Send("p1", "submit", 10, value: "6");
    Equal("correct", room.Match.RoundOutcome);
    Equal(1, room.Score(1));
    Equal(-1, room.Score(0));
}

static void FeedbackRecovery()
{
    var room = new TestRoom();
    room.Start("quiz", 0, seconds: 10, responseSeconds: 2);
    room.Send("p1", "buzz", 1);
    room.Illegal("p1", "submit", 3, "Sei");
    True(Engine.Tick(room.Match, room.At(3)));
    Equal(-1, room.Score(1));
    Equal("feedback", room.Match.Phase);
    True(room.View("tv", 3).TimedOut);
    Equal(9_000, room.View("tv", 3).RemainingMs);
    room.Send("owner", "suspend", 3.2);
    room.SaveAndLoad();
    True(Engine.FeedbackDue(room.Match) is null && !Engine.Tick(room.Match, room.At(80)));
    room.Send("owner", "restore", 90);
    True(Engine.Tick(room.Match, room.At(91.5)));
    Equal(9_000, room.View("tv", 91.5).RemainingMs);
    True(!room.Match.TimedOut && room.Match.AnswerTeamId == "");
    Equal(1, room.Match.Moves.Count);

    // The scheduler may see both the answer deadline and the end of the notice in one tick.
    room.Send("p0", "buzz", 92);
    True(Engine.Tick(room.Match, room.At(96.5)));
    Equal("playing", room.Match.Phase);
    Equal(7_500, room.View("tv", 96.5).RemainingMs);
    Equal(3, room.Match.WindowNumber);
    Equal(-1, room.Score(0));
    Equal(2, room.Match.Moves.Count);
    True(!Engine.Tick(room.Match, room.At(96.5)));
}

static void LegacyDecisions()
{
    foreach (var game in new[] { "mime", "lips" })
    {
        var old = new TestRoom();
        old.Start(game, 0, seconds: 10);
        old.Send("p0", "beginTeam", 0);
        old.Send("p0", "answered", 2);
        old.Match.Submission = old.Match.Card!.Answer;
        old.Match.AnswerMatches = true;
        old.SaveAndLoad();
        True(Engine.Tick(old.Match, old.At(5)));
        Equal("playing", old.Match.Phase);
        Equal(8000, old.View("p1", 5).RemainingMs);
        Equal("", old.Match.Submission);
        True(old.Match.Proposal is null && old.Match.AnswerMatches is null);
        Equal(0, old.Score(0));
    }

    foreach (var phase in new[] { "ready", "verdict" })
    {
        var room = new TestRoom();
        room.Start("quiz", 0);
        room.Send("p1", "buzz", 1);
        room.Match.ClockStartedAt = null;
        room.Match.Phase = phase;
        room.Match.Submission = phase == "ready" ? "Altro" : "Sei";
        room.SaveAndLoad();
        True(Engine.Tick(room.Match, room.At(5)));
        Equal(phase == "ready" ? "playing" : "roundEnd", room.Match.Phase);
        Equal(phase == "ready" ? 0 : 2, room.Score(1));
        True(!Engine.Tick(room.Match, room.At(5)));
    }
}

static void RepeatRound()
{
    var room = new TestRoom();
    room.Start("quiz", 0, rounds: 2, seconds: 12);
    room.Illegal("owner", "repeat", 0);
    room.Send("p0", "buzz", 1);
    room.Send("p0", "submit", 2, "Sei");
    True(room.View("owner", 2).Actions.Contains("repeat"));
    room.Illegal("p0", "repeat", 2);
    var replay = new Move { Type = "repeat", Game = "words", Seconds = 90 };
    MustReject(() => room.Apply("owner", replay, 3, room.Match.Card));
    Equal(1, room.Match.Turn);
    var card = new Card { Game="quiz", Id="nuova", Prompt="Quanto fa 1 + 1?", Answer="Due" };
    room.Apply("owner", replay, 3, card);
    Equal(2, room.Match.Turn);
    Equal(room.Team(1), room.Match.CurrentTeamId);
    Equal("nuova", room.Match.Card!.Id);
    Equal("quiz", room.Match.Game);
    Equal(12_000, room.View("p0", 3).RemainingMs);
    Equal(3, room.Score(0));
    room.Send("p1", "buzz", 4);
    room.Send("p1", "submit", 5, "Due");
    Equal(3, room.Score(1));
    room.Send("p0", "cancel", 6);
    room.Illegal("owner", "repeat", 6);
    room.Send("p1", "yes", 7);
    Equal(3, room.Score(0));
    Equal(0, room.Score(1));
    Equal(room.Match.Moves[1].Id, room.Match.Moves.Last().Reverses);
    room.Start("quiz", 8);
    Equal(room.Team(0), room.Match.CurrentTeamId);
    Equal(3, room.Match.Turn);
}

static void RepeatBoard()
{
    var room = new TestRoom();
    room.Apply("owner", new Move { Type="board", Rounds=2, Board=new(new() { ["quiz"]=1, ["order"]=1 }) }, 0);
    room.Match.Board!.Schedule = ["quiz", "order", "order", "quiz"];
    for (var i = 0; i < 2; i++)
    {
        var start = 10 * i;
        Engine.PrepareTurn(room.Match, room.At(start));
        Equal("boardReady", room.Match.Phase);
        Equal(0, room.Match.Board!.ReadyTeamIds.Count);
        room.Send("p0", "confirmReady", start + 1);
        room.Send("p1", "confirmReady", start + 1);
        Engine.Launch(room.Match, new Card { Id=$"card-{i}", Game="quiz", Prompt=$"Q{i}?", Answer="Uno" }, room.At(start+4));
        Equal(i + 1, room.Match.Turn);
        Equal(room.Team(i), room.Match.CurrentTeamId);
        room.Send($"p{i}", "buzz", start + 5);
        room.Send($"p{i}", "submit", start + 6, "Uno");
        Equal(3, room.Score(i));
        if (i == 0)
        {
            room.Send("owner", "repeat", 7);
            room.SaveAndLoad();
            Equal(1, room.Match.Turn);
            True(room.Match.Board!.Schedule.SequenceEqual(["quiz", "quiz", "order", "quiz"]));
            Equal("preparing", room.Match.Phase);
            True(room.View("tv", 8).Card is null);
        }
    }
    Equal(2, room.Match.Board!.History.Count);
    Equal(2, room.Match.Board.History.Last().Turn);
    Equal(room.Team(1), room.Match.Board.History.Last().TeamId);
    Equal(3, room.Score(0));
    Engine.PrepareTurn(room.Match, room.At(25));
    Equal(room.Team(0), room.Match.CurrentTeamId);
    Equal("order", room.Match.Game);
}

static PublicPolicies Rules(int points, int windows, int final, bool readmit = false) => new()
{
    Defaults = new PublicPolicy { PenaltyPoints = points, SkipWindows = windows, FinalSeconds = final, ReadmitFinal = readmit }
};

static void WrongAndResume(TestRoom room, int index, double at)
{
    var user = $"p{index}";
    room.Send(user, "buzz", at);
    room.Send(user, "submit", at, "Nessuna idea");
    Equal("feedback", room.Match.Phase);
    True(Engine.Tick(room.Match, room.At(at + 1.5)));
    Equal("playing", room.Match.Phase);
}

static void MustReject(Action action, string? reason = null)
{
    try { action(); }
    catch (InvalidOperationException error) when (reason == null || error.Message.Contains(reason)) { return; }
    throw new Exception("Le regole o l'azione dovevano essere rifiutate.");
}

static void SharedPolicyRules()
{
    var room = new TestRoom();
    room.Join("drawer", 0);
    var settings = Rules(3, 0, 0);
    settings.Overrides["quiz"] = new PublicPolicy { PenaltyPoints = 0, SkipWindows = 2 };
    True(room.View("owner", 0).Actions.Contains("policies"));
    MustReject(() => room.Apply("p0", new Move { Type = "policies", Policies = settings }, 0));
    foreach (var bad in new[]
    {
        Rules(-1, 0, 0), Rules(11, 0, 0), Rules(0, -1, 0), Rules(0, 11, 0),
        Rules(0, 0, -1), Rules(0, 0, 61), new PublicPolicies { Defaults = null! },
        new PublicPolicies { Overrides = null! },
        new PublicPolicies { Overrides = new() { ["draw"] = new() } },
        new PublicPolicies { Overrides = new() { ["quiz"] = null! } }
    })
        MustReject(() => room.Apply("owner", new Move { Type = "start", Game = "quiz", Policies = bad }, 0));
    Equal(0, room.Match.Turn);
    room.Apply("owner", new Move { Type = "policies", Policies = settings }, 0);
    settings.Overrides["quiz"].PenaltyPoints = 9;
    room.View("owner", 0).Policies.Defaults.PenaltyPoints = 10;
    room.SaveAndLoad();
    room.Start("quiz", 0, seconds: 5);
    MustReject(() => room.Apply("owner", new Move { Type = "policies", Policies = settings }, 0));
    WrongAndResume(room, 0, 1);
    Equal(0, room.Score(0));
    Equal(2, room.View("tv", 2.5).SkipRemaining[room.Team(0)]);
    room.Illegal("p0", "buzz", 3);
    True(Engine.Tick(room.Match, room.At(6.5)));
    room.Start("discover", 6.5, seconds: 10, responseSeconds: 2);
    Equal(0, room.View("tv", 6).SkipRemaining.Count);
    room.Send("p1", "buzz", 7);
    True(Engine.Tick(room.Match, room.At(9)));
    Equal("feedback", room.Match.Phase);
    True(room.Match.TimedOut);
    Equal(-3, room.Score(1));
    True(Engine.Tick(room.Match, room.At(10.5)));
    Equal(0, room.View("tv", 11).SkipRemaining.Count);
    room.Send("p0", "cancel", 12);
    room.Send("p1", "yes", 13);
    Equal(0, room.Score(1));
    True(room.View("owner", 13).Actions.Contains("policies"));
    room.Apply("owner", new Move { Type = "policies", Policies = Rules(10, 10, 60, true) }, 14);
    room.Start("draw", 15, seconds: 8);
    Equal(0, room.Match.FinalSeconds);
    True(Engine.UntilFinalTicks(room.Match) is null);
}

static void ManySkippedWindows()
{
    var room = new TestRoom(teams: 3);
    room.Apply("owner", new Move { Type = "start", Game = "quiz", Policies = Rules(2, 4, 0) }, 0);
    WrongAndResume(room, 2, 1);
    WrongAndResume(room, 0, 3);
    room.SaveAndLoad();
    Equal(3, room.View("p2", 4.5).SkipRemaining[room.Team(2)]);
    Equal(4, room.View("p2", 4.5).SkipRemaining[room.Team(0)]);
    room.Send("p1", "pause", 5);
    room.Send("p0", "yes", 5);
    foreach (var t in room.Match.Teams) room.Send(t.OfficialId, "resume", 6);
    Equal(3, room.View("tv", 6).SkipRemaining[room.Team(2)]);
    WrongAndResume(room, 1, 7);
    Equal(room.Team(2), room.View("tv", 8.5).EligibleTeamIds.Single());
    room.Illegal("p0", "buzz", 8.5);
    room.Illegal("p1", "buzz", 8.5);
    WrongAndResume(room, 2, 9);
    Equal(room.Team(0), room.View("tv", 10.5).EligibleTeamIds.Single());
    Equal(-4, room.Score(2));

    var legacy = new TestRoom();
    legacy.Start("quiz", 0, skip: true);
    Equal(0, legacy.Match.FinalSeconds);
    legacy.Match.SkippedTeamId = legacy.Team(0);
    legacy.SaveAndLoad();
    Equal(1, legacy.View("tv", 1).SkipRemaining[legacy.Team(0)]);
    legacy.Illegal("p0", "buzz", 1);
    WrongAndResume(legacy, 1, 2);
    Equal(legacy.Team(0), legacy.View("tv", 2).EligibleTeamIds.Single());
}

static void FinalWindow()
{
    var room = new TestRoom();
    room.Apply("owner", new Move { Type = "start", Game = "quiz", Seconds = 10, Policies = Rules(2, 3, 4, true) }, 0);
    Equal(6L * TimeSpan.TicksPerSecond, Engine.UntilFinalTicks(room.Match)!.Value);
    WrongAndResume(room, 0, 1.5);
    room.Send("owner", "suspend", 5);
    True(Engine.UntilFinalTicks(room.Match) is null);
    room.SaveAndLoad();
    room.Send("owner", "restore", 20);
    Equal(25L * TimeSpan.TicksPerSecond / 10, Engine.UntilFinalTicks(room.Match)!.Value);
    var old = room.Match.Window;
    True(!Engine.Tick(room.Match, room.At(22.499)));
    room.Illegal("p0", "buzz", 22.499);
    True(Engine.Tick(room.Match, room.At(22.5)));
    True(old != room.Match.Window);
    Equal(2, room.Match.WindowNumber);
    True(room.View("tv", 22.5).FinalPhase);
    Equal(4000, room.View("tv", 22.5).RemainingMs);
    Equal(2, room.View("tv", 22.5).EligibleTeamIds.Count);
    True(Engine.UntilFinalTicks(room.Match) is null);
    WrongAndResume(room, 0, 23);
    room.SaveAndLoad();
    True(!Engine.Tick(room.Match, room.At(24.51)));
    room.Illegal("p0", "buzz", 24.51);
    Equal(-4, room.Score(0));
    True(Engine.Tick(room.Match, room.At(28)));
    Equal("timeout", room.Match.RoundOutcome);

    var keep = new TestRoom();
    keep.Apply("owner", new Move { Type = "start", Game = "discover", Seconds = 5, Policies = Rules(0, 2, 2) }, 0);
    WrongAndResume(keep, 0, 1);
    True(Engine.Tick(keep.Match, keep.At(4.5)));
    Equal(2, keep.View("tv", 4.5).SkipRemaining[keep.Team(0)]);
    keep.Illegal("p0", "buzz", 4.5);
    keep.Send("p1", "buzz", 4.5);
    Equal(2000, keep.View("tv", 8).RemainingMs);

    var instant = new TestRoom();
    instant.Apply("owner", new Move { Type = "start", Game = "quiz", Seconds = 3, Policies = Rules(1, 1, 60, true) }, 0);
    True(instant.Match.FinalPhase);
    Equal(3, instant.Match.FinalSeconds);
    Equal(3000, instant.View("tv", 0).RemainingMs);
    True(Engine.Tick(instant.Match, instant.At(3)));
}

static List<string> PortraitFrames(int count) =>
    Enumerable.Range(1, count).Select(i => $"portrait:{i:x32}").ToList();

static void FinalMorphAndMusic()
{
    var room = new TestRoom();
    var frames = PortraitFrames(4);
    const string importedPng = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGMQDC0HAAFYAN5yXxWBAAAAAElFTkSuQmCC";
    var morph = new Card { Id = "ritratto", Game = "morph", Answer = "Mario", Frames = frames };
    foreach (var invalid in new[] { "portrait:" + new string('a', 31), "portrait:" + new string('a', 33),
        importedPng, "data:image/svg+xml;base64,PHN2Zy8+", "portrait:" + new string('G', 32), "portrait:" + new string('F', 32), "portrait:" + new string('/', 32) })
    {
        var bad = new Card { Id = "altro", Game = "morph", Answer = "Andre", Frames = [frames[0], frames[1], frames[2], invalid] };
        MustReject(() => room.Start("morph", 0, seconds: 4, card: bad));
    }
    foreach (var count in new[] { 3, 61 })
        MustReject(() => room.Start("morph", 0, seconds: 4, card: new Card
            { Id = "ritratto", Game = "morph", Answer = "Mario", Frames = PortraitFrames(count) }));
    foreach (var seconds in new[] { 3, 61 })
        MustReject(() => room.Start("morph", 0, seconds: seconds, card: morph));
    room.Apply("owner", new Move { Type = "start", Game = "morph", Seconds = 4, Policies = Rules(4, 3, 3, true) }, 0, morph);
    Equal(4, room.View("tv", 0).FrameCount);
    Equal(7000, room.View("tv", 0).RemainingMs);
    Equal(frames[0], room.View("tv", 0).Card!.Frame);
    Equal(frames[2], room.View("tv", 2.99).Card!.Frame);
    WrongAndResume(room, 0, 2.99);
    Equal(-4, room.Score(0));
    Equal(3, room.View("tv", 4.5).Card!.FrameIndex);
    Equal(frames[^1], room.View("tv", 4.5).Card!.Frame);
    room.Send("p0", "buzz", 5.5);
    True(room.Match.FinalPhase);
    Equal(3000, room.View("tv", 6).RemainingMs);
    Equal(frames[^1], room.View("tv", 6).Card!.Frame);
    Equal("", room.View("tv", 6).Card!.Answer);

    // A persisted legacy image must not pass through the new projection.
    room.Match.Card!.Frames[^1] = importedPng;
    room.SaveAndLoad();
    Equal("", room.View("tv", 6).Card!.Frame);

    var music = new TestRoom();
    music.Apply("owner", new Move { Type = "start", Game = "music", Seconds = 5, Policies = Rules(3, 1, 2) }, 0, Track());
    True(Engine.UntilFinalTicks(music.Match) is null);
    True(Engine.ConfirmMusic(music.Match, music.Match.Window, music.At(2)));
    var before = music.Match.Window;
    True(Engine.Tick(music.Match, music.At(5)));
    True(music.Match.FinalPhase && music.Match.Window != before);
    Equal("playing", music.Match.Phase);
    Equal(2000, music.View("tv", 5).RemainingMs);
    True(!Engine.HoldMusic(music.Match, before, music.At(5)));
    music.Send("p0", "buzz", 5);
    True(Engine.ConfirmMusic(music.Match, music.Match.Window, music.At(6)));
    music.Send("p0", "submit", 7, "Titolo errato");
    Equal("feedback", music.Match.Phase);
    Equal(-3, music.Score(0));
}

static void RejectedPauseAndSuspension()
{
    var room = new TestRoom();
    room.Start("quiz", at: 0, seconds: 9, responseSeconds: 4);
    room.Send("p1", "buzz", 2.25);
    room.Send("p0", "pause", 3.125);
    Equal("pauseVote", room.Match.Phase);
    Equal(6_750, room.View("tv", 14).RemainingMs);
    Equal(3_125, room.View("tv", 14).ResponseRemainingMs);
    room.Send("owner", "suspend", 15);
    room.SaveAndLoad();
    room.Illegal("p1", "no", 100);
    Equal(3_125, room.View("tv", 100).ResponseRemainingMs);
    room.Send("owner", "restore", 100);
    room.Send("p1", "no", 102);
    Equal(-1, room.Score(0));
    room.Illegal("p1", "no", 102);
    Equal(1, room.Match.Moves.Count);
    Equal("answering", room.Match.Phase);
    Equal(3_125, room.View("tv", 102).ResponseRemainingMs);
    True(!Engine.Tick(room.Match, room.At(105.124)));
    True(Engine.Tick(room.Match, room.At(105.125)));
    Equal("feedback", room.Match.Phase);
    Equal(-1, room.Score(1));
    True(room.View("tv", 105.125).TimedOut);
    room.Illegal("p0", "propose", 106, value: "correct");
    Equal(6_750, room.View("tv", 120).RemainingMs);
}

static void ApprovedPause()
{
    var room = new TestRoom(teams: 4);
    room.Start("quiz", at: 0, seconds: 10);
    room.Send("p0", "pause", 1);
    room.Send("p1", "yes", 2);
    Equal("pauseVote", room.Match.Phase);
    room.Send("p2", "yes", 3);
    Equal("paused", room.Match.Phase);
    Equal(9_000, room.View("tv", 25).RemainingMs);
    room.Send("p0", "resume", 25);
    room.Send("p1", "resume", 25);
    room.Send("p2", "resume", 25);
    Equal("paused", room.Match.Phase);
    room.Send("p3", "resume", 26);
    Equal("playing", room.Match.Phase);
    Equal(1, room.Match.WindowNumber);
    Equal(8_500, room.View("tv", 26.5).RemainingMs);
    Equal(0, room.Match.Moves.Count);
}

static void UnanimousCancellation()
{
    var room = new TestRoom(teams: 3);
    room.Start("quiz", at: 0, rounds: 1, seconds: 10);
    room.Send("p0", "pause", 1);
    room.Send("p1", "no", 2);
    room.Send("p2", "no", 3);
    room.Send("p1", "buzz", 4);
    room.Send("p1", "submit", 5, value: "Sei");
    Equal(2, room.Score(1));
    room.Illegal("p1", "cancel", 6);
    room.Send("p2", "cancel", 6, value: "Carta ambigua");
    room.Send("p0", "yes", 7);
    Equal(2, room.Score(1));
    room.Send("p1", "yes", 8);
    Equal(0, room.Score(1));
    Equal(-1, room.Score(0));
    var reversal = room.Match.Moves.Last();
    Equal(room.Match.Moves[1].Id, reversal.Reverses);
    room.Illegal("p2", "cancel", 8);
    room.Start("quiz", at: 9);
    True(Engine.Tick(room.Match, room.At(19)));
    room.Start("quiz", at: 20);
    True(Engine.Tick(room.Match, room.At(30)));
    Equal("finished", room.Match.Phase);
    Equal(2, room.View("tv", 30).Winners.Count);
    True(!room.View("tv", 30).Winners.Contains(room.Team(0)));
}

static void PendingCancellation()
{
    foreach (var choice in new[] { "yes", "no" })
    {
        var room = new TestRoom();
        room.Start("quiz", at: 0, rounds: 1, seconds: 5);
        True(Engine.Tick(room.Match,room.At(5)));
        room.Start("quiz", at: 6);
        room.Send("p0", "cancel", 7);
        True(Engine.Tick(room.Match,room.At(11)));
        Equal("roundEnd",room.Match.Phase);
        room.Illegal("owner","start",12);
        room.SaveAndLoad();
        room.Send("p1",choice,13);
        Equal("finished",room.Match.Phase);
        Equal(choice=="yes" ? "cancelled" : "timeout",room.Match.RoundOutcome);
        Equal(0,room.View("p0",14).Actions.Count);
    }
}

static void OfflinePlayers()
{
    var room = new TestRoom();
    Equal("team", room.View("owner", 0).TurnMode);
    Equal("officials", room.View("owner", 0).ControlMode);
    room.Illegal("p0", "controlMode", 0, "organizer");
    room.Illegal("p1", "turnMode", 0, "team");
    room.Illegal("owner", "turnMode", 0, "invalid");
    room.Illegal("owner", "controlMode", 0, "invalid");
    room.Illegal("owner", "addPlayer", 0, "Nessuna squadra");
    room.Send("owner","turnMode",0,"auto");
    MustReject(() => room.ForTeam(0, "addPlayer", 0, "Intruso", "p1"));
    MustReject(() => room.AddOffline(0, "   "));
    MustReject(() => room.AddOffline(0, new string('a', 33)));
    var id = room.AddOffline(0, "  Anna  ");
    MustReject(() => room.AddOffline(1, "ANNA"));
    var name = room.View("tv", 0).Members.Single(m => m.Id == id);
    True(name.Offline && name.TeamId == room.Team(0) && name.Name == "Anna");
    Equal(0, room.View(id, 0).Actions.Count);
    room.Illegal("owner", "official", 0, member: id);
    room.Illegal("p0", "removePlayer", 0, member: id);
    room.Illegal("owner", "removePlayer", 0, member: "p0");
    room.Send("owner", "removePlayer", 0, member: id);
    True(!room.Match.Members.Any(m => m.Id == id));

    // Moving the only connected member must not promote a roster entry.
    var other = room.AddOffline(0, "Bea");
    room.Join("p0", 1);
    Equal("", room.Match.Teams[0].OfficialId);
    True(!room.View("owner", 0).Actions.Contains("start"));
    room.Join("p0", 0);
    Equal("p0", room.Match.Teams[0].OfficialId);
    room.Start("draw", 1, executor: other);
    Equal("p0", room.View("tv", 1).ControllerId);
    room.Illegal("p0", "beginTeam", 1, "sheet", other);
    room.Send("p0", "beginTeam", 1, "paper");
    True(room.View("p0", 2).Card!.Answer.Length > 0);
    Equal("", room.View(other, 2).Card!.Answer);
    Equal("", room.View("p1", 2).Card!.Answer);
}

static void PlayerRotation()
{
    var room = new TestRoom();
    room.Send("owner","turnMode",0,"auto");
    var names = new[]
    {
        new[] { room.AddOffline(0, "Ada"), room.AddOffline(0, "Bea"), "p0" },
        new[] { room.AddOffline(1, "Leo"), room.AddOffline(1, "Luca"), "p1" },
    };
    for (int i = 0; i < 6; i++)
    {
        int team = i % 2, at = i * 5;
        var phone = $"p{team}";
        room.Start("words", at, seconds: 2);
        room.SaveAndLoad();
        var view = room.View(phone, at);
        Equal(room.Team(team), view.CurrentTeamId);
        Equal(names[team][i / 2], view.ExecutorId);
        Equal(phone, view.ControllerId);
        True(view.Card == null && view.Actions.Contains("beginTeam"));
        if(view.ExecutorId!=phone) room.Illegal(view.ExecutorId, "beginTeam", at);
        room.Illegal("owner", "turnMode", at, "team");
        room.Illegal("owner", "controlMode", at, "organizer");
        room.Illegal("owner", "removePlayer", at, member: view.ExecutorId);
        room.Send(phone, "beginTeam", at);
        True(room.View(phone, at).Actions.Contains("pass"));
        True(room.View(phone, at).Card!.Answer.Length > 0);
        True(Engine.Tick(room.Match, room.At(at + 2)));
    }
    Equal("finished", room.Match.Phase);
}

static void Rosters()
{
    foreach(var game in new[]{"draw","mime","words","lips"})
    {
        var open=new TestRoom(connected:false);
        open.Send("owner","controlMode",0,"organizer");
        True(open.View("owner",0).Actions.Contains("start"));
        open.Start(game,0);
        Equal("",open.Match.ExecutorId);
        Equal("owner",open.View("tv",0).ControllerId);

        var captains=new TestRoom();
        captains.Apply("owner",new Move {Type="board",Rounds=1,Board=new(new(){[game]=1})},0);
        Engine.PrepareTurn(captains.Match,captains.At(0));
        Equal("",captains.Match.ExecutorId);
        Equal("p0",captains.View("tv",0).ControllerId);

        var fixedTeams=new TestRoom();
        fixedTeams.Send("owner","turnMode",0,"auto");
        MustReject(()=>fixedTeams.Start(game,0));
        fixedTeams.ForTeam(0,"addPlayer",0,"Ada","p0");
        var board=new Move {Type="board",Rounds=1,Board=new(new(){[game]=1})};
        MustReject(()=>fixedTeams.Apply("owner",board,0));
        fixedTeams.ForTeam(1,"addPlayer",0,"Bea","p1");
        fixedTeams.Apply("owner",board,0);
        Equal("preparing",fixedTeams.Match.Phase);
    }

    var room=new TestRoom();
    room.Send("owner","turnMode",0,"auto");
    room.Join("mate",0);
    room.Join("friend",1);
    room.Illegal("mate","availability",0,"absent","mate");
    room.Illegal("p0","availability",0,"absent","friend");
    room.Illegal("p0","availability",0,"absent","p0");
    room.Illegal("owner","availability",0,"invalid","mate");
    room.Send("p0","availability",0,"absent","mate");
    room.SaveAndLoad();
    True(room.View("owner",0).Members.Single(m=>m.Id=="mate").Absent);
    room.Illegal("owner","official",0,member:"mate");
    MustReject(()=>room.Start("words",0));
    room.ForTeam(0,"addPlayer",0,"Sara","p0");
    MustReject(()=>room.Start("words",0,executor:"mate"));
    room.Start("words",0,seconds:10,executor:"p0");
    Equal("p0",room.Match.ExecutorId);
    room.Send("p0","beginTeam",0);
    room.Send("owner","availability",1,"present","mate");
    room.ForTeam(0,"addPlayer",2,"Carlo","p0");
    room.Send("p1","availability",3,"absent","friend");
    Equal("p0",room.View("p0",4).ControllerId);
    Equal(6000,room.View("tv",4).RemainingMs);
    True(Engine.Tick(room.Match,room.At(10)));
    MustReject(()=>room.Start("words",11));
    room.Send("p1","availability",11,"present","friend");
    room.Start("words",12);
    Equal("friend",room.Match.ExecutorId);
    room.Send("p1","availability",12,"absent","friend");
    Equal("p1",room.Match.ExecutorId);
    Equal("p1",room.Match.PerformerHistory[^1]);
    room.Illegal("p1","beginTeam",12);
    room.Illegal("friend","beginTeam",12);
    room.Send("p1","availability",13,"present","friend");
    room.Send("p1","beginTeam",13);
    Equal("playing",room.Match.Phase);
}

static void RosterBoard()
{
    var room=new TestRoom();
    room.Send("owner","turnMode",0,"auto");
    room.Join("first",0);
    room.Join("other",0);
    room.Join("friend",1);
    room.Apply("owner",new Move {Type="board",Rounds=1,Board=new(new(){["mime"]=1})},0);
    Engine.PrepareTurn(room.Match,room.At(0));
    Equal("first",room.Match.ExecutorId);
    room.Send("p0","availability",0,"absent","first");
    Equal("other",room.Match.ExecutorId);
    room.Send("p0","availability",0,"absent","other");
    Equal("boardBlocked",room.Match.Phase);
    Equal(0,room.Match.Turn);
    Equal(0,room.Match.UsedCardIds.Count);
    room.SaveAndLoad();
    room.Send("p0","availability",1,"present","first");
    room.Send("p0","retryBoard",1);
    Engine.PrepareTurn(room.Match,room.At(2));
    Equal("boardReady",room.Match.Phase);
    Equal("first",room.Match.ExecutorId);
    room.Send("p0","changeExecutor",2,member:"p0");
    Equal("p0",room.Match.ExecutorId);
    room.Illegal("p0","changeExecutor",2,member:"other");
}

static void TransferBeforeStart()
{
    var quiz=new TestRoom();
    quiz.Join("replacement",0);
    quiz.Apply("owner",new Move {Type="start",Game="quiz",StartCountdown=2},0);
    quiz.Illegal("p1","official",1,member:"replacement");
    quiz.Send("owner","official",1,member:"replacement");
    quiz.Illegal("p0","confirmReady",1);
    quiz.Send("replacement","confirmReady",1);
    quiz.Illegal("owner","official",1,member:"p0");

    var team=new TestRoom();
    team.Join("mate",0);
    team.Send("owner","turnMode",0,"auto");
    team.Start("mime",0,executor:"mate");
    team.Send("p0","official",1,member:"mate");
    Equal("mate",team.Match.Teams[0].OfficialId);
    team.Send("mate","beginTeam",1);

    var board=new TestRoom(3);
    board.Join("sub",0);
    board.Join("sheet",1);
    board.Apply("owner",new Move {Type="board",Rounds=1,StartCountdown=2,
        Board=new(new() {["draw"]=1},Confirmation:"all")},0);
    Engine.PrepareTurn(board.Match,board.At(0));
    board.Send("p0","beginTeam",1,"paper");
    board.Send("p1","confirmReady",1);
    var window=board.Match.Window;
    board.Send("owner","official",1,member:"sub");
    True(board.Match.Window!=window);
    Equal("sub",board.View("tv",1).ControllerId);
    Equal(board.Match.Teams[1].Id,board.Match.Board!.ReadyTeamIds.Single());
    board.Illegal("p0","beginTeam",1,"paper");
    board.Send("sub","beginTeam",1,"sheet","sheet");
    board.Send("p1","official",1,member:"sheet");
    Equal(0,board.Match.Board.ReadyTeamIds.Count);
    True(board.Match.Board.Handoff==null);
    board.Illegal("sub","beginTeam",1,"sheet","sheet");
    board.Send("sub","beginTeam",1,"paper");
    board.Send("sheet","confirmReady",1);
    board.Send("p2","confirmReady",1);
    Equal("countdown",board.Match.Phase);
    board.Illegal("owner","official",1,member:"p0");
}

static void TeamTurn()
{
    var room = new TestRoom();
    room.Join("friend", 0);
    room.Send("owner", "turnMode", 0, "team");
    room.SaveAndLoad();
    MustReject(() => room.Start("mime", 0, executor: "friend"));
    room.Start("mime", 0);
    var view = room.View("p0", 0);
    Equal("team", view.TurnMode);
    Equal("", view.ExecutorId);
    Equal("p0", view.ControllerId);
    room.Illegal("friend", "beginTeam", 0);
    room.Send("p0", "beginTeam", 1);
    True(room.View("p0", 1).Card!.Answer.Length > 0);
    foreach (var actor in new[] { "owner", "friend", "tv", "p1" })
        Equal("", room.View(actor, 1).Card!.Answer);
}

static TestRoom OfflineOrganizer()
{
    var room = new TestRoom(connected: false);
    room.Send("owner", "controlMode", 0, "organizer");
    room.Send("owner","turnMode",0,"auto");
    room.AddOffline(0, "Ada");
    True(!room.View("owner", 0).Actions.Contains("start"));
    room.AddOffline(1, "Bea");
    room.SaveAndLoad();
    var lobby = room.View("owner", 0);
    Equal("organizer", lobby.ControlMode);
    True(lobby.Teams.All(t => t.OfficialId == ""));
    True(lobby.Actions.Contains("start") && lobby.Actions.Contains("board"));
    return room;
}

static void OrganizerSecrecy()
{
    var room = new TestRoom();
    room.Join("owner",1);
    room.Start("words",0);
    room.Send("p0","beginTeam",0);
    Equal("Soffitta",room.View("p1",0).Card!.Answer);
    Equal("",room.View("owner",0).Card!.Answer);
    Equal(0,room.View("owner",0).Card!.Forbidden.Count);
    room.Send("p0","pass",1);
    True(room.View("owner",1).LastCard==null);
    room.Send("owner","suspend",2);
    room.SaveAndLoad();
    Equal("",room.View("owner",5).Card!.Answer);
    room.Send("owner","restore",6);
    Equal("Lanterna",room.View("p0",6).Card!.Answer);
    True(!JsonSerializer.Serialize(room.View("owner",6)).Contains("Lanterna"));

    foreach (var game in new[] {"words","mime","draw","lips"})
    {
        var shared=OfflineOrganizer();
        shared.AddOffline(0,"Ciro");
        shared.Start(game,0,seconds:10);
        var key=Guid.NewGuid();
        shared.Apply("owner",new Move {Type="beginTeam",PerformerKey=key},1);
        shared.Match.ActivityVisibility.Rules.Add(new() {Content="answer",Phase="*",Audience="all"});
        shared.SaveAndLoad();
        var live=shared.View("owner",2);
        var answer=shared.Match.Card!.Answer;
        var state=JsonSerializer.Serialize(live);
        True(!state.Contains(key.ToString()) && !state.Contains(answer));
        Equal("",live.Card!.Prompt);
        var window=live.Window;
        PerformerView? Secret(string actor,Guid access,string w) =>
            Engine.PerformerCard(shared.Match,actor,access,w,shared.At(2));
        True(Secret("tv",key,window)==null && Secret("owner",Guid.NewGuid(),window)==null);
        True(Secret("owner",key,"stale")==null);
        Equal(answer,Secret("owner",key,window)!.Answer);
        Equal(game=="words" ? 5 : 0,Secret("owner",key,window)!.Forbidden.Length);
        True(Engine.PerformerCard(shared.Match,"owner",key,window,shared.At(11))==null);
        True(Engine.Tick(shared.Match,shared.At(11)));
        True(shared.Match.PerformerKey==null && Secret("owner",key,window)==null);
        if (game!="words") Equal(answer,shared.View("owner",11).Card!.Answer);
    }
}

static void CardStatistics()
{
    var room=new TestRoom();
    room.Start("words",0,seconds:10);
    room.Send("p0","beginTeam",2);
    room.Send("p0","pass",3);
    room.Send("p0","propose",5,"correct");
    room.Send("p1","accept",9);
    room.SaveAndLoad();
    True(Engine.Tick(room.Match,room.At(16)));
    True(room.Match.CardSamples.SequenceEqual(new CardSample[] {
        new("fixture-0","skipped",1000,0), new("fixture-1","correct",2000,0),
        new("fixture-2","timeout",7000,0)
    }));
    True(!JsonSerializer.Serialize(room.View("owner",16)).Contains("fixture-"));
    room.Start("person",17,seconds:50);
    room.Send("p1","buzz",28);
    room.Send("p1","submit",31,"Leonardo");
    Equal(new CardSample("fixture-3","correct",11000,2),room.Match.CardSamples.Single());
    room.Send("p0","cancel",33);
    room.Send("p1","yes",34);
    Equal("cancelled",room.Match.RoundOutcome);
    Equal(1,room.Match.CardSamples.Count);
}

static void OrganizerBoard()
{
    var room = OfflineOrganizer();
    room.AddOffline(0, "Ciro");
    room.AddOffline(1,"Dario");
    var replacement = room.Match.Members.Single(m => m.Name == "Ciro").Id;
    room.Apply("owner", new Move { Type = "board", Rounds = 2, Board = new(new() { ["words"] = 1 }) }, 0);
    Engine.PrepareTurn(room.Match, room.At(1));
    room.Illegal("owner", "confirmReady", 1);
    True(room.CanForTeam(0, "confirmReady", 1));
    room.ForTeam(0, "confirmReady", 1);
    MustReject(() => room.ForTeam(0, "confirmReady", 1));
    room.Send("owner", "changeExecutor", 1, member: replacement);
    Equal(0, room.Match.Board!.ReadyTeamIds.Count);
    room.ForTeam(0, "confirmReady", 2);
    room.ForTeam(1, "confirmReady", 2);
    Engine.Launch(room.Match, new Card { Id="word", Game="words", Answer="Ponte" }, room.At(5));
    room.SaveAndLoad();
    var waiting = room.View("owner", 5);
    Equal("teamReady", waiting.Phase);
    Equal("owner", waiting.ControllerId);
    Equal(replacement, waiting.ExecutorId);
    True(waiting.Card is null && waiting.Actions.Contains("beginTeam"));
    True(!room.CanForTeam(0, "beginTeam", 5));
    room.Send("owner", "beginTeam", 6);
    Equal("", room.View("owner", 6).Card!.Answer);
    Equal("", room.View("tv", 6).Card!.Answer);
    room.Illegal("owner", "pass", 7);
    MustReject(() => room.ForTeam(1, "pass", 7));
    room.ForTeam(0, "pass", 7);
    Equal(2, room.Match.RemainingPasses);
    True(room.View("owner", 7).CanProposeCorrect);
    MustReject(() => room.ForTeam(1, "propose", 8, "correct"));
    room.ForTeam(0, "propose", 8, "correct");
    True(!room.View("owner", 8).CanProposeCorrect);
    MustReject(() => room.ForTeam(0, "accept", 9));
    room.ForTeam(1, "accept", 9);
    Equal(1, room.Score(0));
    Equal("playing", room.Match.Phase);
    Equal("owner", room.Match.Moves.Single().ActorId);
    room.ForTeam(1, "propose", 10, "wrong");
    room.ForTeam(0, "accept", 11);
    Equal(0, room.Score(0));
}

static void OrganizerDrawing()
{
    var room = OfflineOrganizer();
    var actor = room.AddOffline(0, "Carla");
    room.Send("owner", "turnMode", 0, "team");
    room.Start("draw", 0);
    Equal("", room.Match.ExecutorId);
    Equal("owner", room.View("tv", 0).ControllerId);
    room.Illegal("owner", "beginTeam", 1, "sheet", actor);
    var key = Guid.NewGuid();
    room.Apply("owner",new Move { Type="beginTeam", Value="paper", PerformerKey=key },1);
    Equal("",room.View("owner", 1).Card!.Answer);
    Equal("", room.View("tv", 1).Card!.Answer);
    room.Illegal("owner", "answered", 2);
    MustReject(() => room.ForTeam(1, "answered", 2));
    room.ForTeam(0, "answered", 2);
    MustReject(() => room.ForTeam(0, "accept", 3));
    room.ForTeam(1, "reject", 3);
    True(Engine.PerformerCard(room.Match,"owner",key,room.Match.Window,room.At(3))==null);
    room.ForTeam(0, "answered", 4);
    room.ForTeam(1, "accept", 5);
    Equal(3, room.Score(0));
    Equal("roundEnd", room.Match.Phase);
}

static void OrganizerHandsets()
{
    // Team choice and an offline performer both use the borrowed handset,
    // even if connected teammates appeared first in the roster.
    foreach (var teamChoice in new[] {true,false})
    {
        var mixed=new TestRoom();
        mixed.Join("mate",0);
        mixed.Send("owner","controlMode",0,"organizer");
        var executor=mixed.AddOffline(0,"Ada");
        mixed.Send("owner","turnMode",0,teamChoice ? "team" : "auto");
        mixed.Start("words",0,executor:teamChoice ? "" : executor);
        mixed.SaveAndLoad();
        Equal("owner",mixed.View("owner",0).ControllerId);
        True(mixed.View("owner",0).Actions.Contains("beginTeam"));
        mixed.Illegal("p0","beginTeam",0);
        mixed.Illegal("mate","beginTeam",0);
        var key=Guid.NewGuid();
        mixed.Apply("owner",new Move {Type="beginTeam",PerformerKey=key},1);
        foreach(var actor in new[]{"owner","p0","mate"})
            Equal("",mixed.View(actor,1).Card!.Answer);
        Equal("Soffitta",Engine.PerformerCard(mixed.Match,"owner",key,mixed.Match.Window,mixed.At(1))!.Answer);
    }

    var room = new TestRoom();
    room.Join("owner", 1);
    room.Send("owner", "controlMode", 0, "organizer");
    room.Send("owner","turnMode",0,"auto");
    room.AddOffline(0,"Compagno");
    room.Start("lips", 0, executor: "p0");
    var view = room.View("owner", 0);
    Equal("p0", view.ExecutorId);
    Equal("p0", view.ControllerId);
    room.Illegal("owner", "beginTeam", 0);
    room.Send("p0", "beginTeam", 0);
    Equal("Buona mattina", room.View("p0", 1).Card!.Answer);
    Equal("", room.View("owner", 1).Card!.Answer);
    room.Illegal("p0", "submit", 1, "Buona mattina");
    room.Illegal("owner", "submit", 1, "Buona mattina");
    MustReject(() => room.ForTeam(1, "submit", 1, "Buona mattina"));
    MustReject(() => room.ForTeam(0, "submit", 1, "Buona mattina"));
    room.Illegal("p0", "answered", 1);
    room.ForTeam(0, "answered", 1);
    True(!room.View("owner", 1).CanProposeCorrect);
    Equal("",room.View("owner",1).Card!.Answer);
    Equal("",room.View("owner",1).Submission);
    True(room.View("owner",1).AnswerMatches==null);
    MustReject(() => room.ForTeam(0, "propose", 1, "correct"));
    MustReject(() => room.ForTeam(1, "propose", 1, "correct"));
    MustReject(() => room.ForTeam(0, "accept", 2));
    room.ForTeam(1, "accept", 2);
    Equal(3, room.Score(0));
    Equal(0, room.Score(1));
}

static void OrganizerVotes()
{
    var room = new TestRoom(3);
    room.Send("owner", "controlMode", 0, "organizer");
    room.Send("owner", "controlMode", 0, "officials");
    Equal("p0", room.Match.Teams[0].OfficialId);
    room.Send("owner", "controlMode", 0, "organizer");
    room.Start("quiz", 0);
    Equal(0, room.View("tv", 0).TeamActions.Count);
    Equal(0, room.View("p0", 0).TeamActions.Count);
    room.Illegal("owner", "buzz", 1);
    MustReject(() => room.Apply("owner", new Move { Type="buzz", TeamId="missing" }, 1));
    MustReject(() => room.ForTeam(0, "buzz", 1, actor: "p0"));
    room.ForTeam(1, "pause", 1);
    MustReject(() => room.ForTeam(1, "yes", 1));
    room.ForTeam(0, "yes", 2);
    Equal("paused", room.Match.Phase);
    room.ForTeam(1, "resume", 3);
    MustReject(() => room.ForTeam(1, "resume", 3));
    room.ForTeam(0, "resume", 3);
    Equal("paused", room.Match.Phase);
    room.ForTeam(2, "resume", 4);
    room.ForTeam(1, "buzz", 5);
    Equal(room.Team(1), room.Match.AnswerTeamId);
    room.Illegal("owner", "submit", 5, "Sei");
    MustReject(() => room.ForTeam(0, "submit", 5, "Sei"));
    room.ForTeam(1, "submit", 6, "Sei");
    Equal(2, room.Score(1));
    room.ForTeam(0, "cancel", 7);
    room.ForTeam(1, "yes", 7);
    room.SaveAndLoad();
    MustReject(() => room.ForTeam(1, "yes", 8));
    Equal(2, room.Score(1));
    room.ForTeam(2, "yes", 8);
    Equal(0, room.Score(1));
    Equal("cancelled", room.Match.RoundOutcome);
}

static void OrganizerOrder()
{
    var room = OfflineOrganizer();
    room.Start("order", 0);
    var correct = string.Join(",", room.Match.Card!.Items.Select(item => room.Match.OrderOptions.IndexOf(item) + 1));
    var wrong = string.Join(",", correct.Split(',').Reverse());
    room.Illegal("owner", "submit", 1, correct);
    room.ForTeam(1, "submit", 1, correct);
    room.SaveAndLoad();
    Equal(1, room.View("tv", 1).SubmittedCount);
    Equal(0, room.Score(1));
    True(!room.CanForTeam(1, "submit", 1) && room.CanForTeam(0, "submit", 1));
    MustReject(() => room.ForTeam(1, "submit", 1, wrong));
    room.ForTeam(0, "submit", 1, wrong);
    Equal("roundEnd", room.Match.Phase);
    Equal(0, room.Score(0));
    Equal(3, room.Score(1));
    Equal(2, room.View("owner", 1).SimultaneousResults.Count);
}

static void TeamReadiness()
{
    foreach (var game in new[] { "words", "draw", "lips", "mime" })
    {
        var room = new TestRoom();
        room.Send("owner","turnMode",0,"auto");
        room.Join("actor", 0);
        room.Start(game, 0, seconds: 30);
        Equal("teamReady", room.Match.Phase);
        Equal("actor", room.Match.ExecutorId);
        True(room.Match.ClockStartedAt is null);
        Equal(1, room.Match.UsedCardIds.Count);
        True(!Engine.Tick(room.Match, room.At(120)));
        foreach (var id in new[] { "actor", "p0", "p1", "owner", "tv" })
        {
            var view = room.View(id, 120);
            Equal(30_000, view.RemainingMs);
            True(view.Card == null && view.LastCard == null && view.Proposal == null);
            True(!JsonSerializer.Serialize(view).Contains(room.Match.Card!.Answer));
            Equal(id == "actor", view.Actions.Contains("beginTeam"));
            if (id != "actor") room.Illegal(id, "beginTeam", 120);
        }
        room.Illegal("actor", "beginTeam", 120, "unexpected");
        if (game != "draw") room.Illegal("actor", "beginTeam", 120, "sheet", "actor");
        room.Illegal("p0", "answered", 120);
        room.Illegal("actor", "pass", 120);
        room.Illegal("p1", "propose", 120, "wrong");
        room.Send("owner", "suspend", 121);
        room.SaveAndLoad();
        True(room.View("actor", 180).Card == null);
        room.Send("owner", "restore", 190);
        Equal("teamReady", room.Match.Phase);
        room.Send("actor", "beginTeam", 200);
        Equal("playing", room.Match.Phase);
        Equal(room.Match.Card!.Answer, room.View("actor", 200).Card!.Answer);
        Equal(29_000, room.View("tv", 201).RemainingMs);
        room.Illegal("actor", "beginTeam", 202);
    }
}

static void SecretPrompt()
{
    var room = new TestRoom();
    room.Send("owner","turnMode",0,"auto");
    room.Join("actor", 0);
    var rules = new List<VisibilityRule>
    {
        new() { Content="prompt",Phase="playing",Audience="all" },
        new() { Content="answer",Phase="*",Audience="all" },
    };
    MustReject(() => room.Apply("owner",new Move { Type="visibility",Game="draw",Rules=rules },0));
    room.Start("draw",at:1,card:new Card { Game="draw",Id="x",Prompt="Cavallo",Answer="Cavallo" });
    // Old saved visibility overrides must not leak the drawing before the verdict.
    room.Match.ActivityVisibility.Rules = rules;
    room.Send("actor","beginTeam",1,"paper");
    Equal("Cavallo",room.View("actor",2).Card!.Answer);
    Equal("",room.View("tv",2).Card!.Prompt);
    room.Send("actor","answered",2);
    Equal("Cavallo",room.View("p1",3).Card!.Answer);
    foreach (var id in new[] { "p0", "owner", "tv" })
        True(!JsonSerializer.Serialize(room.View(id,3)).Contains("Cavallo"));
}

static void BoardTests()
{
    var word=new TestRoom();
    word.Apply("owner",new Move {Type="start",Game="words",Trials=new() {
        ["words"]=new(75,10,4,Passes:0,Confirm:false,Opponents:false)
    }},0);
    word.Send("p0","beginTeam",0);
    Equal(75000,word.View("p0",0).RemainingMs);
    Equal("",word.View("p1",0).Card!.Answer);
    word.Illegal("p0","pass",1);
    word.Send("p0","propose",2,"correct");
    Equal(4,word.Score(0));
    Equal("Punti assegnati senza conferma",word.Match.Moves.Last().Reason);
    Equal("p0",word.Match.Moves.Last().ActorId);

    var direct=new TestRoom();
    direct.Apply("owner",new Move {Type="start",Game="lips",Trials=new() {
        ["lips"]=new(30,10,6,Spoken:true,Confirm:false)
    }},0);
    direct.Send("p0","beginTeam",0);
    direct.Send("p0","answered",2);
    Equal(6,direct.Score(0));
    Equal("Punti assegnati senza conferma",direct.Match.Moves.Last().Reason);
    direct.Illegal("p1","accept",3);

    var written=new TestRoom();
    written.Apply("owner",new Move {Type="start",Game="lips",Trials=new() {
        ["lips"]=new(30,10,3,Confirm:false)
    }},0);
    written.Send("p0","beginTeam",0);
    True(written.Match.ActiveTrial!.Spoken);
    written.Illegal("p0","submit",1,written.Match.Card!.Answer);
    written.Send("p0","answered",1);
    Equal("Punti assegnati senza conferma",written.Match.Moves.Last().Reason);
    Equal(3,written.Score(0));

    var spoken=new TestRoom();
    spoken.Apply("owner",new Move {Type="start",Game="lips",Trials=new() {
        ["lips"]=new(30,10,6,Spoken:true)
    }},0);
    spoken.Send("p0","beginTeam",0);
    spoken.Illegal("p0","submit",1,"Buona mattina");
    spoken.Send("p0","answered",2);
    spoken.Send("p1","accept",3);
    Equal(6,spoken.Score(0));
    Equal("Frase indovinata",spoken.Match.Moves.Last().Reason);

    var random=new Random(3041);
    string[] ids=["quiz","draw","words","morph","person","lips","guillotine","order","mime","music","discover","sketch"];
    for(int count=0;count<5000;count++)
    {
        int rounds=random.Next(1,21), teams=random.Next(2,13);
        var weights=ids.Take(random.Next(1,ids.Length+1)).ToDictionary(g=>g,_=>random.Next(1,101));
        var plan=Engine.Plan(new(weights),rounds,teams,random);
        Equal(rounds*teams,plan.Count);
        foreach(var (game,weight) in weights)
        {
            var perTeam=new int[teams];
            for(int i=0;i<plan.Count;i++) if(plan[i]==game) perTeam[i%teams]++;
            True(perTeam.Max()-perTeam.Min()<=1);
            True(Math.Abs(perTeam.Sum()-rounds*teams*weight/(double)weights.Values.Sum())<1);
        }
    }
    foreach (var game in ids)
    {
        var test=new TestRoom();
        test.Join("mate",0); test.Join("other",1);
        test.Apply("owner",new Move { Type="board",Rounds=1,
            Board=new(new() { [game]=1 },Confirmation:"auto") },0);
        Engine.PrepareTurn(test.Match,test.At(1));
        Equal("boardReady",test.Match.Phase);
        test.Illegal("owner","forceReady",1);
        test.Illegal("mate","confirmReady",1);
        test.Send("p1","confirmReady",1);
        test.SaveAndLoad();
        test.Illegal("p1","confirmReady",1);
        Equal("boardReady",test.Match.Phase);
        test.Send("p0","confirmReady",1);
        Equal("countdown",test.Match.Phase);
        test.SaveAndLoad();
        foreach(var actor in new[]{"owner","tv","p0","p1","other","mate"})
        {
            var v=test.View(actor,2);
            True(v.Card==null && v.LastCard==null && v.Strokes.Count==0 && v.Submission=="");
            True(!v.Actions.Contains("buzz") && !v.Actions.Contains("pass") && !v.Actions.Contains("submit"));
        }
    }
    var sample=new BoardOptions(new() {["quiz"]=20,["draw"]=20,["words"]=60});
    var exact=Engine.Plan(sample,10,3,random);
    for(int t=0;t<3;t++)
    {
        var turns=exact.Where((_,i)=>i%3==t).ToList();
        Equal(2,turns.Count(g=>g=="quiz"));
        Equal(2,turns.Count(g=>g=="draw"));
        Equal(6,turns.Count(g=>g=="words"));
    }
    var even=Engine.Plan(new(new(){["quiz"]=1,["draw"]=1}),20,12,random);
    for(int i=12;i<even.Count;i++) True(even[i]!=even[i-12]);
    MustReject(()=>Engine.Plan(new(new(){["quiz"]=0}),1,2,random));
    MustReject(()=>Engine.Plan(new(new(){["bad"]=1}),1,2,random));
    var room=new TestRoom();
    room.Join("mate",0);
    room.Join("other",0);
    room.Send("owner","turnMode",0,"auto");
    room.AddOffline(1,"Lina");
    var move=new Move {Type="board",Rounds=2,Board=new(new() {["words"]=1},WordPasses:5)};
    MustReject(()=>room.Apply("p0",move,0));
    room.Apply("owner",move,0);
    Engine.PrepareTurn(room.Match,room.At(1));
    room.SaveAndLoad();
    Equal("boardReady",room.Match.Phase);
    room.Illegal("mate","confirmReady",1);
    foreach(var actor in new[]{"p0","p1","owner","mate","tv"})
        True(room.View(actor,1).Card==null && room.View(actor,1).LastCard==null);
    room.Illegal("p1","changeExecutor",1,member:"other");
    room.Send("p0","changeExecutor",1,member:"p0");
    Equal("p0",room.Match.ExecutorId);
    room.Send("p0","changeExecutor",1,member:"other");
    room.Illegal("mate","confirmReady",1);
    room.Send("p0","changeExecutor",1,member:"mate");
    room.Send("p0","confirmReady",2);
    room.Illegal("p1","forceReady",2);
    room.Send("owner","forceReady",2);
    room.SaveAndLoad();
    Equal(1,room.Match.Board!.ReadyTeamIds.Count);
    var secret=new Card {Id="testword",Game="words",Answer="Segreto"};
    MustReject(()=>Engine.Launch(room.Match,secret,room.At(4)));
    room.Send("owner","suspend",4);
    room.Send("owner","restore",7);
    MustReject(()=>Engine.Launch(room.Match,secret,room.At(9)));
    Engine.Launch(room.Match,secret,room.At(10));
    Equal("teamReady",room.Match.Phase);
    True(room.View("tv",10).Card==null && room.Match.Board!.Due==null);
    room.Send("mate", "beginTeam", 10);
    Equal("owner",room.Match.Board!.History.Single().ForcedBy!);
    Equal(room.Match.Teams[1].Id,room.Match.Board.History.Single().MissingTeams!.Single());
    Equal("",room.View("tv",10).Card!.Answer);
    Equal("Segreto",room.View("mate",10).Card!.Answer);
    Equal(5,room.View("mate",10).RemainingPasses);
    room.Send("mate","pass",11);
    Equal(4,room.View("mate",11).RemainingPasses);
    True(Engine.Tick(room.Match,room.At(70)));
    Equal("Segreto",room.View("tv",70).Card!.Answer);
    room.Illegal("owner","start",71);
    Engine.PrepareTurn(room.Match,room.At(79));
    True(room.View("tv",79).LastCard==null && room.View("tv",79).Card==null);
    room.Send("p1","confirmReady",80);
    room.Send("p0","confirmReady",80);
    Engine.Launch(room.Match,new Card {Id="test2",Game="words",Answer="Altra"},room.At(83));
    Equal("teamReady",room.Match.Phase);
    True(room.View("tv",83).Card==null && room.Match.Board!.Due==null);
    room.Send("p1", "beginTeam", 83);
    Equal(5,room.View("p1",83).RemainingPasses);
    room.Send("p1","pass",142);
    Equal("playing",room.Match.Phase);
    Equal(1000,room.View("p1",142).RemainingMs);
    True(Engine.Tick(room.Match,room.At(143)));
    Equal("Altra",room.View("tv",143).Card!.Answer);
    Engine.PrepareTurn(room.Match,room.At(151));
    Equal("other",room.Match.ExecutorId);
    var delayed=new TestRoom();
    delayed.Join("mate",0); delayed.Join("other",1);
    delayed.Apply("owner",new Move { Type="board",Rounds=3,
        Board=new(new() {["quiz"]=1,["order"]=1,["draw"]=1}) },0);
    var original=delayed.Match.Board!.Schedule.ToArray();
    Engine.DeferTurn(delayed.Match,delayed.At(1));
    delayed.SaveAndLoad();
    Equal("boardBlocked",delayed.Match.Phase);
    True(original.SequenceEqual(delayed.Match.Board!.Schedule));
    Equal(0,delayed.Match.UsedCardIds.Count);
    delayed.Send("p0","retryBoard",5);
    Engine.PrepareTurn(delayed.Match,delayed.At(5));
    Equal("boardReady",delayed.Match.Phase);
    Equal(original[0],delayed.Match.Game);
    True(original.SequenceEqual(delayed.Match.Board.Schedule));
    Equal(0,delayed.Match.Turn);
}

static void WordVisibility()
{
    var room = new TestRoom(teams: 3);
    room.Join("mate", 0);
    room.Send("owner","turnMode",0,"auto");
    room.Join("opponent", 2);
    room.Join("guesser", 0);
    room.Start("words", at: 0, executor: "mate");
    room.Send("mate", "beginTeam", 0);
    var edit = new Move
    {
        Type = "visibility", Game = "words", Rules =
        [
            new VisibilityRule { Content = "answer", Phase = "playing", Audience = "turn" },
        ],
    };
    MustReject(() => room.Apply("owner", edit, 0));
    // A profile saved by an earlier release must not expose the active card.
    room.Match.ActivityVisibility.Rules = edit.Rules;
    foreach (var actor in new[] { "mate", "p1", "p2" })
    {
        Equal("Soffitta", room.View(actor, 0).Card!.Answer);
        Equal(5, room.View(actor, 0).Card!.Forbidden.Count);
    }
    foreach (var actor in new[] { "p0", "guesser", "owner", "tv", "opponent" })
    {
        var card = room.View(actor, 0).Card!;
        Equal("", card.Answer);
        Equal("", card.Prompt);
        Equal(0, card.Forbidden.Count);
    }
    room.Match.ActivityVisibility.Rules.Add(new VisibilityRule { Content = "answer", Phase = "closed", Audience = "all" });
    room.Illegal("p0", "submit", 1, "Soffitta");
    room.Illegal("p0", "pass", 1);
    room.Illegal("opponent", "propose", 1, "wrong");
    room.Illegal("mate", "propose", 1, "wrong");
    room.Illegal("p1", "propose", 1, "correct");
    room.Send("mate", "propose", 2, "correct");
    Equal(0, room.Score(0));
    Equal(58000, room.View("p1", 8).RemainingMs);
    True(room.View("guesser", 8).Proposal == null);
    room.Illegal("mate", "accept", 8);
    room.Illegal("p0", "accept", 8);
    room.Illegal("opponent", "accept", 8);
    room.Send("p1", "accept", 8);
    room.Illegal("p2", "accept", 8);
    Equal(1, room.Score(0));
    Equal("Soffitta", room.View("tv", 8).LastCard!.Answer);
    Equal("Lanterna", room.View("mate", 8).Card!.Answer);
    Equal("", room.View("opponent", 8).Card!.Answer);
    foreach (var actor in new[] { "p0", "guesser", "opponent", "owner" })
        Equal("Soffitta", room.View(actor, 8).LastCard!.Answer);
    True(Engine.Tick(room.Match, room.At(66)));
    Equal("Soffitta", room.View("tv", 66).Card!.Answer);
}

static void WordCaptains()
{
    foreach (var (enabled,all) in new[] { (false,false), (true,false), (true,true), (false,true) })
    {
        var room=new TestRoom(teams:3);
        room.Send("owner","turnMode",0,"team");
        room.Join("mate",0);
        room.Join("other",1);
        room.Join("owner",2);
        room.Send("p2","official",0,member:"owner");
        room.Apply("owner",new Move { Type="start",Game="words",Trials=new() {
            ["words"]=new(60,10,1,Opponents:enabled,AllOpponents:all)
        }},0);
        room.Send("p0","beginTeam",0);
        room.SaveAndLoad();
        foreach (var actor in new[]{"p0","p1","owner","p2","other","mate","tv"})
        {
            var expected=actor=="p0" || enabled && (actor is "p1" or "owner" || all && actor is "other" or "p2");
            var view=room.View(actor,1);
            Equal(expected,view.Card!.Answer=="Soffitta");
            Equal(expected?5:0,view.Card.Forbidden.Count);
            Equal(actor is "p0" or "p1" or "owner",view.Actions.Contains("propose"));
        }
    }
}

static void OralVerdict()
{
    foreach (var game in new[]{"draw","mime","lips"})
    {
        var room=new TestRoom(teams:3);
        room.Send("owner","turnMode",0,"auto");
        room.Join("friend",0);
        room.Join("other",1);
        room.Start(game,0,seconds:20,executor:"p0");
        room.Send("p0","beginTeam",0);
        var secret=room.Match.Card!.Answer;
        foreach (var actor in new[]{"friend","p1","p2","other","owner","tv"})
        {
            Equal("",room.View(actor,1).Card!.Answer);
            room.Illegal(actor,"answered",1);
        }
        room.Illegal("p0","submit",1,secret);
        room.Send("p0","answered",2);
        room.SaveAndLoad();
        foreach (var judge in new[]{"p1","p2"})
        {
            var view=room.View(judge,50);
            Equal(secret,view.Card!.Answer);
            True(view.Actions.Contains("accept") && view.Actions.Contains("reject"));
            Equal(18000,view.RemainingMs);
        }
        foreach (var other in new[]{"friend","other","owner","tv"})
        {
            Equal("",room.View(other,50).Card!.Answer);
            room.Illegal(other,"accept",50);
        }
        room.Send("p2","reject",51);
        Equal(17000,room.View("p1",52).RemainingMs);
        Equal("",room.View("p1",52).Card!.Answer);
        room.Send("p0","answered",53);
        room.Send("p1","accept",54);
        foreach (var actor in new[]{"p0","p1","friend","other","owner","tv"})
            Equal(secret,room.View(actor,54).Card!.Answer);
        Equal(3,room.Score(0));
    }
}

static void WordDisputes()
{
    var room = new TestRoom(teams: 3);
    room.Send("owner","turnMode",0,"auto");
    room.Join("mate", 0);
    room.Start("words", 0);
    room.Send("mate", "beginTeam", 0);
    room.Send("p1", "propose", 4, "wrong");
    room.Illegal("p0", "accept", 5);
    room.Illegal("mate", "pass", 5);
    room.Send("mate", "reject", 6);
    room.SaveAndLoad();
    Equal(0, room.Score(0));
    room.Illegal("p2", "withdraw", 7);
    room.Illegal("p2", "propose", 7, "wrong");
    room.Send("p1", "withdraw", 70);
    Equal("Soffitta", room.View("mate", 70).Card!.Answer);
    Equal(56000, room.View("mate", 70).RemainingMs);
    room.Send("mate", "propose", 71, "correct");
    room.Send("p1", "propose", 72, "wrong");
    room.Send("mate", "reject", 73);
    room.Send("p1", "propose", 75, "wrong");
    room.Illegal("p1", "accept", 76);
    room.Send("mate", "accept", 77);
    Equal(-1, room.Score(0));
    Equal(1, room.Match.Moves.Count);
    Equal("Lanterna", room.View("mate", 78).Card!.Answer);
    Equal(54000, room.View("mate", 78).RemainingMs);
    Equal(3, room.Match.RemainingPasses);
    True(Engine.Tick(room.Match, room.At(132)));
    room.Illegal("mate", "propose", 132, "correct");
}

static void WordPasses()
{
    var room = new TestRoom();
    foreach (var n in new[] { -1, 11 })
    {
        MustReject(() => room.Start("words", 0, passes: n));
        MustReject(() => Engine.Plan(new(new() { ["words"] = 1 }, WordPasses: n), 1, 2, new Random()));
    }
    room.Start("words", 0);
    room.Send("p0", "beginTeam", 0);
    Equal(3, room.Match.RemainingPasses);
    for (var i = 1; i <= 3; i++)
    {
        room.Send("p0", "pass", i);
        Equal(3-i, room.Match.RemainingPasses);
        Equal(60000-i*1000, room.View("p0", i).RemainingMs);
        Equal(0, room.Score(0));
    }
    room.Illegal("p0", "pass", 4);
    True(Engine.Tick(room.Match, room.At(60)));
    room.Start("words", 61, passes: 0);
    room.Send("p1", "beginTeam", 61);
    room.Illegal("p1", "pass", 62);
    True(Engine.Tick(room.Match, room.At(121)));
    room.Start("words", 122, passes: 10);
    room.Send("p0", "beginTeam", 122);
    room.Send("p0", "pass", 123);
    Equal(10, room.View("p0", 123).WordPasses);
    Equal(9, room.Match.RemainingPasses);
    True(Engine.Tick(room.Match, room.At(182)));
    room.Start("words", 183);
    room.Send("p1", "beginTeam", 183);
    Equal(10, room.Match.RemainingPasses);
}

static void Drawing()
{
    var room = new TestRoom(teams: 3);
    room.Send("owner","turnMode",0,"auto");
    MustReject(() => room.Start("draw", 0));
    room.Join("drawer", 0);
    room.Join("tablet", 1);
    var board = new Move { Type = "board", Rounds = 1, Board = new(new() { ["draw"] = 1 }) };
    MustReject(() => room.Apply("owner", board, 0));
    room.Join("mate", 2);
    room.Apply("owner", new Move { Type = "visibility", Game = "draw",
        Rules = [new VisibilityRule { Content = "drawing", Phase = "*", Audience = "executor" }] }, 0);
    MustReject(() => room.Start("draw", 0, executor: "p1"));
    room.Start("draw", 0, executor: "drawer");
    foreach (var id in new[] { "", "missing", "p0", "p1", "p2", "owner", "tv" })
        room.Illegal("drawer", "beginTeam", 0, "sheet", id);
    room.Send("drawer", "beginTeam", 0, "sheet", "tablet");
    Equal("tablet", room.View("tv", 0).DrawingMemberId);
    Equal("", room.View("tablet", 0).Card!.Answer);
    True(room.View("drawer", 0).Card!.Answer.Contains("cactus"));
    room.Illegal("owner", "official", 0, member: "tablet");
    room.Illegal("p1", "official", 0, member: "tablet");
    foreach (var id in new[] { "owner", "drawer", "p0", "p1", "p2", "mate", "tv" })
        room.Illegal(id, "stroke", 1, "[[0.2,0.3]]");
    room.Illegal("tablet", "stroke", 1, "[[1.5,0.3]]");
    room.Send("tablet", "stroke", 1, "[[0.2,0.3],[0.8,0.7]]");
    room.Send("tablet", "stroke", 2, "[[0.4,0.5]]");
    room.Send("tablet", "undo", 2);
    room.Send("owner", "suspend", 3);
    room.SaveAndLoad();
    Equal(0.7, room.View("tv", 100).Strokes.Single()[1][1]);
    Equal(1, room.View("tablet", 100).Strokes.Count);
    Equal(0, room.View("p0", 100).Strokes.Count);
    room.Send("owner", "restore", 101);
    Equal("tablet", room.View("tablet", 101).DrawingMemberId);
    foreach (var id in new[] { "drawer", "tablet", "p0", "p1", "p2" })
    {
        room.Illegal(id, "propose", 102, "wrong");
        room.Illegal(id, "submit", 102, "Cactus");
        if (id != "drawer") room.Illegal(id, "answered", 102);
    }
    room.Send("drawer", "answered", 102);
    Equal("verdict", room.Match.Phase);
    Equal("correct", room.View("p1", 102).Proposal!.Value);
    Equal(room.Team(0), room.Match.Proposal!.TeamId);
    Equal(0, room.Score(0));
    room.Illegal("tablet", "clear", 102);
    room.Illegal("tablet", "accept", 102);
    room.Illegal("p0", "reject", 102);
    room.Illegal("p1", "propose", 102, "correct");
    room.Send("owner", "suspend", 103);
    room.SaveAndLoad();
    room.Send("owner", "restore", 203);
    Equal("verdict", room.Match.Phase);
    Equal(56_000, room.View("tv", 300).RemainingMs);
    room.Send("p2", "reject", 300);
    Equal("playing", room.Match.Phase);
    True(room.Match.Proposal is null);
    Equal(55_000, room.View("tv", 301).RemainingMs);
    Equal(1, room.View("tv", 301).Strokes.Count);
    room.Send("tablet", "clear", 301);
    room.Send("drawer", "answered", 302);
    room.Send("p1", "accept", 303);
    Equal("correct", room.Match.RoundOutcome);
    Equal(3, room.Score(0));
    room.Illegal("p2", "accept", 303);
    True(room.View("tv", 303).Card!.Answer.Contains("cactus"));
    room.Send("owner", "official", 303, member: "tablet");
    room.Start("quiz", 304);
    Equal("", room.View("tv", 304).DrawingMemberId);
    room.Illegal("tablet", "stroke", 305, "[[0,0]]");
}

static void DrawingTimeout()
{
    var room = new TestRoom();
    room.Send("owner","turnMode",0,"auto");
    room.Join("drawer", 0);
    room.Start("draw", 0, seconds: 5);
    room.Send("drawer", "beginTeam", 20, "paper");
    Equal("", room.View("drawer", 20).DrawingMemberId);
    room.Illegal("drawer", "stroke", 20, "[[0,0]]");
    room.Illegal("drawer", "answered", 25);
    True(Engine.Tick(room.Match, room.At(25)));
    Equal("timeout", room.Match.RoundOutcome);
    Equal(0, room.Score(0));
    True(room.Match.Proposal == null);

    var old = new TestRoom();
    old.Send("owner","turnMode",0,"auto");
    old.Join("actor", 0);
    old.Start("draw", 0, seconds: 5);
    old.Send("actor", "beginTeam", 0, "sheet", "actor");
    old.Send("actor", "stroke", 1, "[[0,0]]");
    old.Send("actor", "answered", 2);
    old.Match.Submission = old.Match.Card!.Answer;
    old.Match.Proposal = null;
    old.SaveAndLoad();
    Equal("", old.View("tv", 3).Submission);
    True(Engine.Tick(old.Match, old.At(10)));
    Equal("playing", old.Match.Phase);
    Equal(3000, old.View("p1", 10).RemainingMs);
    Equal("", old.Match.Submission);
    True(Engine.Tick(old.Match, old.At(13)));
    Equal("timeout", old.Match.RoundOutcome);
}

static void LipReading()
{
    var room = new TestRoom();
    room.Send("owner","turnMode",0,"auto");
    room.Join("reader", 0);
    room.Join("friend", 0);
    room.Start("lips", at: 0);
    room.Send("reader", "beginTeam", 0);
    var phrase = room.View("reader", 1).Card!.Answer;
    True(phrase.Length > 0);
    Equal("reader", room.Match.ExecutorId);
    foreach (var actor in new[] { "owner", "tv", "p0", "friend", "p1" })
    {
        Equal("", room.View(actor, 1).Card!.Answer);
        Equal("", room.View(actor, 1).Card!.Prompt);
    }
    room.Illegal("reader", "stroke", 1, "[[0,0]]");
    room.Illegal("reader", "submit", 1, phrase);
    room.Illegal("friend", "submit", 1, phrase);
    room.Illegal("p1", "buzz", 1);
    room.Illegal("p1", "propose", 1, "correct");
    room.Illegal("p0", "submit", 1, "   ");
    room.Illegal("p0", "submit", 1, "...");
    room.Illegal("owner", "official", 1, member: "reader");
    room.Send("p0", "official", 2, member: "friend");
    room.Illegal("p0", "submit", 2, phrase);
    room.Illegal("friend", "submit", 3, phrase);
    room.Illegal("friend", "answered", 3);
    room.Send("reader", "answered", 3);
    Equal(phrase,room.View("p1", 3).Card!.Answer);
    room.Send("p1", "accept", 4);
    Equal(3, room.Score(0));
    Equal(phrase, room.View("tv", 4).Card!.Answer);
}

static void Discovery()
{
    var room = new TestRoom();
    room.Join("mate", 0);
    const string answer = "Dov’è la mia bici?";
    var card = new Card { Game = "discover", Id = "board", Prompt = "Una ricerca su due ruote", Answer = answer };
    room.Start("discover", at: 0, seconds: 60, card: card);

    string Board(double when) => string.Join(' ', room.View("tv", when).Card!.MaskedWords);
    Equal("___’_ __ ___ ____?", Board(0));
    Equal(card.Prompt, room.View("tv", 0).Card!.Prompt);
    var partial = Board(30);
    True(partial != Board(0) && partial.Contains('_'));
    var full = answer.ToUpperInvariant();
    for (var i = 0; i < full.Length; i++)
    {
        True(partial[i] == '_' || partial[i] == full[i]);
        if (partial[i] == '_') True(!partial.Contains(full[i]));
    }
    True(Board(59.99).Contains('_'));
    foreach (var actor in new[] { "owner", "tv", "p0", "p1", "mate" })
    {
        var view = room.View(actor, 30);
        Equal("", view.Card!.Answer);
        Equal(partial, string.Join(' ', view.Card.MaskedWords));
        True(!JsonSerializer.Serialize(room.View(actor, 0)).Contains("bici", StringComparison.OrdinalIgnoreCase));
    }
    room.Illegal("mate", "buzz", 30);
    room.Send("p0", "buzz", 30);
    room.Illegal("p1", "buzz", 30);
    room.Illegal("mate", "submit", 31, answer);
    room.Send("owner", "suspend", 32);
    room.SaveAndLoad();
    Equal(partial, Board(90));
    Equal(30_000, room.View("tv", 90).RemainingMs);
    Equal(23_000, room.View("tv", 90).ResponseRemainingMs);
    room.Send("owner", "restore", 91);
    room.Send("p0", "submit", 92, "Dov'e la mia bici?");
    Equal("feedback", room.Match.Phase);
    True(room.View("p1", 92).AnswerMatches is null);
    True(!JsonSerializer.Serialize(room.View("tv", 92)).Contains("bici"));
    True(!room.View("p1", 92).CanProposeCorrect);
    room.Illegal("p1", "propose", 92, "correct");
    Equal(partial, Board(93));
    True(Engine.Tick(room.Match, room.At(93.5)));
    Equal(partial, Board(93.5));
    True(partial != Board(104));
    room.Send("p1", "buzz", 104);
    room.Send("p1", "submit", 105, " DOV'è  la  mia BICI? ");
    Equal(true, room.View("p0", 105).AnswerMatches);
    True(!room.View("p0", 105).CanProposeCorrect);
    Equal(full, Board(107));
    Equal(answer, room.View("tv", 107).Card!.Answer);
    Equal(-1, room.Score(0));
    Equal(2, room.Score(1));
}

static void TypoTolerance()
{
    static bool Match(string expected, string actual, params string[] aliases)
    {
        var room = new TestRoom();
        room.Start("quiz", at: 0, card: new Card
        {
            Game = "quiz", Id = "test", Prompt = "Indovina", Answer = expected, Variants = [.. aliases],
        });
        room.Send("p1", "buzz", 1);
        room.Send("p1", "submit", 2, actual);
        return room.Match.RoundOutcome == "correct";
    }
    Equal(true, Match("Roma", "ROMA!"));
    Equal(false, Match("Roma", "Rosa"));
    Equal(true, Match("Milano", "Milno"));
    Equal(true, Match("Milano", "Milnao"));
    Equal(true, Match("Milano", "Milanno"));
    Equal(true, Match("Lisbona", "Lisoba", "Lisboa"));
    Equal(false, Match("Milano", "Milama"));
    Equal(false, Match("La mia città", "Le mia città"));
    Equal(false, Match("La mia città", "mia città"));
    Equal(false, Match("Milano Torino", "Milamo Torimo"));
    Equal(false, Match("12345", "12346"));
    Equal(false, Match("6", "-6"));
    Equal(false, Match("7,5", "7 5"));
}

static void SketchRound()
{
    var room=new TestRoom();
    int[][] ink=[[0,8,200,300,400,300],[0,6,400,300,500,140],[1,8,300,240,100,60,0],
        [4,8,300,150,355,210,542,432,610,190]];
    var card=new Card {Id="ink-one",Game="sketch",Answer="Segreto",Variants=["Sinonimo"],Ink=ink};
    MustReject(()=>room.Start("sketch",0,seconds:9,card:card));
    MustReject(()=>Sketch.Validate([[0,6,900,20,20,10],..ink]));
    MustReject(()=>Sketch.Validate([[0,6,15,20,35,60,0],..ink]));
    room.Start("sketch",0,seconds:20,card:card);
    ink[0][0]=6;
    var start=room.View("tv",0).Card!.Sketch!;
    Equal(18000,start.DurationMs);
    Equal(0,start.Lines[0][0]);
    True(start.Lines.Count<ink.Length);
    var limit=Sketch.Project(ink,start.DurationMs,400,false);
    Equal(limit.Lines[0].Length,start.Lines[0].Length);
    Equal(limit.Lines[0].Length,room.View("p0",0).Card!.Sketch!.Lines[0].Length);
    var tv=room.View("tv",1);
    var visible=JsonSerializer.Serialize(tv);
    True(!visible.Contains("Segreto") && !visible.Contains("Sinonimo"));
    // Random identifiers in the JSON may contain the same digits as a hidden coordinate.
    True(!tv.Card!.Sketch!.Lines.Any(line=>line.Contains(542)));
    room.Illegal("p0","stroke",1);
    room.Send("p1","buzz",3);
    room.Send("owner","suspend",4);
    room.SaveAndLoad();
    Equal(3000,room.View("tv",40).Card!.Sketch!.ElapsedMs);
    room.Send("owner","restore",50);
    room.Send("p1","submit",51,value:"Altro");
    Equal("feedback", room.Match.Phase);
    Equal(3000, room.View("tv", 52).Card!.Sketch!.ElapsedMs);
    True(Engine.Tick(room.Match, room.At(52.5)));
    Equal(4000,room.View("p0",53.5).Card!.Sketch!.ElapsedMs);
    room.Send("p0","buzz",57);
    room.Send("p0","submit",58,value:"sinonimo");
    Equal(3, room.Score(0));
    Equal("Segreto",room.View("tv",61).Card!.Answer);
    Equal(ink.Length,room.View("tv",61).Card!.Sketch!.Lines.Count);
}

static void Morphing()
{
    var room = new TestRoom();
    var frames = PortraitFrames(10);
    room.Start("morph", at: 0, seconds: 10, responseSeconds: 4, card: new Card
    {
        Id = "morph-1", Game = "morph", Prompt = "Chi apparirà?", Answer = "Elia", Frames = frames,
    });
    foreach (var actor in new[] { "tv", "p0", "p1" })
        for (int i = 0; i < frames.Count; i++)
        {
            Equal(i, room.View(actor, i).Card!.FrameIndex);
            Equal(frames[i], room.View(actor, i).Card!.Frame);
            Equal(i, room.View(actor, i + 0.999).Card!.FrameIndex);
        }
    Equal(0, room.View("tv", 0.999).Card!.FrameIndex);
    Equal(2, room.View("tv", 2.45).Card!.FrameIndex);
    var visible = JsonSerializer.Serialize(room.View("tv", 2.45));
    True(!visible.Contains(frames[3], StringComparison.Ordinal));
    True(!visible.Contains("Elia", StringComparison.Ordinal));
    room.Send("p1", "buzz", 2.45);
    room.Send("owner", "suspend", 3.45);
    room.SaveAndLoad();
    Equal(2, room.View("tv", 40).Card!.FrameIndex);
    Equal(3_000, room.View("tv", 40).ResponseRemainingMs);
    room.Send("owner", "restore", 50);
    room.Send("p1", "submit", 52, value: "Eva");
    Equal(-1, room.Score(1));
    Equal(2, room.View("tv", 53).Card!.FrameIndex);
    True(Engine.Tick(room.Match, room.At(53.5)));
    Equal(2, room.View("tv", 54.04).Card!.FrameIndex);
    Equal(3, room.View("tv", 54.05).Card!.FrameIndex);
    Equal(frames[3], room.View("tv", 54.05).Card!.Frame);
    Equal(7_000, room.View("tv", 54.05).RemainingMs);
    True(Engine.Tick(room.Match, room.At(61.05)));
    Equal("Elia", room.View("tv", 61.05).Card!.Answer);
}

static Card Track() => new()
{
    Game = "music", Id = "track-private", Prompt = "Testo del provider",
    Answer = "Cartolina segreta", Variants = ["La cartolina"], Explanation = "Arcobaleno",
};

static void SongClues()
{
    var song = new Card
    {
        Id = "song-1", Game = "person", Prompt = PartyGameRules.SongPrompt,
        Answer = "La notte serena", Explanation = "Banda Blu",
        Items = ["Estate", "Pianoforte", "Torino", "Festival", "1993"], SongFacts = ["Curiosità nascosta"],
    };
    var room = new TestRoom();
    room.Start("person", 0, seconds: 50, card: song);
    room.SaveAndLoad();
    foreach (var actor in new[] {"p0", "p1", "owner", "tv"})
    {
        var view = room.View(actor, 0);
        True(view.SongClues && !view.SongArchive);
        Equal("Estate", view.Card!.Items.Single());
        True(view.Card.SongFacts is null);
        Equal("", view.Card.Answer);
        Equal("", view.Card.Explanation);
    }
    room.Send("p1", "buzz", 10);
    Equal(2, room.View("tv", 11).Card!.Items.Count);
    room.Send("p1", "submit", 12, "Notte serena");
    True(!room.View("p0", 12).CanProposeCorrect);
    Equal("correct", room.Match.RoundOutcome);
    Equal("Curiosità nascosta", room.View("tv", 14).Card!.SongFacts!.Single());
    Equal(4, room.Score(1));
    True(!Engine.CardAvailable(room.Match, new Card
        { Game = "music", Id = "local-file", Answer = song.Answer, Explanation = song.Explanation }));
    var wrong = new TestRoom();
    wrong.Start("person", 0, card: song);
    wrong.Send("p0", "buzz", 1);
    wrong.Send("p0", "submit", 2, song.Explanation);
    wrong.Illegal("p1", "propose", 3, "correct");

    song.Game="songClues";
    var separate=new TestRoom();
    separate.Apply("owner",new Move {Type="board",Rounds=1,
        Board=new(new() {["songClues"]=1},Confirmation:"auto"),
        Trials=new() {["songClues"]=new(40,8,7,Pace:200)} },0);
    Engine.PrepareTurn(separate.Match,separate.At(1));
    Equal("countdown",separate.Match.Phase);
    Engine.Launch(separate.Match,song,separate.At(4));
    separate.SaveAndLoad();
    Equal("songClues",separate.Match.Game);
    Equal(8,separate.Match.ResponseSeconds);
    Equal(2,separate.View("tv",8).Card!.Items.Count);
    separate.Send("p1","buzz",8);
    separate.Send("p1","submit",9,song.Answer);
    Equal(6,separate.Score(1));
    True(!Engine.CardAvailable(separate.Match,new Card {Game="music",Id="alt",Answer=song.Answer,Explanation=song.Explanation}));
}

static void MusicTitles()
{
    static void Check(string title, string answer, bool valid, params string[] aliases)
    {
        var room = new TestRoom();
        room.Start("music", 0, card: new Card
        {
            Game = "music", Id = "title", Answer = title, Explanation = "Banda Blu", Variants = [.. aliases],
        });
        True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(1)));
        room.Send("p1", "buzz", 2);
        True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(3)));
        room.Send("p1", "submit", 4, answer);
        var view = room.View("p0", 4);
        Equal(valid ? "roundEnd" : "feedback", view.Phase);
        Equal(valid ? true : (bool?)null, view.AnswerMatches);
        True(!view.CanProposeCorrect);
        room.Illegal("p0", "propose", 4, "correct");
    }

    Check("La notte serena", "Notte serena", true);
    Check("Notte serena", "Una notte serena", true);
    Check("Le nuvole", "Nuvloe", true);
    Check("L’estate", "estate", true);
    Check("Estate", "Un'estate", true);
    Check("Gli alberi", "Alberi", true);
    Check("Sole", "Pianeta", true, "Il pianeta");
    Check("La notte serena", "La notte", false);
    Check("La notte serena", "Nott serna", false);
    Check("La notte", "Le notte", false);
    Check("Sotto la luna", "Sotto luna", false);
    Check("La luna", "Lana", false);
    Check("Il 7", "-7", false);
    Check("La banda blu", "Banda Blu", false);
    Check("La notte serena (Remastered2008)", "La notte serena", true);
    Check("La notte serena (Remastered 2008)", "Notte serena", true);
    Check("Notte serena [2008 Remaster]", "Notte serena", true);
    Check("Notte serena - 2008 Remastered Version", "Notte serena", true);
    Check("Notte serena", "Notte serena (Remastered 2008)", true);
    Check("Notte serena (Remastered2008)", "Notte serena (Remastered2008)", true);
    Check("La notte (che verrà)", "La notte", false);
    Check("La notte (Live 2008)", "La notte", false);
    Check("1999 (Remastered 2008)", "1998", false);
    Check("La notte (Remastered 2008)", "Banda Blu", false);
}

static void MusicPlayback()
{
    var room = new TestRoom();
    room.Start("music", at: 0, skip: true, card: Track());
    var match = room.Match;
    var start = match.Window;
    Equal("musicStart", match.Phase);
    Equal(room.At(0), match.MusicPendingSince);
    True(match.ClockStartedAt is null);
    Equal(45_000, room.View("tv", 2).RemainingMs);
    room.Illegal("p0", "buzz", 1);
    True(!Engine.ConfirmMusic(match, "obsolete", room.At(1)));
    True(Engine.ConfirmMusic(match, start, room.At(2)));
    True(!Engine.ConfirmMusic(match, start, room.At(3)));
    Equal("playing", match.Phase);
    True(match.MusicPendingSince is null);
    foreach (var actor in new[] { "owner", "p0", "p1", "tv" })
    {
        var view = room.View(actor, 3);
        Equal("Ascolta il brano", view.Card!.Prompt);
        True(view.AnswerMatches is null);
        var json = JsonSerializer.Serialize(view);
        foreach (var secret in new[] { "track-private", "Cartolina", "Arcobaleno", "provider" })
            True(!json.Contains(secret, StringComparison.OrdinalIgnoreCase));
    }

    room.Send("p1", "buzz", 4.25);
    Equal("musicPause", match.Phase);
    Equal(room.Team(1), match.AnswerTeamId);
    room.Illegal("p0", "buzz", 4.25);
    room.Illegal("p1", "submit", 5, "Prova");
    Equal(42_750, room.View("tv", 6).RemainingMs);
    Equal(25_000, room.View("tv", 6).ResponseRemainingMs);
    True(!Engine.ConfirmMusic(match, start, room.At(5)));
    True(Engine.ConfirmMusic(match, match.Window, room.At(6)));
    Equal(24_000, room.View("tv", 7).ResponseRemainingMs);
    room.Send("p1", "submit", 7, "Arcobaleno");
    Equal("feedback", match.Phase);
    True(room.View("p0", 7).AnswerMatches is null);
    True(!JsonSerializer.Serialize(room.View("tv", 7)).Contains("Arcobaleno"));
    room.Illegal("p0", "propose", 7, "correct");
    Equal(-1, room.Score(1));
    Equal("", room.View("tv", 8).Card!.Answer);
    room.Illegal("p1", "resume", 8);
    True(!Engine.Tick(match, room.At(8.499)));
    True(Engine.Tick(match, room.At(8.5)));
    Equal("musicResume", match.Phase);
    room.Illegal("p0", "buzz", 11);
    Equal(42_750, room.View("tv", 12).RemainingMs);
    True(Engine.ConfirmMusic(match, match.Window, room.At(12)));
    room.Illegal("p1", "buzz", 13);
    room.Send("p0", "buzz", 13);
    True(Engine.ConfirmMusic(match, match.Window, room.At(14)));
    room.Send("p0", "submit", 15, "La cartolina");
    Equal(true, room.View("p1", 15).AnswerMatches);
    room.Illegal("p1", "propose", 15, "correct");
    Equal(3, room.Score(0));
    Equal("roundEnd", match.Phase);
    Equal("Cartolina segreta", room.View("tv", 16).Card!.Answer);
    Equal("Arcobaleno", room.View("tv", 16).Card!.Explanation);
    True(!Engine.HoldMusic(match, match.Window, room.At(17)));
    room.Start("quiz", at: 18);
    Equal("playing", match.Phase);
    True(!Engine.ConfirmMusic(match, match.Window, room.At(19)));
}

static void MusicReplacement()
{
    var room=new TestRoom();
    var requested=Track();
    requested.ArchiveSongId="original";
    requested.SongFacts=["Curiosità della prima canzone"];
    room.Start("music",0,card:requested);
    var window=room.Match.Window;
    const string title="La stella rossa", artist="Le rose";
    bool Confirm(string? song,string? singer)=>Engine.ConfirmMusic(room.Match,window,room.At(1),song,singer);
    True(!Confirm(null,artist) && !Confirm("https://example.test",artist) && !Confirm(title,"\n"));
    True(!Engine.ConfirmMusic(room.Match,"stale",room.At(1),title,artist));
    True(Confirm(title,artist));
    room.SaveAndLoad();
    Equal("Cartolina segreta",requested.Answer);
    Equal(requested.Id,room.Match.Card!.Id);
    True(room.Match.Card.Variants.Count==0 && room.Match.Card.ArchiveSongId==null && room.Match.Card.SongFacts==null);
    True(!Engine.CardAvailable(room.Match,new Card {Game="songClues",Id="alt",Answer=title,Explanation=artist}));
    foreach(var actor in new[]{"owner","p0","p1","tv"})
    {
        var view=room.View(actor,1);
        Equal(actor=="owner",view.MusicSubstituted);
        var json=JsonSerializer.Serialize(view);
        True(!json.Contains(title) && !json.Contains(artist) && !json.Contains("Cartolina"));
    }
    room.Send("p1","buzz",2);
    True(!Engine.ConfirmMusic(room.Match,room.Match.Window,room.At(3),"Cambiato",artist));
    True(Engine.ConfirmMusic(room.Match,room.Match.Window,room.At(3)));
    room.Send("p1","submit",4,requested.Variants[0]);
    Equal("feedback",room.Match.Phase);
    True(Engine.Tick(room.Match,room.At(6)));
    True(!Engine.ConfirmMusic(room.Match,room.Match.Window,room.At(6),"Cambiato",artist));
    True(Engine.ConfirmMusic(room.Match,room.Match.Window,room.At(6)));
    room.Send("p0","buzz",7);
    True(Engine.ConfirmMusic(room.Match,room.Match.Window,room.At(8)));
    room.Send("p0","submit",9,title);
    var closed=room.View("tv",9);
    True(closed.MusicSubstituted && closed.Card!.SongFacts==null && room.Match.CardSamples.Count==0);
    Equal(title,closed.Card!.Answer);
    Equal(artist,closed.Card.Explanation);
    Equal("correct",closed.RoundOutcome);

    var unknown=new TestRoom();
    unknown.Start("music",0,card:Track());
    True(Engine.ConfirmMusic(unknown.Match,unknown.Match.Window,unknown.At(1),title));
    Equal("",unknown.Match.Card!.Explanation);
}

static void MusicSkip()
{
    var room=new TestRoom();
    room.Apply("owner",new Move { Type="start",Game="music",ScoreTarget=20 },0,Track());
    var stale=room.Match.Window;
    room.Illegal("p1","skipSong",1);
    room.Illegal("visitor","skipSong",1);
    room.Send("p0","skipSong",1);
    room.SaveAndLoad();
    Equal("roundEnd",room.Match.Phase);
    Equal("songSkipped",room.Match.RoundOutcome);
    Equal(0,room.Match.Turn);
    Equal(0,room.Score(0));
    True(room.View("tv",1).Card==null && room.View("owner",1).Actions.Contains("repeat"));
    True(!Engine.CardAvailable(room.Match,Track()));
    True(!Engine.ConfirmMusic(room.Match,stale,room.At(1),"Altro brano","Alexa"));
    room.Illegal("owner","skipSong",2);
    var next=Track();
    next.Id="track-next";
    next.Answer="Brano successivo";
    room.Apply("owner",new Move {Type="repeat"},2,next);
    Equal(20,room.Match.ScoreTarget);
    Equal(room.Team(0),room.Match.CurrentTeamId);
    True(!Engine.ConfirmMusic(room.Match,stale,room.At(3)));
    True(Engine.HoldMusic(room.Match,room.Match.Window,room.At(3)));
    True(room.View("p0",3).Actions.Contains("skipSong"));
    room.Send("owner","skipSong",4);
    room.Start("quiz",5);
    Equal(room.Team(0),room.Match.CurrentTeamId);
    Equal(1,room.Match.Turn);
    Equal(20,room.Match.ScoreTarget);

    foreach(var target in new[]{0,20})
    {
        var board=new TestRoom();
        board.Apply("owner",new Move {Type="board",Rounds=1,ScoreTarget=target,
            Board=new(new() {["music"]=1},Countdown:1)},0);
        var plan=board.Match.Board!.Schedule.ToArray();
        Engine.PrepareTurn(board.Match,board.At(0));
        board.Send("p0","confirmReady",1);
        board.Send("p1","confirmReady",1);
        Engine.Launch(board.Match,Track(),board.At(2));
        board.Send("owner","skipSong",3);
        Equal("preparing",board.Match.Phase);
        Equal(0,board.Match.Board.History.Count);
        True(plan.SequenceEqual(board.Match.Board.Schedule));
        Engine.PrepareTurn(board.Match,board.At(4));
        board.Send("p0","confirmReady",5);
        board.Send("p1","confirmReady",5);
        Engine.Launch(board.Match,next,board.At(6));
        Equal(1,board.Match.Board.History.Count);
        Equal(board.Team(0),board.Match.CurrentTeamId);
        True(Engine.ConfirmMusic(board.Match,board.Match.Window,board.At(7)));
        board.Illegal("owner","skipSong",8);
        board.Illegal("p0","skipSong",8);
        board.Send("p0","buzz",9);
        True(Engine.ConfirmMusic(board.Match,board.Match.Window,board.At(10)));
        board.Send("p0","submit",11,next.Answer);
        var score=board.Score(0);
        True(score>0);
        Engine.DeferTurn(board.Match,board.At(12));
        board.Illegal("p0","continueManual",12);
        board.Send("owner","continueManual",12);
        board.SaveAndLoad();
        True(board.Match.Board==null && board.View("owner",12).PreviousBoardTurns?.Count==1);
        True(board.View("tv",12).Card==null);
        board.Start("quiz",13);
        Equal(board.Team(1),board.Match.CurrentTeamId);
        Equal(score,board.Score(0));
        Equal(target,board.Match.ScoreTarget);
    }
}

static void MusicHolds()
{
    var room = new TestRoom();
    room.Start("music", at: 0, seconds: 30, responseSeconds: 12, card: Track());
    var stale = room.Match.Window;
    True(Engine.HoldMusic(room.Match, stale, room.At(1)));
    room.SaveAndLoad();
    Equal("suspended", room.Match.Phase);
    True(!Engine.ConfirmMusic(room.Match, stale, room.At(10)));
    room.Send("owner", "restore", 20);
    Equal("musicStart", room.Match.Phase);
    True(!Engine.ConfirmMusic(room.Match, stale, room.At(21)));
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(22)));
    room.Send("p1", "pause", 23);
    Equal("musicPause", room.Match.Phase);
    room.Illegal("p0", "no", 23);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(24)));
    Equal("pauseVote", room.Match.Phase);
    room.Send("p0", "no", 25);
    Equal(-1, room.Score(1));
    Equal("musicResume", room.Match.Phase);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(26)));
    room.Send("p0", "pause", 27);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(28)));
    room.Send("p1", "yes", 29);
    room.Send("p1", "resume", 30);
    Equal("paused", room.Match.Phase);
    room.Send("p0", "resume", 31);
    Equal("musicResume", room.Match.Phase);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(33)));
    room.Send("owner", "suspend", 34);
    room.SaveAndLoad();
    Equal(27_000, room.View("tv", 45).RemainingMs);
    room.Send("owner", "restore", 50);
    Equal("musicResume", room.Match.Phase);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(51)));
    room.Send("p0", "buzz", 52);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(53)));
    True(Engine.HoldMusic(room.Match, room.Match.Window, room.At(54)));
    room.Send("owner", "restore", 90);
    Equal("musicPause", room.Match.Phase);
    Equal(11_000, room.View("tv", 91).ResponseRemainingMs);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(91)));
    True(Engine.Tick(room.Match, room.At(102)));
    Equal("feedback", room.Match.Phase);
    True(room.Match.TimedOut);
    room.Illegal("p1", "propose", 103, "correct");
    Equal(-1, room.Score(0));
    True(Engine.Tick(room.Match, room.At(103.5)));
    Equal("musicResume", room.Match.Phase);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(105)));
    Equal("playing", room.Match.Phase);
    Equal(26_000, room.View("tv", 105).RemainingMs);
}

static void MusicDeadlines()
{
    var room = new TestRoom();
    room.Start("music", at: 0, seconds: 4, card: Track());
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(2)));
    room.Illegal("p0", "buzz", 6);
    True(Engine.Tick(room.Match, room.At(6)));
    Equal("timeout", room.Match.RoundOutcome);
    room.Start("music", at: 7, card: new Card { Game = "music", Id = "opaque", Answer = "Sole", Explanation = "Mare" });
    Equal("musicStart", room.Match.Phase);
    True(Engine.ConfirmMusic(room.Match, room.Match.Window, room.At(8)));
    room.Send("p1", "pause", 9);
    var pending = room.Match.Window;
    True(Engine.HoldMusic(room.Match, pending, room.At(11)));
    True(!Engine.HoldMusic(room.Match, pending, room.At(12)));
    room.Send("p0", "cancel", 13);
    room.Illegal("owner", "restore", 13);
    room.Send("p1", "yes", 14);
    Equal("cancelled", room.Match.RoundOutcome);
    Equal(0, room.Match.Moves.Count);
    Equal("", room.View("tv", 15).Card!.Answer);
    True(!Engine.ConfirmMusic(room.Match, pending, room.At(15)));
}

static void ExplicitSources()
{
    var room=new TestRoom();
    room.Send("owner","turnMode",0,"auto");
    room.Join("mate",0);
    foreach(var game in new[]{"quiz","words","draw","lips","discover","guillotine","person","mime","order","sketch","morph","music"})
    {
        MustReject(()=>Engine.Apply(room.Match,"owner","owner",new Move { Type="start", Game=game },room.At(0)),
            "Il mazzo di questo gioco è esaurito");
        Equal("lobby",room.Match.Phase);
        Equal(0,room.Match.UsedCardIds.Count);
    }
    room.Start("words",0);
    room.Send("mate", "beginTeam", 0);
    Engine.Apply(room.Match,"mate","mate",new Move { Type="pass",Window=room.Match.Window },room.At(1));
    Equal("deckExhausted",room.Match.RoundOutcome);
    Equal(1,room.Match.UsedCardIds.Count);

    foreach (var correct in new[] { true, false })
    {
        var final = new TestRoom();
        final.Start("words", 0);
        final.Send("p0", "beginTeam", 0);
        final.Send(correct ? "p0" : "p1", "propose", 1, correct ? "correct" : "wrong");
        // A saved game from before the removal must keep the current card, never revive the starter deck.
        var snapshot = JsonSerializer.SerializeToNode(final.Match)!;
        snapshot["ExternalWordDeck"] = false;
        var match = snapshot.Deserialize<Match>()!;
        var actor = correct ? "p1" : "p0";
        Engine.Apply(match, actor, actor, new Move { Type="accept", Window=match.Window }, final.At(2));
        Equal("deckExhausted",match.RoundOutcome);
        Equal("Soffitta",match.Card!.Answer);
        Equal(1,match.UsedCardIds.Count);
        Equal(1,match.Moves.Count);
    }
}

static void DuplicateAndEmptyMatch()
{
    var room = new TestRoom();
    var imported = new Card
    {
        Game = "words", Id = "importata", Answer = "Sòffitta",
        Forbidden = ["Studio", "Finestra", "Magazzino", "Legna", "Sopra"],
    };
    room.Start("words", at: 0, card: imported);
    room.Send("p0", "beginTeam", 0);
    room.SaveAndLoad();
    True(!Engine.CardAvailable(room.Match, new Card { Game = "words", Id = "altro-id", Answer = " SOFFITTA. " }));
    room.Send("p0", "pass", 2);
    Equal("Lanterna", room.View("p0", 2).Card!.Answer);

    var abandoned = new TestRoom();
    abandoned.Send("owner", "finish", 0);
    Equal("finished", abandoned.Match.Phase);
    Equal(0, abandoned.View("tv", 0).Winners.Count);
}

static void PartyRounds()
{
    var guillotine = new TestRoom();
    guillotine.Start("guillotine", 0);
    var first = guillotine.View("tv", 0);
    Equal(5, first.Card!.Items.Count);
    Equal("", first.Card.Answer);
    Equal("", first.Card.Explanation);
    Equal(0, first.Actions.Count);
    guillotine.Send("p0", "buzz", 2);
    guillotine.Send("p0", "submit", 3, value: "Bianco");
    Equal("correct", guillotine.Match.RoundOutcome);
    Equal(3, guillotine.Score(0));
    Equal("Bianco", guillotine.View("tv", 5).Card!.Answer);

    var person = new TestRoom();
    person.Start("person", 0, seconds: 50);
    Equal(1, person.View("tv", 0).Card!.Items.Count);
    Equal(3, person.View("tv", 20).Card!.Items.Count);
    person.Send("p0", "buzz", 20);
    Equal(3, person.View("tv", 27).Card!.Items.Count);
    Equal("", person.View("p0", 27).Card!.Answer);
    person.Send("p0", "submit", 28, value: "Leonardo");
    Equal("correct", person.Match.RoundOutcome);
    Equal(3, person.Score(0));
    Equal(5, person.View("tv", 30).Card!.Items.Count);

    var mime = new TestRoom();
    mime.Send("owner","turnMode",0,"auto");
    MustReject(() => mime.Start("mime", 0));
    mime.Join("performer", 0);
    mime.Start("mime", 0);
    mime.Send("performer", "beginTeam", 0);
    True(mime.View("performer", 0).Card!.Answer.Length > 0);
    foreach (var actor in new[] {"p0","p1","owner","tv"})
    {
        Equal("", mime.View(actor, 0).Card!.Answer);
        Equal("", mime.View(actor, 0).Card!.Prompt);
    }
    mime.Illegal("performer", "submit", 1, value: "Aprire un ombrello");
    mime.Illegal("p0", "submit", 2, value: "Aprire un ombrello");
    mime.Send("performer", "answered", 2);
    mime.Send("p1", "accept", 4);
    Equal(3, mime.Score(0));
}

static void ManualStart()
{
    var abandoned=new TestRoom();
    abandoned.Apply("owner",new Move { Type="start",Game="quiz",StartCountdown=3 },0);
    abandoned.Send("owner","finish",1);
    True(abandoned.View("tv",1).Card==null);
    True(abandoned.View("p0",1).Card==null);

    var room=new TestRoom();
    room.Apply("owner",new Move { Type="start",Game="quiz",StartCountdown=3,ScoreTarget=3 },0);
    Equal("manualReady",room.Match.Phase);
    room.Illegal("p1","confirmReady",1);
    room.Illegal("p0","buzz",1);
    room.Send("p0","confirmReady",1);
    room.SaveAndLoad();
    Equal("manualCountdown",room.Match.Phase);
    Equal(2000,room.View("tv",2).CountdownMs);
    foreach(var actor in new[]{"owner","p0","p1","tv"})
        True(room.View(actor,3).Card==null);
    True(Engine.Tick(room.Match,room.At(4)));
    Equal("playing",room.Match.Phase);
    room.Send("p0","buzz",5);
    room.Send("p0","submit",6,"Sei");
    Equal("finished",room.Match.Phase);
    Equal(6000,room.View("tv",6).RevealMs);
    room.SaveAndLoad();
    Equal(2000,room.View("p1",10).RevealMs);
    Equal(0,room.View("tv",12).RevealMs);

    var song=new TestRoom();
    song.Apply("owner",new Move { Type="start",Game="music",StartCountdown=3 },0,Track());
    True(song.Match.MusicPendingSince==null);
    song.Send("p0","confirmReady",25);
    True(song.Match.MusicPendingSince==null);
    True(Engine.Tick(song.Match,song.At(28)));
    Equal("musicStart",song.Match.Phase);
    Equal(song.At(28),song.Match.MusicPendingSince);
    True(song.Match.ClockStartedAt==null);
}

static void SingleStart()
{
    var room=new TestRoom();
    room.Join("mate",0);
    room.Join("other",1);
    room.Send("owner","turnMode",0,"auto");
    room.Apply("owner",new Move {Type="board",Rounds=1,StartCountdown=2,
        Board=new(new() {["draw"]=1},Countdown:2,Confirmation:"auto"),
        Trials=new() {["draw"]=new(60,10,3,Paper:"paper")} },0);
    Engine.PrepareTurn(room.Match,room.At(0));
    Equal("boardReady",room.Match.Phase);
    if(room.Match.ExecutorId!="mate") room.Send("p0","changeExecutor",0,member:"mate");
    Equal("mate",room.View("tv",0).ControllerId);
    room.Illegal("p0","confirmReady",1);
    room.Illegal("p0","beginTeam",1,"paper");
    room.Send("mate","beginTeam",1,"paper");
    Equal("countdown",room.Match.Phase);
    room.SaveAndLoad();
    True(room.View("mate",2).Card==null);
    Engine.Launch(room.Match,new Card {Id="drawing",Game="draw",Answer="Un cactus"},room.At(3));
    Equal("playing",room.Match.Phase);
    Equal("Un cactus",room.View("mate",3).Card?.Answer);
    foreach(var actor in new[]{"owner","p0","p1","tv"})
        True(string.IsNullOrEmpty(room.View(actor,3).Card?.Answer));
}

static void ScoreTarget()
{
    var invalid = new TestRoom();
    MustReject(() => invalid.Apply("owner",new Move {Type="start",Game="quiz",ScoreTarget=-1},0));
    MustReject(() => invalid.Apply("owner",new Move {Type="board",Board=new(new() {["quiz"]=1}),ScoreTarget=-1},0));

    foreach (var vote in new[] { "yes", "no", "penalty" })
    {
        var room = new TestRoom();
        room.Send("owner","turnMode",0,"team");
        room.Apply("owner",new Move {Type="start",Game="words",ScoreTarget=1},0);
        room.Send("p0","beginTeam",0);
        room.Send("p0","propose",1,"correct");
        room.Send("p1","accept",2);
        Equal(1,room.Score(0));
        Equal("playing",room.Match.Phase);
        Equal("Lanterna",room.View("p0",2).Card!.Answer);
        Equal(0,room.View("tv",2).Winners.Count);
        if (vote=="penalty")
        {
            room.Send("p1","propose",3,"wrong");
            room.Send("p0","accept",4);
        }
        else room.Send("p1","cancel",3);
        room.SaveAndLoad();
        True(Engine.Tick(room.Match,room.At(70)));
        Equal("roundEnd",room.Match.Phase);
        if (vote!="penalty") room.Send("p0",vote,71);
        if (vote=="no")
        {
            Equal("finished",room.Match.Phase);
            Equal(room.Team(0),room.View("tv",71).Winners.Single());
            continue;
        }
        Equal(0,room.Score(0));
        MustReject(() => room.Apply("owner",new Move {Type="start",Game="quiz",ScoreTarget=9},72));
        room.Start("quiz",72);
        Equal(1,room.View("tv",72).ScoreTarget);
        room.Send("p1","buzz",73);
        room.Send("p1","submit",74,"Sei");
        Equal("finished",room.Match.Phase);
        Equal(room.Team(1),room.View("tv",74).Winners.Single());
    }

    var tied = new TestRoom();
    tied.Apply("owner",new Move {Type="start",Game="order",ScoreTarget=2},0);
    var answer=string.Join(",",tied.Match.Card!.Items.Select(item=>tied.Match.OrderOptions.IndexOf(item)+1));
    tied.Send("p0","submit",1,answer);
    Equal("playing",tied.Match.Phase);
    tied.Send("p1","submit",2,answer);
    Equal("finished",tied.Match.Phase);
    Equal(2,tied.View("tv",2).Winners.Count);
}

static void ScoreTargetBoard()
{
    var room=new TestRoom();
    room.Apply("owner",new Move {Type="board",ScoreTarget=20,Board=new(new() {["quiz"]=1})},0);
    for(int turn=0;turn<8;turn++)
    {
        int now=turn*20+1;
        Equal(turn+1,room.Match.Board!.Schedule.Count);
        Engine.PrepareTurn(room.Match,room.At(now));
        room.Send("p0","confirmReady",now);
        room.Send("p1","confirmReady",now);
        room.SaveAndLoad();
        Engine.Launch(room.Match,new Card {Id="id-"+turn,Game="quiz",Prompt=$"Domanda numero {turn}",Answer="Sei"},room.At(now+3));
        Equal(20,room.View("tv",now+3).ScoreTarget);
        Equal(room.Team(turn%2),room.Match.CurrentTeamId);
        room.Send("p0","buzz",now+4);
        room.Send("p0","submit",now+5,"Sei");
        Equal(turn==7 ? "finished" : "roundEnd",room.Match.Phase);
        if(turn==2) room.Send("owner","repeat",now+6);
    }
    Equal(20,room.Score(0));
    Equal(room.Team(0),room.View("tv",150).Winners.Single());
}

static void SimultaneousOrder()
{
    var room = new TestRoom(teams: 3);
    room.Join("mate", 0);
    room.Start("order", 0, seconds: 30);
    var card = room.Match.Card!;
    var options = room.Match.OrderOptions;
    True(!options.SequenceEqual(card.Items));
    var answer = string.Join(",", card.Items.Select(item => options.IndexOf(item) + 1));
    var wrong = string.Join(",", answer.Split(',').Reverse());
    foreach (var actor in new[] {"p0","p1","p2"})
    {
        var view = room.View(actor, 0);
        True(view.Simultaneous && view.Actions.Contains("submit") && !view.Actions.Contains("buzz"));
        Equal("", view.Card!.Answer);
        True(view.Card.Items.SequenceEqual(options));
    }
    room.Illegal("mate", "submit", 1, value: answer);
    room.Illegal("p0", "submit", 1, value: "1,1,1,1");
    MustReject(() => room.Apply("p0", new Move { Type = "submit", Value = answer, Window = "old-window" }, 1));
    Equal(0, room.View("tv", 1).SubmittedCount);
    room.Send("p0", "submit", 2, value: answer);
    room.Illegal("p0", "submit", 3, value: wrong);
    True(room.View("p0", 3).HasSubmitted);
    True(!room.View("p1", 3).HasSubmitted);
    Equal(1, room.View("tv", 3).SubmittedCount);
    Equal(0, room.View("tv", 3).SimultaneousResults.Count);
    Equal(0, room.Score(0));
    room.Send("owner", "suspend", 3);
    room.SaveAndLoad();
    room.Send("owner", "restore", 10);
    Equal(1, room.View("tv", 10).SubmittedCount);
    room.Send("p1", "submit", 11, value: wrong);
    Equal(0, room.Score(0));
    True(Engine.Tick(room.Match, room.At(50)));
    Equal(3, room.Score(0));
    Equal(0, room.Score(1));
    var results = room.View("tv", 50).SimultaneousResults;
    True(results.Single(r => r.TeamId == room.Team(0)).Correct);
    True(!results.Single(r => r.TeamId == room.Team(2)).Submitted);
    Equal(card.Answer, room.View("tv", 50).Card!.Answer);
    True(!Engine.Tick(room.Match, room.At(51)));
    Equal(3, room.Score(0));

    var all = new TestRoom();
    all.Start("order", 0);
    var correct = string.Join(",", all.Match.Card!.Items.Select(item => all.Match.OrderOptions.IndexOf(item) + 1));
    all.Send("p0", "submit", 1, value: correct);
    all.Send("p1", "submit", 2, value: correct);
    Equal("roundEnd", all.Match.Phase);
    Equal(3, all.Score(0)); Equal(3, all.Score(1));
    all.Apply("owner", new Move { Type="repeat" }, 3, new Card
    {
        Id="secondo-ordine", Game="order", Prompt="Ordina i numeri.", Items=["Cinque","Sei","Sette","Otto"],
        Answer="Cinque → Sei → Sette → Otto", Explanation="In ordine crescente."
    });
    Equal(2, all.Match.Turn);
    Equal(all.Team(1), all.Match.CurrentTeamId);
    Equal(0, all.View("tv", 3).SubmittedCount);
    Equal(3, all.Score(0)); Equal(3, all.Score(1));
}

static void True(bool value)
{
    if (!value)
    {
        throw new Exception("Attesa una condizione vera.");
    }
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new Exception($"Atteso {expected}, ottenuto {actual}.");
    }
}

sealed class TestRoom
{
    private static readonly DateTimeOffset Origin = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    public TestRoom(int teams = 2, bool connected = true)
    {
        Match = Engine.Create("stanza", "Partita di verifica", "owner");
        for (var index = 0; index < teams; index++)
        {
            Send("owner", "team", 0, value: $"Squadra {index}");
            if (connected) Join($"p{index}", index);
        }
    }

    public Match Match { get; private set; }
    public string Team(int index) => Match.Teams[index].Id;
    public int Score(int index) => Match.Teams[index].Score;
    public DateTimeOffset At(double seconds) => Origin.AddTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
    public RoomView View(string actor, double at) => Engine.View(Match, actor, At(at));
    public void SaveAndLoad() => Match = JsonSerializer.Deserialize<Match>(JsonSerializer.Serialize(Match))!;
    public void Join(string actor, int index) => Apply(actor, new Move { Type = "join", TeamId = Team(index) }, 0);

    public void Start(string game, double at, int rounds = 0, bool skip = false, int seconds = 0,
        int responseSeconds = 0, string executor = "", int? passes = null, Card? card = null) => Apply("owner", new Move
        {
            Type = "start", Game = game, Rounds = rounds, Skip = skip, Seconds = seconds,
            ResponseSeconds = responseSeconds, MemberId = executor, Passes = passes,
        }, at, card);

    public void Send(string actor, string operation, double at, string value = "", string member = "") =>
        Apply(actor, new Move { Type = operation, Value = value, MemberId = member, Window = Match.Window }, at);

    public string AddOffline(int team, string name)
    {
        Apply("owner", new Move { Type = "addPlayer", TeamId = Team(team), Value = name }, 0);
        return Match.Members.Single(m => m.Offline && m.Name == name.Trim()).Id;
    }

    public void ForTeam(int team, string operation, double at, string value = "", string actor = "owner") =>
        Apply(actor, new Move { Type = operation, TeamId = Team(team), Value = value, Window = Match.Window }, at);

    public bool CanForTeam(int team, string operation, double at) =>
        View("owner", at).TeamActions.TryGetValue(Team(team), out var actions) && actions.Contains(operation);

    // Explicit, test-only cards stand in for the deck selected by the organizer.
    private Card Fixture(string game)
    {
        int index=Match.UsedCardIds.Count;
        var id=$"fixture-{index}";
        return game switch
        {
            "words" => new() { Id=id, Game=game, Answer=index switch { 0=>"Soffitta",1=>"Lanterna",_=>$"Parola {index}" },
                Forbidden=["Casa","Scala","Luce","Tetto","Polvere"] },
            "quiz" => new() { Id=id, Game=game, Prompt=$"Verifica {index}. Quanto fa 3 + 3?", Answer="Sei", Variants=["6"] },
            "draw" => new() { Id=id, Game=game, Answer="Un annaffiatoio che dà acqua a un cactus" },
            "discover" => new() { Id=id, Game=game, Prompt="Una ricerca su due ruote", Answer="Dov’è la mia bici?" },
            "lips" => new() { Id=id, Game=game, Answer="Buona mattina" },
            "guillotine" => new() { Id=id, Game=game, Prompt=PartyGameRules.GuillotinePrompt, Answer="Bianco",
                Items=["Neve","Vino","Bandiera","Capelli","Foglio"], Explanation="Il colore in comune." },
            "person" => new() { Id=id, Game=game, Prompt=PartyGameRules.PersonPrompt, Answer="Leonardo",
                Items=["Nacqui in Toscana","Studiai anatomia","Progettai macchine","Fui pittore","Dipinsi la Gioconda"],
                Explanation="Un artista e inventore." },
            "mime" => new() { Id=id, Game=game, Prompt="Aprire un ombrello", Answer="Aprire un ombrello" },
            "order" => new() { Id=id, Game=game, Prompt="Ordina i numeri in senso crescente.",
                Items=["Uno","Due","Tre","Quattro"], Answer="Uno → Due → Tre → Quattro", Explanation="Da uno a quattro." },
            _ => throw new Exception($"Manca la carta di prova per {game}")
        };
    }

    public void Apply(string actor, Move move, double at, Card? card = null)
    {
        if(move.Type=="start") card??=Fixture(move.Game);
        if(Match.Game=="words" && move.Type is "pass" or "accept") card??=Fixture("words");
        Engine.Apply(Match,actor,actor,move,At(at),card);
    }

    public void Illegal(string actor, string operation, double at, string value = "", string member = "")
    {
        try
        {
            var candidate = JsonSerializer.Deserialize<Match>(JsonSerializer.Serialize(Match))!;
            Engine.Apply(candidate, actor, actor, new Move { Type = operation, Value = value, MemberId = member, Window = Match.Window }, At(at));
        }
        catch (InvalidOperationException)
        {
            return;
        }

        throw new Exception($"L'azione {operation} di {actor} avrebbe dovuto essere rifiutata.");
    }
}
