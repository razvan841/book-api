using System.Net;
using System.Net.Http.Headers;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using StackExchange.Redis;

namespace BookApi.Books;

public static class BookSetup
{
    public static void AddBooks(this WebApplicationBuilder builder)
    {
        var redis = ConfigurationOptions.Parse(builder.Configuration.Required("ConnectionStrings:Redis"));
        // When Redis is down, continue without it at once instead of waiting for it to come back.
        redis.BacklogPolicy = BacklogPolicy.FailFast;
        builder.Services.AddStackExchangeRedisCache(options => options.ConfigurationOptions = redis);
        builder.Services.AddHybridCache(options => options.DefaultEntryOptions = new()
        {
            Expiration = TimeSpan.FromHours(1),
            LocalCacheExpiration = TimeSpan.FromMinutes(5)
        });

        // Open Library allows 1 request per second, and 3 from apps that say how to contact them.
        var contact = builder.Configuration["OpenLibrary:Contact"];
        var hasContact = !string.IsNullOrWhiteSpace(contact);
        List<ProductInfoHeaderValue> userAgent = [new("book-api", "1.0")];
        if (hasContact)
            userAgent.Add(new($"({contact})"));
        var perSecond = builder.Configuration.GetValue("RateLimits:OpenLibraryPerSecond", hasContact ? 3 : 1);
        var limiter = new TokenBucketRateLimiter(new()
        {
            TokenLimit = perSecond,
            TokensPerPeriod = perSecond,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 20 * perSecond
        });

        var client = builder.Services
            .AddHttpClient<OpenLibraryClient>(http =>
            {
                http.BaseAddress = new Uri("https://openlibrary.org/");
                foreach (var part in userAgent)
                    http.DefaultRequestHeaders.UserAgent.Add(part);
                http.Timeout = TimeSpan.FromSeconds(30);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
        // Retries when Open Library is unreachable, too slow or too busy, but not when it rejects the request itself.
        client.AddResilienceHandler("open-library", pipeline => pipeline
            .AddRetry(new HttpRetryStrategyOptions { MaxRetryAttempts = 2, Delay = TimeSpan.FromMilliseconds(300) })
            .AddRateLimiter(limiter)
            // Open Library itself gives up after 10 seconds.
            .AddTimeout(TimeSpan.FromSeconds(12)));
        // Added last, so every attempt passes through it and an answer it rejects is retried.
        var givesUpAfter = TimeSpan.FromSeconds(builder.Configuration.GetValue("OpenLibrary:GivesUpAfterSeconds", 10.0));
        client.AddHttpMessageHandler(() => new EmptyAnswerHandler(givesUpAfter));

        builder.Services.AddScoped<BookSearch>();
    }
}
