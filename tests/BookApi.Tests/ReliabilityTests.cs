using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using BookApi.Books;
using Microsoft.AspNetCore.Mvc;
using Polly.Timeout;

namespace BookApi.Tests;

// Redis is unreachable in all tests, so they also show that the app works without it.
[Collection("api")]
public class ReliabilityTests
{
    private readonly ApiFixture _fixture;
    private readonly FakeOpenLibrary _library;
    private readonly HttpClient _client;

    public ReliabilityTests(ApiFixture fixture)
    {
        _fixture = fixture;
        fixture.Api.ResetLibrary();
        _library = fixture.Api.Library;
        _client = fixture.Api.CreateLoggedInClient();
    }

    [Fact]
    public async Task Repeating_sorting_and_paging_a_search_needs_no_new_open_library_requests()
    {
        _library.RespondWithBooks(Books(300));
        await Get("title=x&limit=300");
        Assert.Equal(3, _library.Requests.Count);

        await Get("title=x&limit=300");
        await Get("title=x&limit=300&page=2");
        await Get("title=x&limit=300&sort=rating");
        await _fixture.Api.CreateLoggedInClient().GetAsync("/api/books/search?title=x&limit=300");

        Assert.Equal(3, _library.Requests.Count);
    }

    [Fact]
    public async Task A_higher_limit_only_loads_the_extra_pages()
    {
        _library.RespondWithBooks(Books(300));

        await Get("title=x&limit=100");
        await Get("title=x&limit=300");

        Assert.Equal(3, _library.Requests.Count);
    }

    [Fact]
    public async Task The_same_search_by_several_users_at_once_asks_open_library_once()
    {
        _library.Respond(url =>
        {
            Thread.Sleep(300);
            return FakeOpenLibrary.BookPage(url, Books(1));
        });

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _fixture.Api.CreateLoggedInClient().GetAsync("/api/books/search?title=x")));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Single(_library.Requests);
    }

    [Fact]
    public async Task Different_searches_do_not_share_a_cached_answer()
    {
        _library.Respond(url => FakeOpenLibrary.BookPage(url, Books(url.Query.Contains("one") ? 1 : 2)));

        Assert.Equal(1, (await Read<SearchResponse>(await Get("title=one"))).TotalResults);
        Assert.Equal(2, (await Read<SearchResponse>(await Get("title=two"))).TotalResults);
    }

    public static TheoryData<string> TemporaryFailures => ["500", "503", "429", "no connection", "too slow"];

    [Theory]
    [MemberData(nameof(TemporaryFailures))]
    public async Task A_temporary_open_library_failure_goes_unnoticed(string failure)
    {
        var calls = 0;
        _library.Respond(url => ++calls < 3 ? Fail(failure) : FakeOpenLibrary.BookPage(url, Books(1)));

        Assert.Equal(HttpStatusCode.OK, (await Get("title=x")).StatusCode);
        Assert.Equal(3, calls);
    }

    [Theory]
    [InlineData("500", 3, "Our book source Open Library did not answer in time. Please try again in a moment, or make your search more specific.")]
    [InlineData("no connection", 3, "Our book source Open Library did not answer in time. Please try again in a moment, or make your search more specific.")]
    [InlineData("too slow", 3, "Our book source Open Library did not answer in time. Please try again in a moment, or make your search more specific.")]
    [InlineData("total time is up", 1, "Our book source Open Library did not answer in time. Please try again in a moment, or make your search more specific.")]
    [InlineData("not json", 1, "Our book source Open Library did not answer in time. Please try again in a moment, or make your search more specific.")]
    [InlineData("429", 3, "Too many people are searching right now. Please try again in a few seconds.")]
    [InlineData("403", 1, "We cannot get any books at the moment. Please try again later.")]
    public async Task A_lasting_open_library_failure_gives_a_clear_message_and_is_not_cached(string failure, int expectedCalls, string message)
    {
        _library.Respond(_ => Fail(failure));

        foreach (var path in new[] { "/api/books/search?title=x", "/api/books/1" })
        {
            _library.Requests.Clear();
            var response = await _client.GetAsync(path);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(message, (await Read<ProblemDetails>(response)).Detail);
            Assert.Equal(expectedCalls, _library.Requests.Count);
        }

        _library.RespondWithBooks(Books(1));
        Assert.Equal(HttpStatusCode.OK, (await Get("title=x")).StatusCode);
    }

    [Fact]
    public async Task No_books_after_a_very_long_wait_is_a_failure_and_is_not_cached()
    {
        // With 0 seconds, every answer took long enough for Open Library to have given up.
        await using var api = _fixture.CreateApi(("OpenLibrary:GivesUpAfterSeconds", "0"));
        var client = api.CreateLoggedInClient();

        api.Library.RespondWithBooks();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/books/search?title=x")).StatusCode);
        Assert.Equal(3, api.Library.Requests.Count);

        api.Library.RespondWithBooks(Books(1));
        Assert.Equal(1, (await Read<SearchResponse>(await client.GetAsync("/api/books/search?title=x"))).TotalResults);
    }

    [Fact]
    public async Task An_unexpected_error_does_not_show_technical_details()
    {
        _library.Respond(_ => throw new InvalidOperationException("secret detail"));

        var response = await Get("title=x");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Something went wrong on our side. Please try again in a moment.", body);
        Assert.DoesNotContain("secret detail", body);
    }

    [Fact]
    public async Task Book_requests_are_limited_per_user()
    {
        await using var api = _fixture.CreateApi(("RateLimits:BooksPerMinute", "3"));
        api.Library.RespondWithBooks(Books(1));
        var client = api.CreateLoggedInClient();
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/books/search?title=x")).StatusCode);

        foreach (var path in new[] { "/api/books/search?title=x", "/api/books/1" })
        {
            var response = await client.GetAsync(path);

            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
            var seconds = response.Headers.RetryAfter!.Delta!.Value.TotalSeconds;
            Assert.InRange(seconds, 1, 60);
            Assert.StartsWith($"You are going a bit too fast. Please try again in {seconds} second", (await Read<ProblemDetails>(response)).Detail);
        }

        Assert.Equal(HttpStatusCode.OK, (await api.CreateLoggedInClient().GetAsync("/api/books/search?title=x")).StatusCode);
    }

    [Fact]
    public async Task Open_library_gets_no_more_requests_per_second_than_it_allows()
    {
        await using var api = _fixture.CreateApi(("RateLimits:OpenLibraryPerSecond", "2"));
        api.Library.RespondWithBooks(Books(500));
        var client = api.CreateLoggedInClient();
        var started = Stopwatch.StartNew();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/books/search?title=x&limit=500")).StatusCode);

        // The first two requests go at once, and the other three take two more rounds.
        Assert.Equal(5, api.Library.Requests.Count);
        Assert.InRange(started.Elapsed.TotalSeconds, 1, 10);
    }

    [Fact]
    public async Task A_full_queue_for_open_library_is_explained()
    {
        await using var api = _fixture.CreateApi(("RateLimits:OpenLibraryPerSecond", "1"));
        api.Library.RespondWithBooks(Books(1));
        var client = api.CreateLoggedInClient();
        using var leave = new CancellationTokenSource();

        // One request goes through and 20 can wait, so the others are refused.
        var requests = Enumerable.Range(0, 30).Select(i => client.GetAsync($"/api/books/search?title={i}", leave.Token)).ToList();
        var refused = await await Task.WhenAny(requests.Select(async request =>
        {
            var response = await request;
            return response.StatusCode == HttpStatusCode.ServiceUnavailable ? response : await Task.Delay(Timeout.Infinite, leave.Token).ContinueWith(_ => response);
        }));

        Assert.Equal("Too many people are searching right now. Please try again in a few seconds.", (await Read<ProblemDetails>(refused)).Detail);
        await leave.CancelAsync();
    }

    [Theory]
    [InlineData("", "book-api/1.0")]
    [InlineData("me@example.org", "book-api/1.0 (me@example.org)")]
    public async Task Open_library_hears_how_to_contact_us_if_that_is_set(string contact, string expected)
    {
        await using var api = _fixture.CreateApi(("OpenLibrary:Contact", contact));
        api.Library.RespondWithBooks(Books(1));

        await api.CreateLoggedInClient().GetAsync("/api/books/search?title=x");

        Assert.Equal(expected, Assert.Single(api.Library.Requests).Headers.UserAgent.ToString());
    }

    [Theory]
    [InlineData("yearFrom=asdsadas", "YearFrom", "Year from must be a whole number.")]
    [InlineData("yearTo=2001.5", "YearTo", "Year to must be a whole number.")]
    [InlineData("genre=poetry&genre=nonsense", "Genre", "Choose genres from the list.")]
    [InlineData("originalLanguage=nonsense", "OriginalLanguage", "Choose a language from the list.")]
    [InlineData("minRating=good", "MinRating", "Min. rating must be a number.")]
    [InlineData("minVotes=many", "MinVotes", "Min. reviews must be a whole number.")]
    [InlineData("includeAdult=maybe", "IncludeAdult", "Include adult books must be true or false.")]
    [InlineData("limit=all", "Limit", "Limit must be a whole number.")]
    [InlineData("minRating=5.1", "MinRating", "Min. rating must be between 0 and 5.")]
    [InlineData("minVotes=-1", "MinVotes", "Min. reviews cannot be negative.")]
    [InlineData("limit=1001", "Limit", "You can show between 1 and 1000 books.")]
    [InlineData("page=0", "Page", "Page must be between 1 and 1000.")]
    [InlineData("pageSize=101", "PageSize", "You can show between 1 and 100 books per page.")]
    [InlineData("pageSize=many", "PageSize", "Books per page must be a whole number.")]
    [InlineData("sort=title", "Sort", "Sort must be recommended, rating, votes, newest or oldest.")]
    public async Task Wrong_search_input_is_explained(string query, string field, string message)
    {
        var response = await Get("title=x&" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([message], (await Read<ValidationProblemDetails>(response)).Errors[field]);
    }

    [Fact]
    public async Task Years_go_from_1000_to_the_current_year()
    {
        var thisYear = DateTime.UtcNow.Year;
        _library.RespondWithBooks(Books(1));

        Assert.Equal(HttpStatusCode.OK, (await Get($"yearFrom=1000&yearTo={thisYear}")).StatusCode);
        foreach (var year in new[] { 999, thisYear + 1 })
        {
            var errors = (await Read<ValidationProblemDetails>(await Get($"yearFrom={year}&yearTo={year}"))).Errors;
            Assert.Equal([$"Year from must be between 1000 and {thisYear}."], errors["YearFrom"]);
            Assert.Equal([$"Year to must be between 1000 and {thisYear}."], errors["YearTo"]);
        }
    }

    [Theory]
    [InlineData("""{"userName":"ab","password":"short"}""", "Username must be 3 to 32 characters long.", "Password must be 6 to 128 characters long.")]
    [InlineData("""{"userName":"has space","password":"A-good-password1"}""", "Username can only contain letters, digits, '.', '_' and '-'.")]
    [InlineData("{}", "Username is required.", "Password is required.")]
    public async Task Wrong_login_input_is_explained(string json, params string[] messages)
    {
        var response = await _client.PostAsync("/api/auth/register", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(messages, (await Read<ValidationProblemDetails>(response)).Errors.SelectMany(error => error.Value));
    }

    [Theory]
    [InlineData("not json", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("userName=demo", "text/plain", HttpStatusCode.UnsupportedMediaType)]
    public async Task An_unreadable_request_is_explained(string body, string contentType, HttpStatusCode status)
    {
        var response = await _client.PostAsync("/api/auth/login", new StringContent(body, Encoding.UTF8, contentType));

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(
            "The request could not be read. Send valid JSON, with the header Content-Type: application/json.",
            (await Read<ProblemDetails>(response)).Detail);
    }

    [Fact]
    public async Task Missing_login_and_unknown_address_are_explained()
    {
        Assert.Equal("This page does not exist.", (await Read<ProblemDetails>(await _client.GetAsync("/api/books/abc"))).Detail);
        Assert.Equal("Please log in first.", (await Read<ProblemDetails>(await _fixture.Api.CreateClient().GetAsync("/api/genres"))).Detail);
    }

    private Task<HttpResponseMessage> Get(string query) => _client.GetAsync($"/api/books/search?{query}");

    private static async Task<T> Read<T>(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<T>())!;

    private static FakeBook[] Books(int count) => BookTests.Books(count);

    private static HttpResponseMessage Fail(string failure) => failure switch
    {
        "no connection" => throw new HttpRequestException("Connection refused"),
        "too slow" => throw new TimeoutRejectedException(),
        "total time is up" => throw new TaskCanceledException("Timeout", new TimeoutException()),
        "not json" => new(HttpStatusCode.OK) { Content = new StringContent("<html>maintenance</html>") },
        _ => new((HttpStatusCode)int.Parse(failure))
    };
}
