using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.IdentityModel.JsonWebTokens;

namespace BookApi;

public static class RateLimits
{
    public const string Auth = "auth";
    public const string Books = "books";

    public static void AddRateLimits(this WebApplicationBuilder builder)
    {
        var authPerMinute = int.Parse(builder.Configuration.Required("RateLimits:AuthPerMinute"), CultureInfo.InvariantCulture);
        var booksPerMinute = int.Parse(builder.Configuration.Required("RateLimits:BooksPerMinute"), CultureInfo.InvariantCulture);

        builder.Services.AddRateLimiter(options =>
        {
            // Slows down password guessing. There is no user yet, so this counts per IP address.
            options.AddPolicy(Auth, context => PerMinute(context.Connection.RemoteIpAddress?.ToString(), authPerMinute));
            options.AddPolicy(Books, context => PerMinute(context.User.FindFirstValue(JwtRegisteredClaimNames.Sub), booksPerMinute));

            options.OnRejected = async (context, _) =>
            {
                context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait);
                var seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
                context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                await TypedResults.Problem(
                    statusCode: StatusCodes.Status429TooManyRequests,
                    detail: $"You are going a bit too fast. Please try again in {seconds} {(seconds == 1 ? "second" : "seconds")}.")
                    .ExecuteAsync(context.HttpContext);
            };
        });
    }

    private static RateLimitPartition<string> PerMinute(string? key, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(
            key ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1) });
}
