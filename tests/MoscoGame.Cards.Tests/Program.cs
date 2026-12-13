using MoscoGame.Cards;
using var http = new HttpClient();
var service = new CardService(http);
Console.WriteLine(service.Catalog.Count);
