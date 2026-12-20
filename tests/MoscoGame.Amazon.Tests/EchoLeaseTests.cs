using MoscoGame.Api;
using Npgsql;

internal static class EchoLeaseTests
{
    internal static async Task Run()
    {
        if(Environment.GetEnvironmentVariable("ConnectionStrings__Postgres") is not {Length:>0} cs) return;
        await using var db=new NpgsqlConnection(cs);
        await db.OpenAsync();
        await using var tx=await db.BeginTransactionAsync();
        var name="lease_test_"+Guid.NewGuid().ToString("N");
        await db.Exec($"CREATE SCHEMA {name}; SET LOCAL search_path TO {name}");
        using var reader=new StreamReader(typeof(Db).Assembly.GetManifestResourceStream("MoscoGame.Api.Schema.sql")!);
        var schema=await reader.ReadToEndAsync();
        await db.Exec(schema);
        await db.Exec("""
            INSERT INTO accounts(id,name,normalized,hash) VALUES ('owner','test','test','-');
            INSERT INTO rooms(id,owner_id,code,state) VALUES ('one','owner','A','{}'),('two','owner','B','{}');
            ALTER TABLE music_players ADD COLUMN IF NOT EXISTS tracks jsonb;
            INSERT INTO music_players(id,owner_id,name,digest,room_id,tracks)
                VALUES ('echo','owner','Echo','E','one','[]'),('old','owner','Local','L','two','[1]');
            INSERT INTO echo_remotes(id,owner_id,name,digest,room_id,voice_key,voice_output)
                VALUES ('echo','owner','Echo','E','one','voice','speaker');
            """);
        await db.Exec(schema);
        await db.Exec(schema);
        if(await db.Scalar("""
            SELECT p.id FROM music_players p JOIN echo_remotes e USING(id)
            WHERE p.room_id='one' AND e.room_id='one' AND e.voice_key='voice' AND e.voice_output='speaker'
            """)!="echo" || await db.Scalar("""
            SELECT id FROM music_players WHERE room_id IS NULL AND digest='L' AND tracks='[1]'
            """)!="old") throw new Exception("Migrazione delle assegnazioni audio non riuscita.");
        await tx.RollbackAsync();
        Console.WriteLine("OK: liberato solo il lettore locale, Echo e cataloghi preservati.");
    }
}
