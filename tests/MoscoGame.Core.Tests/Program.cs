using System.Text.Json;
using MoscoGame.Core;

var tests = new (string Name, Action Run)[]
{
    ("Annullamento in corso alla scadenza finale", PendingCancellation),
    ("La visibilità del testo non svela il soggetto", SecretPrompt),
    ("Quiz, accordo bilaterale e rotazione", QuizAndRotation),
    ("Ripresa unanime e salto di una finestra", ProgressiveWindows),
    ("Pausa respinta e sospensione persistente", RejectedPauseAndSuspension),
    ("Pausa a maggioranza stretta con quattro squadre", ApprovedPause),
    ("Annullamento unanime e compensazione dei punti", UnanimousCancellation),
    ("Parole vietate, passaggio e profilo versionato", WordVisibility),
    ("Disegno, autorizzazioni e salvataggio", Drawing),
    ("Morphing, fotogrammi e orologi indipendenti", Morphing),
    ("Contenuto non ripetuto e chiusura prima dell'avvio", CatalogAndEmptyMatch),
};

foreach (var test in tests)
{
    test.Run();
    Console.WriteLine($"OK {test.Name}");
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
    room.Send("p1", "propose", 2, value: "wrong");
    room.Send("mate", "reject", 2);
    room.Illegal("mate", "accept", 2);
    room.Illegal("p2", "propose", 2, value: "correct");
    room.Send("p1", "propose", 3, value: "correct");
    Equal(2, room.View("tv", 3).Proposal!.Version);
    Equal(0, room.Score(0));
    room.Illegal("p2", "accept", 3);
    room.Send("mate", "accept", 4);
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
    room.Send("p0", "propose", 2, value: "wrong");
    room.Send("p1", "accept", 2);
    Equal(-1, room.Score(1));
    Equal("ready", room.Match.Phase);
    room.Send("p0", "resume", 3);
    room.Illegal("p0", "resume", 3);
    room.Illegal("p0", "buzz", 4);
    room.Send("p1", "resume", 5);
    Equal(2, room.Match.WindowNumber);
    True(firstWindow != room.Match.Window);
    Equal(16_000, room.View("tv", 5).RemainingMs);
    Equal(room.Team(0), room.View("tv", 5).EligibleTeamIds.Single());
    room.Illegal("p1", "buzz", 5);
    room.Send("p0", "buzz", 6);
    room.Send("p0", "submit", 7);
    room.Send("p1", "propose", 7, value: "wrong");
    room.Send("p0", "accept", 7);
    room.Send("p1", "resume", 8);
    room.Send("p0", "resume", 8);
    Equal(3, room.Match.WindowNumber);
    Equal(room.Team(1), room.View("tv", 8).EligibleTeamIds.Single());
    room.Send("p1", "buzz", 9);
    room.Send("p1", "submit", 10, value: "6");
    room.Send("p0", "propose", 10, value: "correct");
    room.Send("p1", "accept", 10);
    Equal(1, room.Score(1));
    Equal(-1, room.Score(0));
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
    Equal("verdict", room.Match.Phase);
    True(room.View("tv", 105.125).TimedOut);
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
    room.Send("p1", "submit", 5);
    room.Send("p2", "propose", 5, value: "correct");
    room.Send("p1", "accept", 6);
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

static void SecretPrompt()
{
    var room = new TestRoom();
    room.Apply("owner",new Move { Type="visibility",Game="draw",
        Rules=[new VisibilityRule { Content="prompt",Phase="playing",Audience="all" }] },0);
    room.Start("draw",at:1,card:new Card { Game="draw",Id="x",Prompt="Cavallo",Answer="Cavallo" });
    Equal("",room.View("tv",2).Card!.Prompt);
    Equal("Cavallo",room.View("p0",2).Card!.Answer);
}

static void WordVisibility()
{
    var room = new TestRoom(teams: 3);
    room.Join("mate", 0);
    room.Join("opponent", 2);
    room.Start("words", at: 0, executor: "mate", passes: 1);
    Equal("Soffitta", room.View("mate", 0).Card!.Answer);
    Equal("", room.View("p0", 0).Card!.Answer);
    Equal(5, room.View("p1", 0).Card!.Forbidden.Count);
    Equal(5, room.View("opponent", 0).Card!.Forbidden.Count);
    Equal(0, room.View("tv", 0).Card!.Forbidden.Count);
    var edit = new Move
    {
        Type = "visibility", Game = "words", Rules =
        [
            new VisibilityRule { Content = "answer", Phase = "playing", Audience = "turn" },
            new VisibilityRule { Content = "answer", Phase = "closed", Audience = "all" },
        ],
    };
    room.Apply("owner", edit, 1);
    Equal("", room.View("p0", 1).Card!.Answer);
    Equal(1, room.View("p0", 1).VisibilityVersion);
    room.Send("p1", "propose", 2, value: "correct");
    room.Send("p0", "accept", 2);
    Equal(1, room.Score(0));
    Equal("Soffitta", room.View("tv", 2).LastCard!.Answer);
    Equal("Lanterna", room.View("mate", 2).Card!.Answer);
    room.Send("mate", "pass", 3);
    Equal(0, room.View("mate", 3).RemainingPasses);
    room.Illegal("mate", "pass", 3);
    Equal("Lanterna", room.View("tv", 3).LastCard!.Answer);
    Equal("Bussola", room.View("mate", 3).Card!.Answer);
    True(Engine.Tick(room.Match, room.At(60)));
    room.Start("words", at: 61);
    Equal(2, room.View("p1", 61).VisibilityVersion);
    Equal("Ombrellone", room.View("p1", 61).Card!.Answer);
    Equal("", room.View("p0", 61).Card!.Answer);
}

static void Drawing()
{
    var room = new TestRoom();
    room.Join("drawer", 0);
    room.Start("draw", at: 0, executor: "drawer");
    Equal("", room.View("tv", 0).Card!.Answer);
    True(room.View("drawer", 0).Card!.Answer.Contains("cactus", StringComparison.OrdinalIgnoreCase));
    room.Illegal("p0", "stroke", 1, value: "[[0.2,0.3]]");
    room.Illegal("drawer", "stroke", 1, value: "[[1.5,0.3]]");
    room.Send("drawer", "stroke", 1, value: "[[0.2,0.3],[0.8,0.7]]");
    room.Send("drawer", "stroke", 2, value: "[[0.4,0.5]]");
    room.Send("drawer", "undo", 2);
    room.Send("owner", "suspend", 3);
    room.SaveAndLoad();
    Equal(1, room.View("tv", 100).Strokes.Count);
    Equal(0.7, room.View("tv", 100).Strokes.Single()[1][1]);
    room.Send("owner", "restore", 101);
    room.Send("p1", "propose", 102, value: "correct");
    room.Send("p0", "accept", 102);
    Equal(3, room.Score(0));
    True(room.View("tv", 102).Card!.Answer.Contains("cactus", StringComparison.OrdinalIgnoreCase));
}

static void Morphing()
{
    var room = new TestRoom();
    const string firstFrame = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGMQDC0HAAFYAN5yXxWBAAAAAElFTkSuQmCC";
    const string futureFrame = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGPoWPUfAAPvAjIIJqgkAAAAAElFTkSuQmCC";
    var frames = Enumerable.Repeat(firstFrame, 10).ToList();
    frames[3] = futureFrame;
    room.Start("morph", at: 0, seconds: 10, responseSeconds: 4, card: new Card
    {
        Id = "morph-1", Game = "morph", Prompt = "Chi apparirà?", Answer = "Elia", Frames = frames,
    });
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
    room.Send("p0", "propose", 54, value: "wrong");
    room.Send("p1", "accept", 55);
    room.Send("p0", "resume", 56);
    room.Send("p1", "resume", 57);
    Equal(2, room.View("tv", 57.54).Card!.FrameIndex);
    Equal(3, room.View("tv", 57.55).Card!.FrameIndex);
    Equal(futureFrame, room.View("tv", 57.55).Card!.Frame);
    Equal(7_000, room.View("tv", 57.55).RemainingMs);
    True(Engine.Tick(room.Match, room.At(64.55)));
    Equal("Elia", room.View("tv", 64.55).Card!.Answer);
}

static void CatalogAndEmptyMatch()
{
    var room = new TestRoom();
    var imported = new Card
    {
        Game = "words", Id = "importata", Answer = "Sòffitta",
        Forbidden = ["Studio", "Finestra", "Magazzino", "Legna", "Sopra"],
    };
    room.Start("words", at: 0, card: imported);
    room.SaveAndLoad();
    True(!Engine.CardAvailable(room.Match, new Card { Game = "words", Id = "altro-id", Answer = " SOFFITTA. " }));
    room.Send("p0", "pass", 2);
    Equal("Lanterna", room.View("p0", 2).Card!.Answer);

    var abandoned = new TestRoom();
    abandoned.Send("owner", "finish", 0);
    Equal("finished", abandoned.Match.Phase);
    Equal(0, abandoned.View("tv", 0).Winners.Count);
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

    public TestRoom(int teams = 2)
    {
        Match = Engine.Create("stanza", "Partita di verifica", "owner");
        for (var index = 0; index < teams; index++)
        {
            Send("owner", "team", 0, value: $"Squadra {index}");
            Join($"p{index}", index);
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
        Apply(actor, new Move { Type = operation, Value = value, MemberId = member }, at);

    public void Apply(string actor, Move move, double at, Card? card = null) => Engine.Apply(Match, actor, actor, move, At(at), card);

    public void Illegal(string actor, string operation, double at, string value = "")
    {
        try
        {
            var candidate = JsonSerializer.Deserialize<Match>(JsonSerializer.Serialize(Match))!;
            Engine.Apply(candidate, actor, actor, new Move { Type = operation, Value = value }, At(at));
        }
        catch (InvalidOperationException)
        {
            return;
        }

        throw new Exception($"L'azione {operation} di {actor} avrebbe dovuto essere rifiutata.");
    }
}
