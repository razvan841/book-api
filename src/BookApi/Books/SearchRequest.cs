using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace BookApi.Books;

public record SearchRequest(
    [StringLength(100, ErrorMessage = "Title can be at most {1} characters long.")] string? Title,
    [StringLength(100, ErrorMessage = "Author can be at most {1} characters long.")] string? Author,
    // Used instead of the name, because several people can have the same one.
    int? AuthorId,
    [BookYear(ErrorMessage = "Year from must be between {1} and {2}.")] int? YearFrom,
    [BookYear(ErrorMessage = "Year to must be between {1} and {2}.")] int? YearTo,
    [KnownGenres(ErrorMessage = "Choose genres from the list.")] string[]? Genre,
    [KnownLanguage(ErrorMessage = "Choose a language from the list.")] string? OriginalLanguage,
    [Range(0.0, 5.0, ErrorMessage = "Min. rating must be between {1} and {2}.")] double? MinRating,
    [Range(0, int.MaxValue, ErrorMessage = "Min. reviews cannot be negative.")] int? MinVotes,
    [AllowedValues(null, "recommended", "rating", "votes", "newest", "oldest", ErrorMessage = "Sort must be recommended, rating, votes, newest or oldest.")]
    string? Sort,
    bool IncludeAdult = false,
    [Range(1, SearchRequest.MaxLimit, ErrorMessage = "You can show between {1} and {2} books.")] int Limit = 100,
    [PageSize] int PageSize = Paging.DefaultSize,
    [Range(1, SearchRequest.MaxLimit, ErrorMessage = "Page must be between {1} and {2}.")] int Page = 1)
{
    public const int MaxLimit = 1000;

    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);

    public bool HasAuthor => AuthorId is not null || !string.IsNullOrWhiteSpace(Author);

    public bool IsEmpty =>
        !HasTitle && !HasAuthor && YearFrom is null && YearTo is null
        && Genre is not { Length: > 0 } && OriginalLanguage is null && MinRating is null && MinVotes is null;

    // Open Library applies every filter itself, except the minimum rating.
    public string ToQuery(int? authorId)
    {
        List<string> parts = [];
        if (HasTitle)
            parts.Add($"title:({SolrQuery.Words(Title!)})");
        if (authorId is not null)
            parts.Add($"author_key:(OL{authorId}A)");
        // Skips millions of books that nobody has on a list. Without this, Open Library needs 10 seconds and often gives up.
        if (!HasTitle && authorId is null)
            parts.Add("readinglog_count:[1 TO *]");
        if (YearFrom is not null || YearTo is not null)
            parts.Add($"first_publish_year:[{YearFrom ?? Book.FirstYear} TO {YearTo?.ToString(CultureInfo.InvariantCulture) ?? "*"}]");
        parts.AddRange((Genre ?? []).Distinct().Select(genre => SolrQuery.Subjects(Genres.SubjectsOf(genre))));
        if (OriginalLanguage is not null)
            parts.Add(Languages.QueryFor(OriginalLanguage));
        // Only books with a review have a rating.
        var minVotes = Math.Max(MinVotes ?? 0, MinRating > 0 ? 1 : 0);
        if (minVotes > 0)
            parts.Add($"ratings_count:[{minVotes} TO *]");
        if (!IncludeAdult)
            parts.Add($"NOT {SolrQuery.Subjects(Genres.AdultSubjects)}");
        return string.Join(" AND ", parts);
    }

    public bool AcceptsRating(Book book) => MinRating is null || book.Rating >= MinRating;
}

public class KnownGenresAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is not string[] genres || genres.All(Genres.Exists);
}

public class BookYearAttribute : ValidationAttribute
{
    // Looked up for every request, so the app does not even need a restart in the new year.
    private static int LastYear => DateTime.UtcNow.Year;

    public override bool IsValid(object? value) => value is not int year || (year >= Book.FirstYear && year <= LastYear);

    public override string FormatErrorMessage(string name) =>
        string.Format(CultureInfo.InvariantCulture, ErrorMessageString, name, Book.FirstYear, LastYear);
}
