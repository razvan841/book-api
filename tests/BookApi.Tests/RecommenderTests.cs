using System.Net;
using System.Net.Http.Json;
using BookApi.Books;

namespace BookApi.Tests;

[Collection("api")]
public class RecommenderTests(ApiFixture fixture) : IAsyncLifetime
{
    private const string Cooking = "A cook opens a restaurant.";
    // These two are about the same thing, without sharing a word that matters.
    private const string Space = "A crew of astronauts travels through space.";
    private const string AlsoSpace = "A spaceship flies to a distant planet.";

    private static readonly string[] Horror = ["horror"], AlsoHorror = ["horror_tales"], Comedy = ["humor"];

    private readonly FakeOpenLibrary _library = fixture.Api.Library;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        fixture.Api.ResetLibrary();
        _client = await fixture.Api.CreateRegisteredClientAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Without_feedback_the_reviews_decide_and_few_reviews_hardly_count()
    {
        _library.RespondWithBooks(
            new(1, Rating: 5, Votes: 2), new(2, Rating: 1, Votes: 2), new(3, Rating: 4.1, Votes: 500),
            new(4, Rating: 4.5, Votes: 500), new(5, Rating: 3, Votes: 500), new(6, Rating: 0, Votes: 0));

        Assert.Equal([4, 3, 1, 6, 2, 5], await Recommended());
        Assert.Single(_library.Requests);
    }

    // Books 1 and 2 only differ in one thing, and book 2 has it in common with the favorite, book 9.
    public static TheoryData<string, FakeBook, FakeBook, FakeBook> Features => new()
    {
        { "genre", Same(1) with { Subjects = Comedy }, Same(2) with { Subjects = Horror }, Same(9) with { Subjects = AlsoHorror } },
        { "description", Same(1) with { Description = Cooking }, Same(2) with { Description = Space }, Same(9) with { Description = AlsoSpace } },
        { "very long description", Same(1) with { Description = Cooking }, Same(2) with { Description = Space }, Same(9) with { Description = string.Concat(Enumerable.Repeat(AlsoSpace, 200)) } },
        { "title", Same(1) with { Title = "Paddington" }, Same(2) with { Title = "Batman Returns" }, Same(9) with { Title = "Batman" } },
        {
            "title before a very long description",
            Same(1) with { Title = "Paddington" }, Same(2) with { Title = "Batman Returns" },
            Same(9) with { Title = "Batman", Description = string.Concat(Enumerable.Repeat("The. ", 2000)) }
        }
    };

    [Theory]
    [MemberData(nameof(Features))]
    public async Task Every_feature_moves_similar_books_up(string feature, FakeBook different, FakeBook similar, FakeBook favorite)
    {
        _library.RespondWithBooks(different, similar, favorite with { Listed = false });
        Assert.Equal([1, 2], await Recommended());

        await Add(9, "favorite");

        Assert.True((await Recommended()).SequenceEqual([2, 1]), feature);
    }

    [Fact]
    public async Task All_feedback_takes_one_request_and_is_cached()
    {
        FakeBook[] favorites = [.. Enumerable.Range(1_000_000, 60).Select(id => Same(id) with { Subjects = Horror, Listed = false })];
        _library.RespondWithBooks([Same(1) with { Subjects = Comedy }, Same(2) with { Subjects = Horror }, .. favorites]);
        foreach (var favorite in favorites)
            await Add(favorite.Id, "favorite");
        _library.Requests.Clear();

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal([2, 1], await Recommended());
            Assert.Equal(2, _library.Requests.Count);
        }
    }

    [Theory]
    [InlineData("like", "to-read", new[] { 1, 2 })]
    [InlineData("like", "favorite", new[] { 2, 1 })]
    [InlineData("dislike", "to-read", new[] { 2, 1 })]
    public async Task Stronger_feedback_counts_more(string aboutHorror, string aboutComedy, int[] expected)
    {
        _library.RespondWithBooks(
            Same(1) with { Subjects = Horror }, Same(2) with { Subjects = Comedy },
            Same(8) with { Subjects = Horror, Listed = false }, Same(9) with { Subjects = Comedy, Listed = false });
        await Add(8, aboutHorror);
        await Add(9, aboutComedy);

        Assert.Equal(expected, await Recommended());
    }

    [Fact]
    public async Task Taste_counts_more_when_there_is_more_feedback()
    {
        FakeBook[] favorites = [.. Enumerable.Range(10, 12).Select(id => Same(id) with { Subjects = Horror, Listed = false })];
        _library.RespondWithBooks(
            [Same(1) with { Subjects = Comedy, Rating = 4.8, Votes = 50000 }, Same(2) with { Subjects = Horror, Rating = 3, Votes = 50000 }, .. favorites]);

        await Add(10, "favorite");
        Assert.Equal([1, 2], await Recommended());

        foreach (var favorite in favorites)
            await Add(favorite.Id, "favorite");
        Assert.Equal([2, 1], await Recommended());
    }

    [Fact]
    public async Task Reviews_always_keep_some_influence()
    {
        // With 60 favorites, taste would count for 92% and put the badly reviewed book first. It stops at 80%.
        FakeBook[] favorites = [.. Enumerable.Range(10, 60).Select(id => Same(id) with { Title = "Batman", Subjects = Horror, Listed = false })];
        _library.RespondWithBooks(
            [Same(1) with { Title = "Superman", Subjects = Horror, Rating = 5, Votes = 50000 }, Same(2) with { Title = "Batman", Subjects = Horror, Rating = 1, Votes = 50000 }, .. favorites]);

        foreach (var favorite in favorites)
            await Add(favorite.Id, "favorite");

        Assert.Equal([1, 2], await Recommended());
    }

    [Fact]
    public async Task Recommendations_are_personal()
    {
        _library.RespondWithBooks(
            Same(1) with { Subjects = Comedy }, Same(2) with { Subjects = Horror }, Same(9) with { Subjects = Horror, Listed = false });
        await Add(9, "favorite");
        var other = await fixture.Api.CreateRegisteredClientAsync();

        Assert.Equal([2, 1], await Recommended());
        Assert.Equal([1, 2], await Recommended(other));
    }

    [Fact]
    public async Task Feedback_on_a_book_that_open_library_removed_is_ignored()
    {
        _library.RespondWithBooks(Same(1) with { Subjects = Horror }, Same(9) with { Subjects = Horror, Listed = false });
        await Add(9, "favorite");

        fixture.Api.ResetLibrary();
        _library.RespondWithBooks(Same(1) with { Subjects = Horror }, Same(2) with { Subjects = Comedy, Rating = 4.5 });

        Assert.Equal([2, 1], await Recommended());
    }

    private static FakeBook Same(int id) => new(id, Title: "", Description: "");

    private async Task Add(int book, string type) =>
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsync($"/api/books/{book}/{type}", null)).StatusCode);

    private async Task<IEnumerable<int>> Recommended(HttpClient? client = null) =>
        (await (client ?? _client).GetFromJsonAsync<SearchResponse>("/api/books/search?minVotes=0&sort=recommended"))!.Results.Select(book => book.Id);
}
