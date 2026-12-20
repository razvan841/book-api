using System.Text.RegularExpressions;
using BookApi.Books;
using Microsoft.AspNetCore.Diagnostics;

namespace BookApi;

public static class ErrorHandlingSetup
{
    public static void AddErrorHandling(this WebApplicationBuilder builder)
    {
        builder.Services.AddExceptionHandler<ErrorHandler>();
        // Sends requests that .NET cannot read to ErrorHandler as well, because its own answer does not say what is wrong.
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        // Texts for errors that come from .NET itself, without an exception.
        builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Detail ??= context.ProblemDetails.Status switch
            {
                StatusCodes.Status401Unauthorized => "Please log in first.",
                StatusCodes.Status404NotFound => "This page does not exist.",
                StatusCodes.Status415UnsupportedMediaType => ErrorHandler.UnreadableRequest,
                _ => null
            });
    }
}

// Every text in here is shown to users. The technical details only go to the log.
public partial class ErrorHandler(ILogger<ErrorHandler> logger) : IExceptionHandler
{
    public const string UnreadableRequest = "The request could not be read. Send valid JSON, with the header Content-Type: application/json.";

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellation)
    {
        IResult result;
        switch (exception)
        {
            case BadHttpRequestException badRequest:
                result = Explain(badRequest);
                break;
            case OpenLibraryException openLibrary:
                logger.LogWarning("Open Library request failed: {Reason}", openLibrary.InnerException!.Message);
                result = TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: openLibrary.Message);
                break;
            default:
                logger.LogError(exception, "Unexpected error");
                result = TypedResults.Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    detail: "Something went wrong on our side. Please try again in a moment.");
                break;
        }

        await result.ExecuteAsync(context);
        return true;
    }

    private static IResult Explain(BadHttpRequestException exception)
    {
        var match = WrongType().Match(exception.Message);
        if (!match.Success)
            return TypedResults.Problem(statusCode: exception.StatusCode, detail: UnreadableRequest);

        var (type, name) = (match.Groups["type"].Value, match.Groups["name"].Value);
        var expected = type.Contains("bool") ? "true or false" : type.Contains("int") ? "a whole number" : "a number";
        // The same names as on the page.
        var label = name switch
        {
            "YearFrom" => "Year from",
            "YearTo" => "Year to",
            "MinRating" => "Min. rating",
            "MinVotes" => "Min. reviews",
            "IncludeAdult" => "Include adult books",
            "page" => "Page",
            "PageSize" or "pageSize" => "Books per page",
            _ => name
        };
        return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [name] = [$"{label} must be {expected}."] });
    }

    // .NET only names the wrong parameter in this text: Failed to bind parameter "Nullable<int> YearFrom" from "abc".
    [GeneratedRegex("""^Failed to bind parameter "(?<type>\S+) (?<name>\w+)" from """)]
    private static partial Regex WrongType();
}
