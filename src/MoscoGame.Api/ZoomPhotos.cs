using MoscoGame.Cards;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private sealed record PhotoQuery(string? Query);
    private sealed record PhotoId(int PageId);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> PhotoOwners=new();
    private static async Task<T> OwnerPhoto<T>(Actor actor,Func<Task<T>> work)
    {
        if (!PhotoOwners.TryAdd(actor.Id,0)) throw new Fault(429,"Hai già una ricerca foto in corso.");
        try { return await work(); }
        finally { PhotoOwners.TryRemove(actor.Id,out _); }
    }

    private static void MapZoomPhotos(WebApplication app)
    {
        app.MapPost("/api/zoom/photos/search", async (PhotoQuery input,HttpContext c,Identity auth,CommonsPhotos photos) =>
        {
            var owner=await auth.Authenticate(c);
            try { return await OwnerPhoto(owner,()=>photos.Search(input.Query,c.RequestAborted)); }
            catch (InvalidOperationException e) { throw Fault.Invalid(e.Message); }
        });
        app.MapPost("/api/zoom/photos/select", async (PhotoId input,HttpContext c,Identity auth,CommonsPhotos photos) =>
        {
            var owner=await auth.Authenticate(c);
            try { return await OwnerPhoto(owner,()=>photos.Select(input.PageId,c.RequestAborted)); }
            catch (InvalidOperationException e) { throw Fault.Invalid(e.Message); }
        });
    }
}
