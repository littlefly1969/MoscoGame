using MoscoGame.Cards;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private sealed record PhotoQuery(string? Query);
    private sealed record PhotoId(int PageId);
    private static void MapZoomPhotos(WebApplication app)
    {
        app.MapPost("/api/zoom/photos/search", async (PhotoQuery input,HttpContext c,Identity auth,CommonsPhotos photos) =>
        {
            await auth.Authenticate(c);
            try { return await photos.Search(input.Query,c.RequestAborted); }
            catch (InvalidOperationException e) { throw Fault.Invalid(e.Message); }
        });
        app.MapPost("/api/zoom/photos/select", async (PhotoId input,HttpContext c,Identity auth,CommonsPhotos photos) =>
        {
            await auth.Authenticate(c);
            try { return await photos.Select(input.PageId,c.RequestAborted); }
            catch (InvalidOperationException e) { throw Fault.Invalid(e.Message); }
        });
    }
}
