using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace BookApi.Tests;

public record FakeBook(
    int Id, string? Title = null, string? Description = null, string[]? Subjects = null,
    double Rating = 3, int Votes = 100, int? Year = 2000, int? Cover = 7, bool Listed = true);

public record FakeAuthor(int Id, string Name, int Books = 1, int Readers = 100, string? TopBook = null);

// Stands in for Open Library, so the tests never call the real API.
public class FakeOpenLibrary : HttpMessageHandler
{
    private Func<Uri, HttpResponseMessage> _respond = Unexpected;

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public string LastQuery => Parameters(Requests.Last().RequestUri!)["q"];

    public void Reset()
    {
        _respond = Unexpected;
        Requests.Clear();
    }

    public void Respond(Func<Uri, HttpResponseMessage> respond) => _respond = respond;

    public void RespondWithBooks(params FakeBook[] books) => RespondWithLibrary(books, []);

    public void RespondWithAuthors(params FakeAuthor[] authors) => RespondWithLibrary([new(1)], authors);

    // A search returns every listed book, whatever the filters are. Asking for books by their ID finds all of them.
    public void RespondWithLibrary(FakeBook[] books, FakeAuthor[] authors) => Respond(url =>
    {
        var query = Parameters(url)["q"];
        if (url.AbsolutePath == "/search/authors.json")
        {
            return Ok(authors
                .Where(author => query.StartsWith("key:")
                    ? query == $"key:\"/authors/OL{author.Id}A\""
                    : author.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(author => new
                {
                    key = $"OL{author.Id}A", name = author.Name, work_count = author.Books,
                    readinglog_count = author.Readers, top_work = author.TopBook
                }).ToArray());
        }

        var ids = Regex.Matches(query, @"/works/OL(\d+)W").Select(match => int.Parse(match.Groups[1].Value)).ToHashSet();
        return BookPage(url, [.. books.Where(book => ids.Count > 0 ? ids.Contains(book.Id) : book.Listed)]);
    });

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        return Task.FromResult(_respond(request.RequestUri!));
    }

    public static Dictionary<string, string> Parameters(Uri url) =>
        QueryHelpers.ParseQuery(url.Query).ToDictionary(pair => pair.Key, pair => pair.Value.ToString());

    public static HttpResponseMessage BookPage(Uri url, FakeBook[] books)
    {
        var (page, limit) = (int.Parse(Parameters(url)["page"]), int.Parse(Parameters(url)["limit"]));
        return Ok(books.Skip((page - 1) * limit).Take(limit).Select(book => new
        {
            key = $"/works/OL{book.Id}W", title = book.Title ?? $"Book {book.Id}", description = book.Description ?? $"Description {book.Id}",
            author_key = new[] { "OL1A" }, author_name = new[] { "An Author" }, first_publish_year = book.Year, cover_i = book.Cover,
            subject_key = book.Subjects ?? [], ratings_average = book.Rating, ratings_count = book.Votes
        }).ToArray(), books.Length);
    }

    private static HttpResponseMessage Ok(object[] docs, int? total = null) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(new { numFound = total ?? docs.Length, docs }) };

    private static HttpResponseMessage Unexpected(Uri url) => throw new InvalidOperationException($"Unexpected Open Library call: {url}");
}
