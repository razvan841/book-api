using System.Net;
using System.Net.Http.Json;
using BookApi.Books;
using BookApi.Interactions;
using Microsoft.AspNetCore.Mvc;

namespace BookApi.Tests;

[Collection("api")]
public class InteractionTests(ApiFixture fixture) : IAsyncLifetime
{
    private const int MissingBook = 404;

    private static readonly FakeBook[] Library = BookTests.Books(50);

    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        fixture.Api.ResetLibrary();
        fixture.Api.Library.RespondWithBooks(Library);
        _client = await fixture.Api.CreateRegisteredClientAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("PUT", "/api/books/1/like")]
    [InlineData("DELETE", "/api/books/1/like")]
    [InlineData("GET", "/api/me/books/like")]
    public async Task Interactions_need_a_login(string method, string path)
    {
        _client.DefaultRequestHeaders.Authorization = null;

        var response = await _client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("like")]
    [InlineData("dislike")]
    [InlineData("to-read")]
    [InlineData("favorite")]
    public async Task An_interaction_can_be_added_and_removed_and_repeating_that_is_harmless(string type)
    {
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal([type], await Add(1, type));
            Assert.Equal([type], await Interactions(1));
            Assert.Equal([1], Ids(await List(type)));
        }

        for (var i = 0; i < 2; i++)
        {
            Assert.Empty(await Remove(1, type));
            Assert.Empty(await Interactions(1));
            Assert.Empty((await List(type)).Results);
        }
    }

    [Theory]
    [InlineData("like dislike", "dislike")]
    [InlineData("favorite dislike", "dislike")]
    [InlineData("like favorite to-read dislike", "dislike to-read")]
    [InlineData("dislike like", "like")]
    [InlineData("dislike to-read favorite", "favorite to-read")]
    [InlineData("like to-read favorite", "favorite like to-read")]
    public async Task Opposites_replace_each_other(string added, string expected)
    {
        await Add(2, "like");
        string[] left = [];
        foreach (var type in added.Split(' '))
            left = await Add(1, type);

        Assert.Equal(expected.Split(' '), left);
        Assert.Equal(left, await Interactions(1));
        Assert.Equal(["like"], await Interactions(2));
    }

    [Fact]
    public async Task Simultaneous_requests_never_store_opposites()
    {
        for (var book = 1; book <= 20; book++)
        {
            string[] types = ["like", "dislike", "favorite", "like", "dislike"];
            var responses = await Task.WhenAll(types.Select(type => _client.PutAsync($"/api/books/{book}/{type}", null)));

            Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            var stored = await Interactions(book);
            Assert.True(stored is ["dislike"] || (stored.Length > 0 && !stored.Contains("dislike")), string.Join(", ", stored));
        }
    }

    [Fact]
    public async Task Users_only_see_and_change_their_own_interactions()
    {
        await Add(1, "like");
        var other = await fixture.Api.CreateRegisteredClientAsync();

        Assert.Empty((await other.GetFromJsonAsync<BookDetails>("/api/books/1"))!.Interactions);
        Assert.Empty((await other.GetFromJsonAsync<BookListResponse>("/api/me/books/like"))!.Results);
        await other.DeleteAsync("/api/books/1/like");
        await other.PutAsync("/api/books/1/dislike", null);

        Assert.Equal(["like"], await Interactions(1));
    }

    [Fact]
    public async Task A_list_shows_the_last_added_book_first_in_pages_of_20()
    {
        for (var book = 1; book <= 21; book++)
            await Add(book, "to-read");
        await Add(5, "to-read");

        var first = await List("to-read");
        var second = await List("to-read?page=2");
        var third = await List("to-read?page=3");

        Assert.Equal(Enumerable.Range(2, 20).Reverse(), Ids(first));
        Assert.Equal([1], Ids(second));
        Assert.Empty(third.Results);
        Assert.All([first, second, third], list => Assert.Equal((2, 21), (list.TotalPages, list.TotalResults)));
        Assert.Equal([1, 2, 3], new[] { first, second, third }.Select(list => list.Page));
    }

    [Fact]
    public async Task The_page_size_of_a_list_can_be_chosen()
    {
        for (var book = 1; book <= 21; book++)
            await Add(book, "like");

        var small = await List("like?page=3&pageSize=10");
        var large = await List("like?pageSize=100");

        Assert.Equal([1], Ids(small));
        Assert.Equal(3, small.TotalPages);
        Assert.Equal(Enumerable.Range(1, 21).Reverse(), Ids(large));
        Assert.Equal(1, large.TotalPages);
    }

    [Fact]
    public async Task A_list_has_everything_the_page_shows()
    {
        await Add(1, "favorite");

        var book = Assert.Single((await List("favorite")).Results);

        Assert.Equal(("Book 1", 2000, "Description 1", "An Author"), (book.Title, book.Year, book.Description, book.Authors[0].Name));
        Assert.Equal((3.0, 1, "https://covers.openlibrary.org/b/id/7-M.jpg"), (book.Rating, book.VoteCount, book.CoverUrl));
    }

    [Fact]
    public async Task A_list_leaves_out_books_that_open_library_removed()
    {
        await Add(1, "like");
        await Add(2, "like");
        fixture.Api.ResetLibrary();
        fixture.Api.Library.RespondWithBooks(Library[0], Library[2]);

        Assert.Equal([1], Ids(await List("like")));
    }

    [Fact]
    public async Task An_unknown_book_is_not_found()
    {
        var response = await _client.PutAsync($"/api/books/{MissingBook}/like", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("This book does not exist.", (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Empty((await List("like")).Results);
    }

    [Theory]
    [InlineData("PUT", "/api/books/1/love", "type", "Choose like, dislike, to-read or favorite.")]
    [InlineData("DELETE", "/api/books/1/love", "type", "Choose like, dislike, to-read or favorite.")]
    [InlineData("GET", "/api/me/books/love", "type", "Choose like, dislike, to-read or favorite.")]
    [InlineData("GET", "/api/me/books/like?pageSize=0", "pageSize", "You can show between 1 and 100 books per page.")]
    [InlineData("GET", "/api/me/books/like?pageSize=many", "pageSize", "Books per page must be a whole number.")]
    [InlineData("GET", "/api/me/books/like?page=0", "page", "Page must be between 1 and 10000.")]
    [InlineData("GET", "/api/me/books/like?page=10001", "page", "Page must be between 1 and 10000.")]
    [InlineData("GET", "/api/me/books/like?page=two", "page", "Page must be a whole number.")]
    public async Task Wrong_input_is_explained(string method, string path, string field, string message)
    {
        var response = await _client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([message], (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors[field]);
    }

    // For example after the database was emptied, while the browser still has a token.
    [Fact]
    public async Task A_user_that_no_longer_exists_has_to_log_in_again()
    {
        var response = await fixture.Api.CreateLoggedInClient().PutAsync("/api/books/1/like", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Interactions_count_towards_the_request_limit()
    {
        await using var api = fixture.CreateApi(("RateLimits:BooksPerMinute", "1"));
        api.Library.RespondWithBooks(Library);
        var client = await api.CreateRegisteredClientAsync();

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/books/1/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PutAsync("/api/books/1/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.DeleteAsync("/api/books/1/like")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/me/books/like")).StatusCode);
    }

    private async Task<string[]> Add(int book, string type) => await Read(await _client.PutAsync($"/api/books/{book}/{type}", null));

    private async Task<string[]> Remove(int book, string type) => await Read(await _client.DeleteAsync($"/api/books/{book}/{type}"));

    private static async Task<string[]> Read(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<string[]>())!;
    }

    private async Task<string[]> Interactions(int book) =>
        (await _client.GetFromJsonAsync<BookDetails>($"/api/books/{book}"))!.Interactions;

    private async Task<BookListResponse> List(string typeAndPage) =>
        (await _client.GetFromJsonAsync<BookListResponse>($"/api/me/books/{typeAndPage}"))!;

    private static IEnumerable<int> Ids(BookListResponse list) => list.Results.Select(book => book.Id);
}
