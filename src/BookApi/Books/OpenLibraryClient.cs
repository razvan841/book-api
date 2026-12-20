using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Hybrid;
using Polly.RateLimiting;
using Polly.Timeout;

namespace BookApi.Books;

// Total is null when there can be more matches, but nobody knows how many.
public record BookMatches(IReadOnlyList<Book> Books, int? Total);

public record BookPage(Book[] Books, int Total);

public record AuthorMatch(int Id, string Name, int BookCount, int Readers, string? TopBook);

public record OpenLibraryResults<T>([property: JsonPropertyName("numFound")] int NumFound, T[] Docs);

public record OpenLibraryBook(
    string Key, string Title, string? Subtitle, string[]? AuthorKey, string[]? AuthorName, int? FirstPublishYear,
    string? Description, string[]? SubjectKey, int? NumberOfPagesMedian, double? RatingsAverage, int? RatingsCount, int? CoverI,
    OpenLibraryResults<OpenLibraryEdition>? Editions);

public record OpenLibraryEdition(string? Title, string[]? Language);

public record OpenLibraryAuthor(string Key, string Name, int? WorkCount, int? ReadinglogCount, string? TopWork);

public class OpenLibraryClient(HttpClient http, HybridCache cache)
{
    public const int PageSize = 100;

    // A strict minimum rating could otherwise go through thousands of pages.
    public const int MaxPages = 10;

    // Open Library fails on editions without their key, even though it is not used here.
    private const string BookFields =
        "key,title,subtitle,author_key,author_name,first_publish_year,description,subject_key,number_of_pages_median," +
        "ratings_average,ratings_count,cover_i,editions,editions.key,editions.title,editions.language";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    // Loads pages until enough books have the minimum rating, or until there are no more pages.
    public async Task<BookMatches> SearchAsync(SearchRequest request, int? authorId, CancellationToken cancellation)
    {
        var query = request.ToQuery(authorId);
        // With a title, the best match comes first. Without one, the book that most readers have on their lists.
        var sort = request.HasTitle ? null : "readinglog";

        var first = await GetPageAsync(query, sort, 1, cancellation);
        var totalPages = (first.Total + PageSize - 1) / PageSize;
        var lastPage = Math.Min(totalPages, MaxPages);
        var books = first.Books.Where(request.AcceptsRating).ToList();
        var loadedPages = 1;

        while (books.Count < request.Limit && loadedPages < lastPage)
        {
            // The pages loaded so far tell how many more it probably takes. Without any books yet, that is infinite.
            var booksPerPage = (double)books.Count / loadedPages;
            var missingPages = Math.Ceiling((request.Limit - books.Count) / booksPerPage);
            var batch = Enumerable.Range(loadedPages + 1, (int)Math.Min(missingPages, lastPage - loadedPages)).ToList();
            var pages = await Task.WhenAll(batch.Select(page => GetPageAsync(query, sort, page, cancellation)));
            books = [.. books.Concat(pages.SelectMany(page => page.Books).Where(request.AcceptsRating)).DistinctBy(book => book.Id)];
            loadedPages += batch.Count;
        }

        // The total of Open Library also counts single editions and repeated books, which are left out here.
        var total = loadedPages >= totalPages ? books.Count : request.MinRating is null ? first.Total : (int?)null;
        return new BookMatches([.. books.Take(request.Limit)], total);
    }

    // Returns null when the book does not exist.
    public async Task<Book?> GetBookAsync(int id, CancellationToken cancellation) =>
        (await GetBooksAsync([id], cancellation)).SingleOrDefault();

    // Keeps the order, and leaves out books that do not exist.
    public async Task<IReadOnlyList<Book>> GetBooksAsync(IEnumerable<int> ids, CancellationToken cancellation)
    {
        var pages = await Task.WhenAll(ids.Chunk(PageSize).Select(async chunk =>
        {
            var query = $"key:({string.Join(" OR ", chunk.Select(id => $"/works/OL{id}W"))})";
            var found = (await GetPageAsync(query, sort: null, page: 1, cancellation)).Books.ToDictionary(book => book.Id);
            return chunk.Where(found.ContainsKey).Select(id => found[id]);
        }));
        return [.. pages.SelectMany(books => books)];
    }

    // Returns null when the author does not exist.
    public async Task<AuthorMatch?> GetAuthorAsync(int id, CancellationToken cancellation) =>
        (await FindAuthorsAsync($"key:\"/authors/OL{id}A\"", cancellation)).FirstOrDefault();

    public Task<AuthorMatch[]> FindAuthorsAsync(string query, CancellationToken cancellation) =>
        GetAsync("search/authors.json", new() { ["q"] = query, ["limit"] = "100" }, (OpenLibraryResults<OpenLibraryAuthor> found) =>
            (from author in found.Docs
             let id = OpenLibraryFormat.AuthorId(author.Key)
             where id is not null
             select new AuthorMatch(id.Value, author.Name, author.WorkCount ?? 0, author.ReadinglogCount ?? 0, author.TopWork)).ToArray(),
            cancellation);

    private Task<BookPage> GetPageAsync(string query, string? sort, int page, CancellationToken cancellation) =>
        GetAsync("search.json", new()
        {
            ["q"] = query,
            ["sort"] = sort,
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["limit"] = PageSize.ToString(CultureInfo.InvariantCulture),
            ["lang"] = "en",
            ["fields"] = BookFields
        }, (OpenLibraryResults<OpenLibraryBook> found) =>
            new BookPage([.. found.Docs.Select(Book.From).OfType<Book>()], found.NumFound), cancellation);

    // Keeps every answer in the cache, under the address it came from. Failed requests are not kept.
    private async Task<T> GetAsync<TResponse, T>(
        string path, Dictionary<string, string?> parameters, Func<TResponse, T> convert, CancellationToken cancellation)
    {
        var url = QueryHelpers.AddQueryString(path, parameters);
        // Hashed, because the cache ignores keys of more than 1024 characters.
        var key = "openlibrary:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        return await cache.GetOrCreateAsync(
            key, async token => convert(await FetchAsync<TResponse>(url, token)), cancellationToken: cancellation);
    }

    private async Task<T> FetchAsync<T>(string url, CancellationToken cancellation)
    {
        try
        {
            return (await http.GetFromJsonAsync<T>(url, Json, cancellation))!;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TimeoutRejectedException
            or RateLimiterRejectedException or TaskCanceledException { InnerException: TimeoutException })
        {
            throw new OpenLibraryException(exception);
        }
    }
}
