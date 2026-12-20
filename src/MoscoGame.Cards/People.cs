using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MoscoGame.Core;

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

// Only local rule IDs and bounded, one-based positions cross the connector boundary.
public sealed record PersonIssue(int Sheet, string Rule, int Item = 0)
{
    private string? Detail => Rule switch
    {
        "count" => "numero di schede diverso da quello richiesto",
        "format" => "formato della scheda non valido",
        "name" => "nome non valido (massimo 80 caratteri)",
        "aliases" => "servono da 0 a 8 alias distinti, entro 80 caratteri e senza punto e virgola",
        "category" => "categoria non valida (massimo 80 caratteri)",
        "nationality" => "nazionalità non valida (massimo 80 caratteri)",
        "era" => "epoca non valida (massimo 80 caratteri)",
        "profession" => "professione non valida (massimo 80 caratteri)",
        "level" => "difficoltà stimata del volto diversa dal livello richiesto",
        "subject" => "persona ripetuta o diversa da quella assegnata",
        "difficulty" => "difficoltà fuori intervallo (da 1 a 5)",
        "year" => "anno di nascita non valido, usa null se incerto",
        "biography" => "biografia non valida (massimo 600 caratteri)",
        "works" => "servono da 0 a 5 opere distinte, entro 160 caratteri ciascuna",
        "facts" => "servono da 1 a 4 curiosità distinte, entro 240 caratteri ciascuna",
        "clues" => "servono esattamente cinque indizi, entro 240 caratteri ciascuno",
        "duplicate" => $"indizio {Item} ripetuto",
        "reveal" => $"l’indizio {Item} rivela il nome o un alias",
        _ => null
    };

    public bool IsValid() => Detail != null && (Rule == "count" ? Sheet == 0 : Sheet is >= 1 and <= 4) &&
        (Rule is "duplicate" or "reveal" ? Item is >= 1 and <= 5 : Item == 0);

    public string Describe() => Sheet == 0 ? Detail! : $"Scheda {Sheet} del gruppo · {Detail}";
}

public sealed class PersonValidationException(PersonIssue issue) : InvalidOperationException(issue.Describe())
{
    public PersonIssue Issue { get; } = issue;
}

public sealed record PersonGroup(PersonSheet[] People, PersonIssue[] Skipped);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PersonSheet(string Name,string[] Aliases,string Category,string Nationality,
    string Era,int Difficulty,string Profession,int? BirthYear,string Biography,string[] Works,
    string[] Facts,string[] Clues)
{
    public static string Key(string value) => new string(value.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    public void Validate() => Validate(1);

    private void Validate(int position, bool generated=false)
    {
        static bool Text(string? s,int max=80) => !string.IsNullOrWhiteSpace(s) && s.Length<=max &&
            !s.Any(char.IsControl) && !s.Contains("://") && s.Any(char.IsLetterOrDigit);
        static bool ListOk(string[]? list,int min,int max,int size) =>
            list!=null && list.Length>=min && list.Length<=max && list.All(s=>Text(s,size)) &&
            list.Select(Key).Distinct().Count()==list.Length;
        PersonValidationException Invalid(string rule, int item=0) => new(new(position,rule,item));
        if (!Text(Name)) throw Invalid("name");
        if (Aliases is not {Length: <=8} || Aliases.Any(a=>!Text(a) || a.Contains(';')) ||
            !generated && Aliases.DistinctBy(Key).Count()!=Aliases.Length) throw Invalid("aliases");
        if (!Text(Category)) throw Invalid("category");
        if (!Text(Nationality)) throw Invalid("nationality");
        if (!Text(Era)) throw Invalid("era");
        if (!Text(Profession)) throw Invalid("profession");
        if (Difficulty is <1 or >5) throw Invalid("difficulty");
        if (BirthYear is < -4000 or 0 || BirthYear>DateTime.UtcNow.Year) throw Invalid("year");
        if (!Text(Biography,600)) throw Invalid("biography");
        if (!ListOk(Works,0,5,160)) throw Invalid("works");
        if (!ListOk(Facts,1,4,240)) throw Invalid("facts");
        if (Clues is not {Length:5} || Clues.Any(c=>!Text(c,240))) throw Invalid("clues");
        var seen=new HashSet<string>();
        for (int i=0;i<Clues.Length;i++)
        {
            if (!seen.Add(Key(Clues[i]))) throw Invalid("duplicate",i+1);
            if (PartyGameRules.RevealsPerson(Clues[i],Name,Aliases)) throw Invalid("reveal",i+1);
        }
    }

    // One issue per rejected sheet. Never include the rejected payload in a report.
    public static PersonGroup Inspect(JsonElement card, PeopleRequest request)
    {
        request.Validate();
        if (card.ValueKind!=JsonValueKind.Object || !card.TryGetProperty("people",out var items) ||
            items.ValueKind!=JsonValueKind.Array || items.GetArrayLength()!=request.Count)
            throw new PersonValidationException(new(0,"count"));
        var valid=new List<PersonSheet>();
        var issues=new List<PersonIssue>();
        int position=0;
        foreach (var entry in items.EnumerateArray())
        {
            position++;
            try
            {
                var sheet=entry.Deserialize<PersonSheet>(JsonSerializerOptions.Web) ?? throw new JsonException();
                // Check all aliases (including clue leakage) before removing repeats.
                sheet.Validate(position, generated:true);
                valid.Add(sheet with { Aliases=sheet.Aliases.DistinctBy(Key).ToArray() });
            }
            catch (PersonValidationException error) { issues.Add(error.Issue); }
            catch (JsonException) { issues.Add(new(position,"format")); }
        }
        return new(valid.ToArray(),issues.ToArray());
    }

    public static PersonSheet[] Read(JsonElement card,PeopleRequest request)
    {
        var group=Inspect(card,request);
        if (group.Skipped.Length>0) throw new PersonValidationException(group.Skipped[0]);
        return group.People;
    }

    // A reduced group is allowed only with an explicit, bounded reason for each missing slot.
    // Revalidate all remaining sheets, including those from an untrusted PC connector.
    public static PersonGroup ReadDelivery(JsonElement card,PeopleRequest request)
    {
        request.Validate();
        PersonIssue[] skipped=[];
        if (card.TryGetProperty("skipped",out var raw))
        {
            if (raw.ValueKind!=JsonValueKind.Array || raw.GetArrayLength()>=request.Count)
                throw new PersonValidationException(new(0,"count"));
            skipped=raw.Deserialize<PersonIssue[]>(JsonSerializerOptions.Web)!;
            if (skipped.Any(s=>s==null || !s.IsValid() || s.Sheet<1 || s.Sheet>request.Count) ||
                skipped.Select(s=>s.Sheet).Distinct().Count()!=skipped.Length)
                throw new PersonValidationException(new(0,"count"));
        }
        return new(Read(card,request with { Count=request.Count-skipped.Length }),skipped);
    }
}
