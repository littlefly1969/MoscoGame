using MoscoGame.Core;

namespace MoscoGame.Cards;

public static class CardService
{
    public static Card ParseImport(string json)
    {
        var card = CardValidation.Validate(CardValidation.ReadCard(json));
        card.Id = Guid.NewGuid().ToString();
        return card;
    }

    public static string Fingerprint(Card card) => CardValidation.Fingerprint(card);
}
