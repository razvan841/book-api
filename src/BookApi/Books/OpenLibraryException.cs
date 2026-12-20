using System.Net;
using Polly.RateLimiting;

namespace BookApi.Books;

// The message is shown to users.
public class OpenLibraryException(Exception cause) : Exception(
    cause switch
    {
        RateLimiterRejectedException or HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } =>
            "Too many people are searching right now. Please try again in a few seconds.",
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden } =>
            "We cannot get any books at the moment. Please try again later.",
        // It gives up on a very broad search, such as the title "the". That looks the same as an outage.
        _ => "Our book source Open Library did not answer in time. Please try again in a moment, or make your search more specific."
    }, cause);
