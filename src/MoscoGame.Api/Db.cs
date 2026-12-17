using Npgsql;
using System.Data;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed class Fault(int status, string message) : Exception(message)
{
    public int Status => status;
    internal MoscoGame.Cards.PlanReport? Report { get; init; }
    public static Fault Invalid(string message) => new(400, message);
    public static Fault Denied() => new(403, "Operazione non consentita.");
    public static Fault Unauthorized() => new(401, "Sessione assente o scaduta.");
    public static Fault Stale() => new(409, "La partita è cambiata. Aggiorna la vista.");
}

public static class Db
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static async Task Initialize(NpgsqlDataSource pool, MoscoGame.Cards.CardService cards)
    {
        await using var schema = typeof(Db).Assembly.GetManifestResourceStream("MoscoGame.Api.Schema.sql")!;
        using var reader = new StreamReader(schema);
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.Exec(await reader.ReadToEndAsync());
        // Only this table is managed by the application. No private decks are overwritten.
        var metadata = cards.CatalogMetadata.ToDictionary(i=>i.Id);
        var seed = cards.Catalog.Select(card=>new {
            card.Id,card.Game,metadata[card.Id].Theme,metadata[card.Id].Difficulty,data=card
        });
        await db.Exec("""
            WITH deck AS (
                SELECT * FROM jsonb_to_recordset($1::jsonb)
                    AS c(id text,game text,theme text,difficulty int,data jsonb)
            ), obsolete AS (
                DELETE FROM starter_cards s WHERE NOT EXISTS (SELECT 1 FROM deck d WHERE d.id=s.id)
            )
            INSERT INTO starter_cards SELECT * FROM deck
            ON CONFLICT(id) DO UPDATE SET game=excluded.game,theme=excluded.theme,
                difficulty=excluded.difficulty,data=excluded.data
            WHERE (starter_cards.game,starter_cards.theme,starter_cards.difficulty,starter_cards.data)
                IS DISTINCT FROM (excluded.game,excluded.theme,excluded.difficulty,excluded.data)
            """,JsonSerializer.Serialize(seed,Json));
        await tx.CommitAsync();
    }

    // Commands on this connection automatically enlist in its open transaction.
    private static NpgsqlCommand Query(NpgsqlConnection db, string sql, object[] args)
    {
        var cmd = new NpgsqlCommand(sql, db);
        foreach (var arg in args) cmd.Parameters.Add(new NpgsqlParameter { Value = arg });
        return cmd;
    }

    internal static async Task<int> Exec(this NpgsqlConnection db, string sql, params object[] args)
    {
        await using var cmd = Query(db, sql, args);
        return await cmd.ExecuteNonQueryAsync();
    }

    internal static async Task<string?> Scalar(this NpgsqlConnection db, string sql, params object[] args)
    {
        await using var cmd = Query(db, sql, args);
        return await cmd.ExecuteScalarAsync() as string;
    }

    internal static async Task<List<T>> Rows<T>(this NpgsqlConnection db, string sql,
        Func<NpgsqlDataReader,T> read, params object[] args)
    {
        await using var cmd = Query(db, sql, args);
        await using var result = await cmd.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await result.ReadAsync()) rows.Add(read(result));
        return rows;
    }
}
