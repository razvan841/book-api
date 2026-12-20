using System.Security.Claims;
using BookApi.Auth;
using BookApi.Interactions;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BookApi.Books;

// The choices are only filled in when several authors have the name, so the user has to pick one first. There are no results then.
public record SearchResponse(
    Book[] Results, int Page, int TotalPages, int TotalResults, int? TotalMatches, string? Author, AuthorChoice[] AuthorChoices);

public record AuthorChoice(int Id, string Name, int BookCount, string? KnownFor);

public record BookDetails(Book Book, string[] Interactions);

public static class BookEndpoints
{
    public static void MapBooks(this WebApplication app)
    {
        app.MapGet("/api/genres", () => Genres.All);
        app.MapGet("/api/languages", () => Languages.All);

        var books = app.MapGroup("/api/books").RequireRateLimiting(RateLimits.Books);
        books.MapGet("/search", Search);
        books.MapGet("/{id:int}", Details);
    }

    private static async Task<Results<Ok<SearchResponse>, ValidationProblem>> Search(
        [AsParameters] SearchRequest request, ClaimsPrincipal user, BookSearch search, CancellationToken cancellation)
    {
        if (request.IsEmpty)
            return Invalid("Search", "Fill in at least one search field.");
        if (request.YearFrom > request.YearTo)
            return Invalid(nameof(request.YearTo), "The last year cannot be before the first year.");
        if (request.HasTitle && SolrQuery.Words(request.Title!) == "")
            return Invalid(nameof(request.Title), "Title must contain a letter or a digit.");

        var authors = await search.FindAuthorsAsync(request.Author, request.AuthorId, cancellation);
        if (authors.Count == 0 && request.HasAuthor)
            return Invalid(nameof(request.Author), $"No author named \"{request.Author ?? request.AuthorId.ToString()}\" was found.");
        if (authors.Count > 1)
            return TypedResults.Ok(new SearchResponse(
                [], Page: 1, TotalPages: 0, TotalResults: 0, TotalMatches: null, Author: null,
                [.. authors.Select(author => new AuthorChoice(author.Id, author.Name, author.BookCount, author.TopBook))]));

        var author = authors.SingleOrDefault();
        var (books, total) = await search.FindBooksAsync(request, author, user.Id(), cancellation);
        return TypedResults.Ok(new SearchResponse(
            [.. books.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize)],
            request.Page,
            TotalPages: Paging.Pages(books.Count, request.PageSize),
            TotalResults: books.Count,
            TotalMatches: total,
            author?.Name,
            AuthorChoices: []));
    }

    private static async Task<Results<Ok<BookDetails>, ProblemHttpResult>> Details(
        int id, ClaimsPrincipal user, OpenLibraryClient openLibrary, InteractionService interactions, CancellationToken cancellation) =>
        await openLibrary.GetBookAsync(id, cancellation) is { } book
            ? TypedResults.Ok(new BookDetails(book, await interactions.GetTypesAsync(user.Id(), id, cancellation)))
            : UnknownBook();

    public static ProblemHttpResult UnknownBook() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: "This book does not exist.");

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
