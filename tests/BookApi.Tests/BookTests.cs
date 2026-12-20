using System.Net;
using System.Net.Http.Json;
using System.Text;
using BookApi.Books;
using Microsoft.AspNetCore.Mvc;

namespace BookApi.Tests;

[Collection("api")]
public class BookTests
{
    private const string NotAdult =
        "NOT subject_key:(\"fiction_erotica\" OR \"fiction_romance_erotica\" OR \"fiction_romance_erotic\" OR \"erotic_stories\" OR \"bdsm\" OR \"smut\")";

    private readonly FakeOpenLibrary _library;
    private readonly HttpClient _client;

    public BookTests(ApiFixture fixture)
    {
        fixture.Api.ResetLibrary();
        _library = fixture.Api.Library;
        _client = fixture.Api.CreateLoggedInClient();
    }

    [Theory]
    [InlineData("/api/books/search?title=dune")]
    [InlineData("/api/books/1")]
    [InlineData("/api/genres")]
    [InlineData("/api/languages")]
    public async Task Book_endpoints_need_a_login(string path)
    {
        _client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync(path)).StatusCode);
        Assert.Empty(_library.Requests);
    }

    [Theory]
    [InlineData("title=dune", "title:(dune)")]
    [InlineData("title=dune&yearFrom=1990&yearTo=1999", "title:(dune) AND first_publish_year:[1990 TO 1999]")]
    [InlineData("yearFrom=1990", "readinglog_count:[1 TO *] AND first_publish_year:[1990 TO *]")]
    [InlineData("yearTo=1990", "readinglog_count:[1 TO *] AND first_publish_year:[1000 TO 1990]")]
    [InlineData("minVotes=10", "readinglog_count:[1 TO *] AND ratings_count:[10 TO *]")]
    [InlineData("minVotes=0", "readinglog_count:[1 TO *]")]
    [InlineData("minRating=4", "readinglog_count:[1 TO *] AND ratings_count:[1 TO *]")]
    [InlineData("minRating=4&minVotes=10", "readinglog_count:[1 TO *] AND ratings_count:[10 TO *]")]
    [InlineData("genre=poetry", "readinglog_count:[1 TO *] AND subject_key:(\"poetry\")")]
    [InlineData("genre=poetry&genre=music&genre=poetry", "readinglog_count:[1 TO *] AND subject_key:(\"poetry\") AND subject_key:(\"music\" OR \"musicians\")")]
    [InlineData("authorId=5&genre=poetry", "author_key:(OL5A) AND subject_key:(\"poetry\")")]
    [InlineData("originalLanguage=rum", "readinglog_count:[1 TO *] AND ((lcc:[PC-0800 TO PC-0873} AND NOT lcc:([PR-2750 TO PR-3113} OR [PS-2380 TO PS-2389})) OR (work.language:rum AND NOT work.language:(eng OR fre OR ger OR spa OR ita)))")]
    [InlineData("authorId=5&originalLanguage=fre", "author_key:(OL5A) AND ((lcc:[PQ-0001 TO PQ-4001} AND NOT lcc:([PR-2750 TO PR-3113} OR [PS-2380 TO PS-2389})) OR (work.language:fre AND NOT work.language:(eng OR ger OR spa OR ita)))")]
    [InlineData("author=frank%20herbert&title=dune", "title:(dune) AND author_key:(OL5A)")]
    public async Task Open_library_applies_the_filters(string search, string expected)
    {
        _library.RespondWithLibrary([new(1, Rating: 5)], [new(5, "Frank Herbert")]);

        Assert.Equal([1], Ids(await Search(search)));
        Assert.Equal($"{expected} AND {NotAdult}", _library.LastQuery);

        await Search(search + "&includeAdult=true");
        Assert.Equal(expected, _library.LastQuery);
    }

    [Theory]
    [InlineData("title=dune", null)]
    [InlineData("genre=poetry", "readinglog")]
    [InlineData("authorId=5", "readinglog")]
    public async Task Without_a_title_the_most_read_books_come_first(string search, string? sort)
    {
        _library.RespondWithLibrary([new(1)], [new(5, "Frank Herbert")]);

        await Search(search);

        var request = _library.Requests.Last();
        Assert.Equal("https://openlibrary.org/search.json", request.RequestUri!.GetLeftPart(UriPartial.Path));
        Assert.Equal(sort, FakeOpenLibrary.Parameters(request.RequestUri).GetValueOrDefault("sort"));
    }

    [Theory]
    [InlineData("Tom & Jerry?page=9", "tom jerry page 9")]
    [InlineData("the philosopher’s stone", "the philosopher's stone")]
    [InlineData("War AND Peace OR NOT", "war and peace or not")]
    [InlineData("x) OR key:(/works/OL1W", "x or key works ol1w")]
    [InlineData("\"catch-22\" [*]", "catch 22")]
    [InlineData("三体", "三体")]
    public async Task A_title_is_only_ever_searched_as_text(string title, string expected)
    {
        _library.RespondWithBooks();

        await Search("includeAdult=true&title=" + Uri.EscapeDataString(title));

        Assert.Equal($"title:({expected})", _library.LastQuery);
    }

    [Theory]
    [InlineData("", "Search", "Fill in at least one search field.")]
    [InlineData("title=&author=", "Search", "Fill in at least one search field.")]
    [InlineData("title=%20&author=%20", "Search", "Fill in at least one search field.")]
    [InlineData("includeAdult=true&limit=50&page=2", "Search", "Fill in at least one search field.")]
    [InlineData("title=...", "Title", "Title must contain a letter or a digit.")]
    [InlineData("author=...", "Author", "No author named \"...\" was found.")]
    public async Task An_empty_search_is_rejected_without_calling_open_library(string query, string field, string message)
    {
        var response = await _client.GetAsync($"/api/books/search?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([message], (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors[field]);
        Assert.Empty(_library.Requests);
    }

    [Fact]
    public async Task Books_are_formatted_for_presentation()
    {
        _library.Respond(_ => Json("""
            {
              "numFound": 1,
              "docs": [{
                "key": "/works/OL893414W", "title": "Dune", "subtitle": "A novel", "first_publish_year": 1965, "cover_i": 11481354,
                "description": "A desert planet.", "number_of_pages_median": 605, "ratings_average": 4.32563, "ratings_count": 476,
                "author_key": ["OL79034A", "OL2A"], "author_name": ["Frank Herbert", "Someone Else"],
                "subject_key": ["fiction", "science_fiction", "science-fiction", "ecology", "fantasy_fiction"]
              }]
            }
            """));

        var book = (await _client.GetFromJsonAsync<BookDetails>("/api/books/893414"))!.Book;

        Assert.Equal("key:(/works/OL893414W)", _library.LastQuery);
        Assert.Equal((893414, "Dune", "A novel", 1965, "A desert planet."), (book.Id, book.Title, book.Subtitle, book.Year, book.Description));
        Assert.Equal((605, 4.32563, 476), (book.Pages, book.Rating, book.VoteCount));
        Assert.Equal("https://covers.openlibrary.org/b/id/11481354-M.jpg", book.CoverUrl);
        Assert.Equal([new(79034, "Frank Herbert"), new(2, "Someone Else")], book.Authors);
        Assert.Equal(["Fantasy", "Science Fiction"], book.Genres);
    }

    [Fact]
    public async Task Books_cope_with_missing_and_strange_information()
    {
        _library.Respond(_ => Json("""
            { "numFound": 3, "docs": [
              { "key": "/works/OL1W", "title": "Unknown" },
              { "key": "/works/OL2M", "title": "An edition instead of a book" },
              { "key": "/works/OL3W", "title": "Strange", "first_publish_year": 0, "cover_i": -1, "number_of_pages_median": 0, "description": " " }
            ] }
            """));

        var books = (await Search("title=x")).Results;

        Assert.Equal([1, 3], books.Select(book => book.Id));
        Assert.All(books, book =>
        {
            Assert.Equal((null, null, null, null), (book.Year, book.CoverUrl, book.Pages, book.Description));
            Assert.Equal((0, 0), (book.Rating, book.VoteCount));
            Assert.Empty(book.Authors);
            Assert.Empty(book.Genres);
        });
    }

    [Theory]
    [InlineData("三体", "The Three-Body Problem", "eng", "The Three-Body Problem")]
    [InlineData("L’étranger", "The Stranger", "eng", "The Stranger")]
    [InlineData("三体", "Les trois corps", "fre", "三体")]
    [InlineData("Slaughterhouse-Five", "Monarch Notes", "eng", "Slaughterhouse-Five")]
    [InlineData("The Assassin’s Blade", "Throne of Glass", "eng", "The Assassin’s Blade")]
    public void Only_titles_with_other_letters_get_the_title_of_an_english_edition(string title, string edition, string language, string expected)
    {
        var book = new OpenLibraryBook(
            "/works/OL1W", title, null, null, null, null, null, null, null, null, null, null, new(1, [new(edition, [language])]));

        Assert.Equal(expected, OpenLibraryFormat.Title(book));
        Assert.Equal(title, OpenLibraryFormat.Title(book with { Editions = null }));
    }

    [Theory]
    [InlineData("A pig.\r\n\r\n\r\n----------\r\nAlso contained in:\r\n[Novels](https://openlibrary.org/works/OL483326W)", "A pig.")]
    [InlineData("A wizard.\r\n\r\n[Source][1]\r\n\r\n\r\n  [1]: https://example.com/a_b", "A wizard.")]
    [InlineData("A whale. ([source](https://example.com))", "A whale.")]
    [InlineData("Followed by: [***A Clash of Kings***][1]\r\n\r\n[1]: https://example.com", "Followed by: A Clash of Kings")]
    [InlineData("**Bold** by <a href=\"https://example.com\">someone</a>, 3 < 4 [sic]", "Bold by someone, 3 < 4 [sic]")]
    [InlineData("One.\n\n\n\nTwo.\nThree.", "One.\n\nTwo.\nThree.")]
    [InlineData("A dog.\r\n\r\n----------\r\n###German-language description:\r\nEin Hund.", "A dog.")]
    [InlineData("His side.\r\n\r\n---\r\n\r\nHer side.", "His side.\n\n---\n\nHer side.")]
    [InlineData("---\nOnly this", "---\nOnly this")]
    [InlineData("[1]: https://example.com", null)]
    [InlineData(null, null)]
    public void Descriptions_become_plain_text(string? markdown, string? expected) =>
        Assert.Equal(expected, OpenLibraryFormat.Description(markdown));

    [Fact]
    public async Task Every_genre_can_be_searched_and_is_recognized_again()
    {
        var genres = (await _client.GetFromJsonAsync<Genre[]>("/api/genres"))!;
        _library.RespondWithBooks(new FakeBook(1));

        Assert.Equal(genres.Select(genre => genre.Name).Order(StringComparer.Ordinal), genres.Select(genre => genre.Name));
        foreach (var genre in genres)
        {
            await Search($"genre={genre.Id}");
            foreach (var subject in Genres.SubjectsOf(genre.Id))
            {
                Assert.Contains($"\"{subject}\"", _library.LastQuery);
                Assert.Equal([genre.Name], Genres.NamesOf([subject]));
            }
        }
    }

    [Fact]
    public async Task Every_language_can_be_searched()
    {
        var languages = (await _client.GetFromJsonAsync<Language[]>("/api/languages"))!;
        _library.RespondWithBooks(new FakeBook(1));

        Assert.Equal(languages.Select(language => language.Name).Order(StringComparer.Ordinal), languages.Select(language => language.Name));
        foreach (var language in languages)
        {
            Assert.Equal([1], Ids(await Search($"originalLanguage={language.Id}")));
            Assert.Contains($"work.language:{language.Id} AND NOT", _library.LastQuery);
        }
    }

    [Fact]
    public async Task English_leaves_out_the_literature_of_every_other_language()
    {
        _library.RespondWithBooks(new FakeBook(1));

        await Search("originalLanguage=eng&includeAdult=true");

        Assert.StartsWith("readinglog_count:[1 TO *] AND (work.language:eng AND NOT (lcc:([PA-3051 TO PA-4506} OR ", _library.LastQuery);
        Assert.EndsWith("} OR [PG-3900 TO PG-3988}) AND NOT lcc:([PR-2750 TO PR-3113} OR [PS-2380 TO PS-2389})))", _library.LastQuery);
        Assert.Equal(Languages.All.Length - 1, _library.LastQuery.Split(" AND NOT lcc:")[0].Split(" TO P").Length - 1);
    }

    [Theory]
    [InlineData("", new[] { 1, 2, 3, 4 })]
    [InlineData("&sort=rating", new[] { 3, 4, 1, 2 })]
    [InlineData("&sort=votes", new[] { 2, 4, 1, 3 })]
    [InlineData("&sort=newest", new[] { 3, 1, 4, 2 })]
    [InlineData("&sort=oldest", new[] { 4, 1, 3, 2 })]
    public async Task Results_can_be_sorted(string sort, int[] expected)
    {
        _library.RespondWithBooks(
            new(1, Rating: 4, Votes: 20, Year: 2005), new(2, Rating: 3.9, Votes: 500, Year: null),
            new(3, Rating: 5, Votes: 1, Year: 2006), new(4, Rating: 4, Votes: 30, Year: 1999));

        Assert.Equal(expected, Ids(await Search("title=x" + sort)));
    }

    [Fact]
    public async Task Sorting_covers_all_pages()
    {
        _library.RespondWithBooks(Books(30));

        Assert.Equal(Enumerable.Range(1, 10).Reverse(), Ids(await Search("title=x&sort=votes&page=2")));
    }

    [Theory]
    [InlineData("0", new[] { 1, 2, 3 })]
    [InlineData("3.5", new[] { 1, 2 })]
    [InlineData("3.6", new[] { 2 })]
    [InlineData("5", new int[0])]
    public async Task The_minimum_rating_is_applied_here(string minRating, int[] expected)
    {
        _library.RespondWithBooks(new(1, Rating: 3.5), new(2, Rating: 4.9), new(3, Rating: 0, Votes: 0));

        var response = await Search("title=x&minRating=" + minRating);

        Assert.Equal(expected, Ids(response));
        Assert.Equal((expected.Length, expected.Length), (response.TotalResults, response.TotalMatches));
    }

    [Fact]
    public async Task Results_come_in_pages_of_20_after_filtering()
    {
        _library.RespondWithBooks([.. Books(600).Select(book => book with { Rating = book.Id % 2 == 0 ? 5 : 1 })]);

        var last = await Search("title=x&minRating=4&limit=50&page=3");

        Assert.Equal(Enumerable.Range(41, 10).Select(i => i * 2), Ids(last));
        Assert.Equal((3, 3, 50), (last.Page, last.TotalPages, last.TotalResults));
    }

    [Theory]
    [InlineData("", 20, 5)]
    [InlineData("&pageSize=10", 10, 9)]
    [InlineData("&pageSize=50", 50, 2)]
    [InlineData("&pageSize=100", 85, 1)]
    public async Task The_page_size_can_be_chosen(string pageSize, int onFirstPage, int totalPages)
    {
        _library.RespondWithBooks(Books(85));

        var first = await Search("title=x" + pageSize);
        var last = await Search($"title=x&page={totalPages}{pageSize}");

        Assert.Equal(Enumerable.Range(1, onFirstPage), Ids(first));
        Assert.Equal((totalPages, 85), (first.TotalPages, first.TotalResults));
        Assert.Equal(85, Ids(last).Last());
        Assert.Single(_library.Requests);
    }

    // There are 2500 books on 25 pages, and only the last ones of every page have a good rating.
    [Theory]
    [InlineData(50, 100, null, 2)]
    [InlineData(20, 100, null, 5)]
    [InlineData(5, 50, null, 10)]
    [InlineData(0, 0, null, 10)]
    public async Task A_minimum_rating_loads_pages_until_there_are_enough_books_but_at_most_10(int goodPerPage, int shown, int? total, int expectedCalls)
    {
        _library.RespondWithBooks([.. Books(2500).Select(book => book with { Rating = (book.Id - 1) % 100 >= 100 - goodPerPage ? 5 : 1 })]);

        var response = await Search("title=x&minRating=4");

        Assert.Equal((shown, total), (response.TotalResults, response.TotalMatches));
        Assert.Equal(expectedCalls, _library.Requests.Count);
    }

    [Theory]
    [InlineData("title=x", 1, 100)]
    [InlineData("title=x&limit=1", 1, 1)]
    [InlineData("title=x&limit=101", 2, 101)]
    [InlineData("title=x&limit=1000", 10, 1000)]
    [InlineData("yearFrom=1990&limit=200", 2, 200)]
    public async Task The_limit_decides_how_many_books_are_shown(string query, int expectedCalls, int expectedBooks)
    {
        _library.RespondWithBooks(Books(1200));

        var response = await Search(query);

        Assert.Equal((expectedBooks, 1200), (response.TotalResults, response.TotalMatches));
        Assert.Equal(
            Enumerable.Range(1, expectedCalls),
            _library.Requests.Select(request => int.Parse(FakeOpenLibrary.Parameters(request.RequestUri!)["page"])).Order());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 1)]
    [InlineData(101, 2)]
    public async Task Search_only_requests_pages_that_exist(int books, int expectedCalls)
    {
        _library.RespondWithBooks(Books(books));

        Assert.Equal(books, (await Search("title=x&limit=500")).TotalResults);
        Assert.Equal(expectedCalls, _library.Requests.Count);
    }

    [Fact]
    public async Task Repeated_books_are_replaced_with_books_from_the_next_page()
    {
        // Page 2 repeats five books of page 1, so two pages only hold 195 different books.
        _library.RespondWithBooks([.. Books(100), .. Books(5), .. Books(400)[100..]]);

        var response = await Search("title=x&limit=200");

        Assert.Equal(200, response.TotalResults);
        Assert.Equal(3, _library.Requests.Count);
    }

    [Theory]
    [InlineData(200, 100, 100)]
    [InlineData(50, 50, 150)]
    public async Task The_total_is_exact_once_everything_is_loaded(int limit, int shown, int total)
    {
        _library.RespondWithBooks([.. Books(100), .. Books(50)]);

        var response = await Search($"title=x&limit={limit}");

        Assert.Equal((shown, total), (response.TotalResults, response.TotalMatches));
    }

    private static readonly FakeAuthor[] Tolkiens =
    [
        new(1, "Christopher Tolkien", Books: 43, Readers: 2286, TopBook: "The Silmarillion"),
        new(2, "J.R.R. Tolkien", Books: 346, Readers: 16495, TopBook: "The Hobbit"),
        new(3, "Simon Tolkien", Books: 14, Readers: 6),
        new(4, "J.R.R. Tolkien", Books: 2, Readers: 0),
        new(5, "Without Books Tolkien", Books: 0, Readers: 9000)
    ];

    [Theory]
    [InlineData("author=tolkien")]
    [InlineData("author=tolkien&title=x&yearFrom=1990&genre=poetry&minRating=1&minVotes=1&sort=rating")]
    public async Task A_name_that_fits_several_authors_asks_who_is_meant(string query)
    {
        _library.RespondWithAuthors(Tolkiens);

        var response = await Search(query);

        // Hardly anyone reads the other three.
        Assert.Equal([new(2, "J.R.R. Tolkien", 346, "The Hobbit"), new(1, "Christopher Tolkien", 43, "The Silmarillion")], response.AuthorChoices);
        Assert.Empty(response.Results);
        Assert.Null(response.Author);
        Assert.Single(_library.Requests);
    }

    [Theory]
    [InlineData("author=christopher%20tolkien", 1, "Christopher Tolkien")]
    [InlineData("author=simon%20tolkien", 3, "Simon Tolkien")]
    [InlineData("author=tolkien&authorId=4", 4, "J.R.R. Tolkien")]
    [InlineData("authorId=2", 2, "J.R.R. Tolkien")]
    public async Task Nobody_is_asked_when_the_author_is_known(string query, int id, string name)
    {
        _library.RespondWithAuthors(Tolkiens);

        var response = await Search(query);

        Assert.Empty(response.AuthorChoices);
        Assert.Equal(name, response.Author);
        Assert.StartsWith($"author_key:(OL{id}A)", _library.LastQuery);
    }

    [Fact]
    public async Task A_full_name_comes_before_a_more_famous_similar_name()
    {
        _library.RespondWithAuthors(new(1, "Michael Jordan Smith", Readers: 90000), new(2, "Michael Jordan", Readers: 50), new(3, "Michael Jordan", Readers: 0));

        Assert.Equal([2, 1], (await Search("author=michael%20jordan")).AuthorChoices.Select(author => author.Id));
        Assert.Equal("Michael Jordan Smith", (await Search("author=jordan")).Author);
    }

    [Theory]
    [InlineData("author=nobody", "No author named \"nobody\" was found.")]
    [InlineData("author=without%20books", "No author named \"without books\" was found.")]
    [InlineData("authorId=99", "No author named \"99\" was found.")]
    public async Task An_unknown_author_gives_a_clear_message(string query, string message)
    {
        _library.RespondWithAuthors(Tolkiens);

        var response = await _client.GetAsync($"/api/books/search?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([message], (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["Author"]);
    }

    [Theory]
    [InlineData("yearFrom=abc")]
    [InlineData("yearFrom=999")]
    [InlineData("yearTo=3000")]
    [InlineData("yearFrom=2001&yearTo=2000")]
    [InlineData("genre=27")]
    [InlineData("genre=poetry&genre=nonsense")]
    [InlineData("genre=")]
    [InlineData("originalLanguage=romanian")]
    [InlineData("originalLanguage=rum) OR key:(x")]
    [InlineData("originalLanguage=")]
    [InlineData("authorId=abc")]
    [InlineData("sort=title")]
    [InlineData("minRating=-0.1")]
    [InlineData("minRating=5.1")]
    [InlineData("minRating=NaN")]
    [InlineData("minVotes=-1")]
    [InlineData("includeAdult=maybe")]
    [InlineData("limit=0")]
    [InlineData("limit=1001")]
    [InlineData("page=0")]
    [InlineData("page=1001")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task Invalid_search_is_rejected_without_calling_open_library(string query)
    {
        var response = await _client.GetAsync($"/api/books/search?title=x&{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(_library.Requests);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("author")]
    public async Task Overlong_text_is_rejected(string parameter)
    {
        var response = await _client.GetAsync($"/api/books/search?{parameter}={new string('x', 101)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_library.Requests);
    }

    [Fact]
    public async Task Unknown_book_is_not_found()
    {
        _library.RespondWithBooks();

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/books/1")).StatusCode);
    }

    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/book.html", "text/html")]
    [InlineData("/my-books.html", "text/html")]
    [InlineData("/common.js", "text/javascript")]
    [InlineData("/app.js", "text/javascript")]
    [InlineData("/book.js", "text/javascript")]
    [InlineData("/my-books.js", "text/javascript")]
    public async Task The_pages_themselves_are_public_and_never_outdated(string path, string contentType)
    {
        _client.DefaultRequestHeaders.Authorization = null;

        var response = await _client.GetAsync(path);

        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
    }

    private async Task<SearchResponse> Search(string query) =>
        (await _client.GetFromJsonAsync<SearchResponse>($"/api/books/search?{query}"))!;

    private static IEnumerable<int> Ids(SearchResponse response) => response.Results.Select(book => book.Id);

    // Their number of reviews is the same as their ID.
    public static FakeBook[] Books(int count) => [.. Enumerable.Range(1, count).Select(id => new FakeBook(id, Votes: id))];

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
