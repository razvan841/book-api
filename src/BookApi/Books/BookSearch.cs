using BookApi.Recommendations;

namespace BookApi.Books;

public class BookSearch(OpenLibraryClient openLibrary, Recommender recommender)
{
    private const int MaxChoices = 20;

    // Open Library has many duplicates of well-known authors, but hardly any reader has the books of those on a list.
    private const double MinShareOfReaders = 0.01;

    public async Task<BookMatches> FindBooksAsync(SearchRequest request, AuthorMatch? author, Guid userId, CancellationToken cancellation)
    {
        var matches = await openLibrary.SearchAsync(request, author?.Id, cancellation);
        var books = matches.Books;
        return matches with
        {
            // Books without a year come last, whether the newest or the oldest go first.
            Books = request.Sort switch
            {
                "recommended" => await recommender.SortAsync(userId, books, cancellation),
                "rating" => [.. books.OrderByDescending(book => book.Rating).ThenByDescending(book => book.VoteCount)],
                "votes" => [.. books.OrderByDescending(book => book.VoteCount)],
                "newest" => [.. books.OrderByDescending(book => book.Year)],
                "oldest" => [.. books.OrderBy(book => book.Year ?? int.MaxValue)],
                _ => books
            }
        };
    }

    // Everyone with this name who wrote a book, with the most likely author first: the one with the most readers.
    public async Task<IReadOnlyList<AuthorMatch>> FindAuthorsAsync(string? name, int? id, CancellationToken cancellation)
    {
        if (id is not null)
            return await openLibrary.GetAuthorAsync(id.Value, cancellation) is { } author ? [author] : [];
        var words = SolrQuery.Words(name ?? "");
        if (words == "")
            return [];

        var authors = (await openLibrary.FindAuthorsAsync(words, cancellation)).Where(author => author.BookCount > 0).ToList();
        // A full name wins from a more famous person with a similar one.
        var exact = words.Contains(' ') ? authors.Where(author => Letters(author.Name) == Letters(words)).ToList() : [];
        var mostReaders = (exact.Count > 0 ? exact : authors).Select(author => author.Readers).DefaultIfEmpty().Max();

        return [.. authors
            .Where(author => author.Readers >= mostReaders * MinShareOfReaders)
            .OrderByDescending(exact.Contains)
            .ThenByDescending(author => author.Readers)
            .Take(MaxChoices)];
    }

    // "J.K. Rowling" and "j k rowling" are the same name.
    private static string Letters(string name) => string.Concat(name.Where(char.IsLetter)).ToLowerInvariant();
}
