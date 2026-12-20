using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace BookApi.Books;

// When Open Library gives up on a slow search, it sometimes says that there are no books instead of reporting an error.
public class EmptyAnswerHandler(TimeSpan givesUpAfter) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        var response = await base.SendAsync(request, cancellation);
        if (response.IsSuccessStatusCode && Stopwatch.GetElapsedTime(started) >= givesUpAfter && await IsEmptyAsync(response, cancellation))
            response.StatusCode = HttpStatusCode.ServiceUnavailable;
        return response;
    }

    private static async Task<bool> IsEmptyAsync(HttpResponseMessage response, CancellationToken cancellation)
    {
        using var answer = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation));
        return answer.RootElement.TryGetProperty("numFound", out var found) && found.ValueKind == JsonValueKind.Number && found.GetInt32() == 0;
    }
}
