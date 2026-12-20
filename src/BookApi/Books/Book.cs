namespace BookApi.Books;

public record Author(int Id, string Name);

public record Book(
    int Id, string Title, string? Subtitle, Author[] Authors, int? Year, string? Description, string[] Genres, int? Pages,
    double Rating, int VoteCount, string? CoverUrl)
{
    // Open Library contains a few impossible years, such as 0 for The War of the Worlds.
    public const int FirstYear = 1000;

    // Returns null for the rare record that is an edition (OL1M) instead of a book (OL1W).
    public static Book? From(OpenLibraryBook book) => OpenLibraryFormat.BookId(book.Key) is not { } id ? null : new(
        id, OpenLibraryFormat.Title(book), book.Subtitle,
        [
            .. from author in (book.AuthorKey ?? []).Zip(book.AuthorName ?? [])
               let authorId = OpenLibraryFormat.AuthorId(author.First)
               where authorId is not null
               select new Author(authorId.Value, author.Second)
        ],
        book.FirstPublishYear >= FirstYear ? book.FirstPublishYear : null,
        OpenLibraryFormat.Description(book.Description),
        Books.Genres.NamesOf(book.SubjectKey ?? []),
        book.NumberOfPagesMedian is > 0 ? book.NumberOfPagesMedian : null,
        book.RatingsAverage ?? 0, book.RatingsCount ?? 0,
        book.CoverI is > 0 ? $"https://covers.openlibrary.org/b/id/{book.CoverI}-M.jpg" : null);
}
