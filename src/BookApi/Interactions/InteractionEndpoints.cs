using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BookApi.Auth;
using BookApi.Books;
using BookApi.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BookApi.Interactions;

public record BookListResponse(Book[] Results, int Page, int TotalPages, int TotalResults);

public class InteractionTypeAttribute : AllowedValuesAttribute
{
    public InteractionTypeAttribute() : base(Interaction.Like, Interaction.Dislike, Interaction.ToRead, Interaction.Favorite) =>
        ErrorMessage = "Choose like, dislike, to-read or favorite.";
}

public static class InteractionEndpoints
{
    public static void MapInteractions(this WebApplication app)
    {
        app.MapPut("/api/books/{id:int}/{type}", Add).RequireRateLimiting(RateLimits.Books);
        app.MapDelete("/api/books/{id:int}/{type}", Remove).RequireRateLimiting(RateLimits.Books);
        app.MapGet("/api/me/books/{type}", List).RequireRateLimiting(RateLimits.Books);
    }

    private static async Task<Results<Ok<string[]>, ProblemHttpResult, UnauthorizedHttpResult>> Add(
        int id, [InteractionType] string type, ClaimsPrincipal user,
        InteractionService interactions, OpenLibraryClient openLibrary, CancellationToken cancellation)
    {
        if (await openLibrary.GetBookAsync(id, cancellation) is null)
            return BookEndpoints.UnknownBook();
        if (!await interactions.AddAsync(user.Id(), id, type, cancellation))
            return TypedResults.Unauthorized();

        return TypedResults.Ok(await interactions.GetTypesAsync(user.Id(), id, cancellation));
    }

    private static async Task<Ok<string[]>> Remove(
        int id, [InteractionType] string type, ClaimsPrincipal user,
        InteractionService interactions, CancellationToken cancellation)
    {
        await interactions.RemoveAsync(user.Id(), id, type, cancellation);
        return TypedResults.Ok(await interactions.GetTypesAsync(user.Id(), id, cancellation));
    }

    private static async Task<Ok<BookListResponse>> List(
        [InteractionType] string type, ClaimsPrincipal user,
        InteractionService interactions, OpenLibraryClient openLibrary, CancellationToken cancellation,
        [Range(1, 10000, ErrorMessage = "Page must be between {1} and {2}.")] int page = 1,
        [PageSize] int pageSize = Paging.DefaultSize)
    {
        var (bookIds, total) = await interactions.ListAsync(user.Id(), type, page, pageSize, cancellation);
        return TypedResults.Ok(new BookListResponse(
            // Leaves out books that Open Library has removed or merged with another one.
            [.. await openLibrary.GetBooksAsync(bookIds, cancellation)],
            page,
            TotalPages: Paging.Pages(total, pageSize),
            TotalResults: total));
    }
}
