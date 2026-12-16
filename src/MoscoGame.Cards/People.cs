using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoscoGame.Cards;

public sealed record PeopleRequest(int Count, string[] Exclude, string Model)
{
    public void Validate()
    {
        if (Count is <1 or >4 || Exclude is not {Length: <=200} ||
            Exclude.Any(x=>string.IsNullOrWhiteSpace(x) || x.Length>80 || x.Any(char.IsControl)) ||
            Model is not {Length: <=100} || Model.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.'))
            throw new InvalidOperationException("Parametri personaggi non validi.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PersonSheet(string Name,string[] Aliases,string Category,string Nationality,
    string Era,int Difficulty,string Profession,int? BirthYear,string Biography,string[] Works,
    string[] Facts,string[] Clues)
{
    public static string Key(string value) => new string(value.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    public void Validate()
    {
        static bool Text(string? s,int max=80) => !string.IsNullOrWhiteSpace(s) && s.Length<=max &&
            !s.Any(char.IsControl) && !s.Contains("://") && s.Any(char.IsLetterOrDigit);
        static bool ListOk(string[]? list,int min,int max,int size) =>
            list!=null && list.Length>=min && list.Length<=max && list.All(s=>Text(s,size)) &&
            list.Select(Key).Distinct().Count()==list.Length;
        if (!Text(Name) || !ListOk(Aliases,0,8,80) || Aliases.Any(a=>a.Contains(';')) ||
            !Text(Category) || !Text(Nationality) || !Text(Era) || !Text(Profession) ||
            Difficulty is <1 or >5 || BirthYear is < -4000 or 0 || BirthYear>DateTime.UtcNow.Year ||
            !Text(Biography,600) || !ListOk(Works,0,5,160) || !ListOk(Facts,1,4,240) ||
            !ListOk(Clues,5,5,240) || Clues.Any(c=>new[]{Name}.Concat(Aliases)
                .Any(n=>Key(n).Length>=4 && Key(c).Contains(Key(n),StringComparison.Ordinal))))
            throw new InvalidOperationException("Controlla dati, alias, curiosità e cinque indizi distinti senza soluzione.");
    }

    private sealed record Payload(PersonSheet[] People);
    public static PersonSheet[] Read(JsonElement card,PeopleRequest request)
    {
        request.Validate();
        var people=card.Deserialize<Payload>(JsonSerializerOptions.Web)?.People;
        if (people==null || people.Length!=request.Count || people.Any(x=>x==null))
            throw new InvalidOperationException("Numero di schede errato.");
        foreach (var sheet in people) sheet.Validate();
        return people;
    }
}
