using System.Security.Cryptography;
namespace MoscoGame.Alexa;
internal static class SelfTest
{
    internal static void Run()
    {
        static void Check(bool value){if(!value)throw new Exception("Test failed");}
        static void Reject(Action action){try{action();}catch(AlexaFailure){return;}throw new Exception("Expected rejection");}
        var flow=new Enrollment();
        Check(flow.Url.StartsWith("https://www.amazon.com/ap/register?"));
        Check(flow.Url.Contains("code_challenge_method=S256"));
        Check(flow.ParseRedirect("https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=abc%2Bdef")=="abc+def");
        Reject(()=>flow.ParseRedirect("https://www.amazon.com.evil.example/ap/maplanding?openid.oa2.authorization_code=x"));
        Reject(()=>flow.ParseRedirect("https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=x&openid.oa2.authorization_code=y"));
        Reject(()=>flow.ParseRedirect("http://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=x"));
        Reject(()=>flow.ParseRedirect("https://www.amazon.it/ap/maplanding?openid.oa2.authorization_code=x"));
        Reject(()=>Regia.Origin("https://example.com/other"));
        Check(Regia.Origin("https://example.com/")=="https://example.com");
        Reject(()=>Song.From(J.Parse("""{"title":"https://example.com","artist":"X","durationMs":1000}"""),false));
        var s=Snapshot.From(J.Parse("""{"playerInfo":{"state":"PLAYING","provider":{"providerName":"Amazon Music"},"progress":{"mediaLength":180,"mediaProgress":1.5},"infoText":{"title":"Café","subText1":"Artist"},"mediaId":"x","queueId":"q","volume":{"volume":20}}}"""));
        Check(s.Position==1500&&s.Duration==180000&&new Song("Cafe","Artist",5000).Matches(s));
        var tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try{
            var storage=new Storage(Path.Combine(tmp,"data"),Path.Combine(tmp,"key"));
            var profile=new Profile("https://example.com",new string('a',43),"echo",new("fake-refresh","serial","amazon.com","amazon.it"));
            storage.Save(profile);Check(storage.Read()==profile);
            var path=Path.Combine(tmp,"data","native-profile.bin");var bytes=File.ReadAllBytes(path);
            bytes[^1]^=1;File.WriteAllBytes(path,bytes);
            try{storage.Read();throw new Exception("Expected authentication failure");}catch(CryptographicException){}
            storage.Erase();Check(!storage.Exists);
        }finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
        Console.WriteLine("Self-test Alexa .NET: OK");
    }
}
