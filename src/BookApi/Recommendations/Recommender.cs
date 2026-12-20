using System.Numerics.Tensors;
using BookApi.Books;
using BookApi.Data;
using BookApi.Interactions;

namespace BookApi.Recommendations;

public class Recommender(InteractionService interactions, OpenLibraryClient openLibrary, BookEncoder encoder)
{
    // With feedback on this many books, the user's taste and the reviews count equally.
    private const double EnoughFeedback = 5;
    // The reviews always keep the other 20%.
    private const double MaxTasteWeight = 0.8;

    // With this many reviews, a book's own rating and the default rating count equally.
    private const double EnoughReviews = 20;
    // A bit below the usual 4.1 on Open Library, so an unknown book does not beat a decent one.
    private const double DefaultRating = 3.7;

    public async Task<IReadOnlyList<Book>> SortAsync(Guid userId, IReadOnlyList<Book> books, CancellationToken cancellation)
    {
        var feedback = (await interactions.GetAllAsync(userId, cancellation))
            .GroupBy(interaction => interaction.BookId)
            .ToDictionary(book => book.Key, book => book.Sum(interaction => WeightOf(interaction.Type)));
        var known = await openLibrary.GetBooksAsync(feedback.Keys, cancellation);
        if (known.Count == 0)
            return [.. books.OrderByDescending(ReviewScore)];

        var encoded = await encoder.EncodeAsync(books.UnionBy(known, book => book.Id), cancellation);

        // The user's taste is the sum of the books they gave feedback on. A dislike is subtracted.
        var taste = new float[encoded.Values.First().Length];
        foreach (var book in known)
            TensorPrimitives.MultiplyAdd(encoded[book.Id], feedback[book.Id], taste, taste);

        var tasteWeight = Math.Min(MaxTasteWeight, known.Count / (known.Count + EnoughFeedback));
        return [.. books.OrderByDescending(book =>
            tasteWeight * TensorPrimitives.CosineSimilarity(taste, encoded[book.Id]) + (1 - tasteWeight) * ReviewScore(book))];
    }

    // From 0 (one star) to 1 (five stars). With few reviews, the rating stays close to the default: a 5 from 2 people counts as a 3.8.
    private static double ReviewScore(Book book) =>
        ((book.VoteCount * book.Rating + EnoughReviews * DefaultRating) / (book.VoteCount + EnoughReviews) - 1) / 4;

    private static float WeightOf(string type) => type switch
    {
        Interaction.Favorite => 1,
        Interaction.Like => 0.6f,
        Interaction.ToRead => 0.3f,
        _ => -0.5f
    };
}
