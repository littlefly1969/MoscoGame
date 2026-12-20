using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MoscoGame.Core;

namespace MoscoGame.Cards;

public sealed record SongRequest(string Model,string[] Exclude,int Decade=0)
{
    public void Validate()
    {
        if (Decade!=0 && (Decade is <1950 or >2020 || Decade%10!=0) ||
            Model is not {Length: <=100} || Model.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.') ||
            Exclude is not {Length: <=200} || Exclude.Any(v=>string.IsNullOrWhiteSpace(v) || v.Length>210 || v.Any(char.IsControl)))
            throw new InvalidOperationException("Modello o brani da escludere non validi.");
    }
}

// Catalog matches must come from the server's independent metadata lookup.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SongSheet(string Title,string Artist,string Genre,int Year,int Difficulty,string[] Clues,string[] Facts)
{
    private static readonly JsonSerializerOptions Wire = new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase, AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true, RespectNullableAnnotations=true
    };

    public void Validate()
    {
        static bool Text(string? s,int max) => !string.IsNullOrWhiteSpace(s) && s.Length<=max && s.Trim()==s &&
            s.Any(char.IsLetterOrDigit) && !s.Any(c=>c is '<' or '>' or '\u2028' or '\u2029' ||
                char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format) &&
            !s.Contains("://") && !s.Contains("data:",StringComparison.OrdinalIgnoreCase);
        static bool Label(string? s) => Text(s,100) && !s!.Contains(" - ");
        if (!Label(Title) || !Label(Artist) || !Text(Genre,60) ||
            Year<1880 || Year>DateTime.UtcNow.Year || Difficulty is <1 or >3)
            throw new CardRuleException("songMetadata");
        if (Clues is not {Length:5} || Facts is not {Length:>=1 and <=3})
            throw new CardRuleException("songCount");
        var seen=new HashSet<string>();
        foreach (var line in Clues.Concat(Facts))
        {
            if (!Text(line,240) || line.Contains("Amazon",StringComparison.OrdinalIgnoreCase) || !seen.Add(PersonSheet.Key(line)))
                throw new CardRuleException("songText");
        }
        if (Clues.Any(c=>PartyGameRules.RevealsPerson(c,Artist,[Title])))
            throw new CardRuleException("songReveal");
    }

    // Same checks for the reviewed connector output and for the API receiving it.
    public static SongSheet Read(JsonElement value,SongRequest request,int difficulty)
    {
        request.Validate();
        SongSheet song;
        try { song=value.Deserialize<SongSheet>(Wire) ?? throw new JsonException(); }
        catch (JsonException) { throw new CardRuleException("songFormat"); }
        song.Validate();
        if (difficulty!=0 && song.Difficulty!=difficulty)
            throw new CardRuleException("songDifficulty");
        if (request.Decade!=0 && song.Year/10*10!=request.Decade)
            throw new CardRuleException("songDecade");
        var title=PersonSheet.Key(song.Title);
        var track=title+PersonSheet.Key(song.Artist);
        if (request.Exclude.Select(PersonSheet.Key).Any(key=>key==title || key==track))
            throw new CardRuleException("songDuplicate");
        return song;
    }
}
