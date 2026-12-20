using MoscoGame.Api;
using Npgsql;

internal static class SourceTests
{
    private static void Check(bool ok,[System.Runtime.CompilerServices.CallerLineNumber] int line=0)
    {
        if(!ok) throw new Exception($"Source test failed at line {line}.");
    }

    internal static async Task Run()
    {
        Check(SourceDifficulty.Target(0,3)==3 && SourceDifficulty.Target(-1,3)==0);
        Check(SourceDifficulty.Target(6,1)==0 && SourceDifficulty.Archive(0,2)==2);
        foreach(var value in new[]{1,2,3})
        {
            Check(SourceDifficulty.Distance(value,6)==0);
            Check(SourceDifficulty.Distance(value,4)==(value==3 ? 1 : 0));
            Check(SourceDifficulty.Distance(value,5)==(value==1 ? 1 : 0));
            Check(SourceDifficulty.Target(4,value) is 1 or 2);
            Check(SourceDifficulty.Target(5,value) is 2 or 3);
        }

        // The same lookup serves weighted single draws and exact batches.
        Check(Rooms.Segment(100,0,0,null)==(1,40));
        Check(Rooms.Segment(100,39,0,null)==(1,1));
        Check(Rooms.Segment(100,40,0,null)==(2,45));
        Check(Rooms.Segment(100,85,0,null)==(3,15));
        Check(Rooms.Segment(100,99,0,null)==(3,1));
        Check(Rooms.Segment(6,2,0,null)==(2,3));
        Check(Rooms.Segment(100,80,0,[0,100,0])==(2,20));
        Check(Rooms.NextOpenLevel(100,null,[0,38,15],0)==3);
        Check(Rooms.GroupTargets([40,45,15],12).SequenceEqual([3,3,6]));
        Check(Rooms.GroupTargets([0,38,15],12).SequenceEqual([0,6,6]));
        Check(Rooms.GroupTargets([40,45,1],12).SequenceEqual([5,6,1]));
        Check(Rooms.GroupTargets([0,38,15],1).SequenceEqual([0,0,1]));
        Check(Rooms.GroupTargets([0,38,15],1,1).SequenceEqual([0,1,0]));
        Check(Rooms.GroupTargets([0,0,1],3).SequenceEqual([0,0,3]));
        for(int easy=0;easy<=8;easy++)
        for(int medium=0;medium<=8;medium++)
        for(int hard=0;hard<=8;hard++)
        for(int group=1;group<=12 && easy+medium+hard>0;group++)
        {
            int[] open=[easy,medium,hard];
            var targets=Rooms.GroupTargets(open,group);
            Check(targets.Sum()==group);
            for(int i=0;i<3;i++)
                Check(targets[i]>=0 && (group<=open.Sum() ? targets[i]<=open[i] : targets[i]>=open[i])
                    && (open[i]>0 || targets[i]==0));
        }
        foreach(var size in new[]{1,2,6,47,100,300,1000})
        foreach(var mix in new[]{new[]{40,45,15},new[]{0,0,100},new[]{33,33,34},new[]{0,67,33}})
        {
            var slots=Rooms.LevelTargets(size,mix);
            Check(slots.Sum()==size);
            while(slots.Sum()>0)
            {
                var level=Rooms.NextOpenLevel(size,mix,slots,0);
                Check(slots[level-1]>0);
                slots[level-1]-=Math.Min(4,slots[level-1]);
            }
        }

        // Exercise the embedded schema only in the isolated integration database.
        if(Environment.GetEnvironmentVariable("ConnectionStrings__Postgres") is not {Length:>0} cs) return;
        await using var db=new NpgsqlConnection(cs);
        await db.OpenAsync();
        await using var tx=await db.BeginTransactionAsync();
        var name="source_test_"+Guid.NewGuid().ToString("N");
        await db.Exec($"CREATE SCHEMA {name}; SET LOCAL search_path TO {name}");
        using var reader=new StreamReader(typeof(Db).Assembly.GetManifestResourceStream("MoscoGame.Api.Schema.sql")!);
        var schema=await reader.ReadToEndAsync();
        await db.Exec(schema);
        await db.Exec("""
            INSERT INTO accounts(id,name,normalized,hash) VALUES ('owner','test','test','-');
            INSERT INTO rooms(id,owner_id,code,state,generation) VALUES
            ('one','owner','A','{"turn":2,"board":{"sketchFilter":{"difficulty":2},"sources":{
              "quiz":{"mode":"deck","difficulty":0,"audience":"","decks":["A"]},
              "sketch":{"mode":"deck","difficulty":0},"music":{"mode":"deck","difficulty":0},
              "draw":{"mode":"ai","difficulty":-1},"mime":{"mode":"ai","difficulty":0},
              "lips":{"mode":"ai","difficulty":5}}}}',
            '{"profile":{"difficulty":3},"preferences":{"words":{"mode":"deck","audience":"","difficulty":0}},
              "repeat":{"profile":{"difficulty":1},"sources":{"person":{"mode":"deck","difficulty":0}}}}'),
            ('two','owner','B','{"board":{"sources":{"quiz":{"mode":"ai","difficulty":-1}}}}',NULL);
            """);
        for(var pass=0;pass<2;pass++)
        {
            await db.Exec(schema);
            Check(await db.Scalar("""
                SELECT id FROM rooms WHERE id='one' AND state->>'turn'='2'
                AND state#>'{board,sources}' @> '{
                    "quiz":{"decks":["A"],"difficulty":6},"music":{"difficulty":3},"sketch":{"difficulty":2},
                    "draw":{"difficulty":6},"mime":{"difficulty":0},"lips":{"difficulty":5}}'
                AND generation#>>'{preferences,words,difficulty}'='6'
                AND generation#>>'{repeat,sources,person,difficulty}'='1'
                """)=="one");
            Check(await db.Scalar("""
                SELECT id FROM rooms WHERE id='two' AND generation IS NULL
                    AND state#>>'{board,sources,quiz,difficulty}'='6'
                """)=="two");
        }
        await tx.RollbackAsync();
        Console.WriteLine("OK: livelli, intervalli e migrazione ripetibile delle partite.");
    }
}
