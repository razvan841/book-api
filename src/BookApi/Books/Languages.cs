using System.ComponentModel.DataAnnotations;

namespace BookApi.Books;

// The ID is the code that Open Library uses.
public record Language(string Id, string Name);

// Open Library does not know the original language of a book, only the languages of its editions.
// But libraries number literature by original language: a translated Dostoevsky still has a Russian number.
public static class Languages
{
    private static readonly Language English = new("eng", "English");

    // The numbers of the Library of Congress.
    private static readonly (Language Language, string Numbers)[] Others =
    [
        (new("grc", "Ancient Greek"), "[PA-3051 TO PA-4506}"),
        (new("ara", "Arabic"), "[PJ-7501 TO PJ-8518}"),
        (new("cat", "Catalan"), "[PC-3900 TO PC-3977}"),
        (new("chi", "Chinese"), "[PL-2250 TO PL-3209}"),
        (new("cze", "Czech"), "[PG-5000 TO PG-5147}"),
        (new("dan", "Danish"), "[PT-7601 TO PT-8301}"),
        (new("dut", "Dutch"), "[PT-5001 TO PT-6500}"),
        (new("fin", "Finnish"), "[PH-0300 TO PH-0406}"),
        (new("fre", "French"), "[PQ-0001 TO PQ-4001}"),
        (new("ger", "German"), "[PT-0001 TO PT-5001}"),
        (new("gre", "Greek"), "[PA-5201 TO PA-5661}"),
        (new("heb", "Hebrew"), "[PJ-5001 TO PJ-5061}"),
        (new("hun", "Hungarian"), "[PH-3001 TO PH-3446}"),
        (new("ice", "Icelandic"), "[PT-7101 TO PT-7601}"),
        (new("ita", "Italian"), "[PQ-4001 TO PQ-6001}"),
        (new("jpn", "Japanese"), "[PL-0700 TO PL-0890}"),
        (new("kor", "Korean"), "[PL-0950 TO PL-0999}"),
        (new("lat", "Latin"), "[PA-6001 TO PA-8596}"),
        (new("nor", "Norwegian"), "[PT-8301 TO PT-9201}"),
        (new("per", "Persian"), "[PK-6400 TO PK-6600}"),
        (new("pol", "Polish"), "[PG-7001 TO PG-7447}"),
        (new("por", "Portuguese"), "[PQ-9000 TO PR}"),
        (new("rum", "Romanian"), "[PC-0800 TO PC-0873}"),
        (new("rus", "Russian"), "[PG-2900 TO PG-3800}"),
        (new("spa", "Spanish"), "[PQ-6001 TO PQ-9000}"),
        (new("swe", "Swedish"), "[PT-9201 TO PU}"),
        (new("tur", "Turkish"), "[PL-0201 TO PL-0299}"),
        (new("ukr", "Ukrainian"), "[PG-3900 TO PG-3988}")
    ];

    // The numbers of Shakespeare and Melville. Some libraries also gave their books a number of another language.
    private const string AlwaysEnglish = "lcc:([PR-2750 TO PR-3113} OR [PS-2380 TO PS-2389})";

    private static readonly string[] MostTranslatedInto = ["eng", "fre", "ger", "spa", "ita"];

    public static readonly Language[] All =
        [.. Others.Select(other => other.Language).Append(English).OrderBy(language => language.Name, StringComparer.Ordinal)];

    public static bool Exists(string id) => All.Any(language => language.Id == id);

    // "work." keeps Open Library from only looking at editions in this language, which would hide the English titles.
    public static string QueryFor(string id)
    {
        if (id == English.Id)
        {
            var numbers = string.Join(" OR ", Others.Select(other => other.Numbers));
            return $"(work.language:eng AND NOT (lcc:({numbers}) AND NOT {AlwaysEnglish}))";
        }

        // Many books have no number. Those count when they were never translated.
        var translations = string.Join(" OR ", MostTranslatedInto.Where(language => language != id));
        return $"((lcc:{Others.Single(other => other.Language.Id == id).Numbers} AND NOT {AlwaysEnglish})"
            + $" OR (work.language:{id} AND NOT work.language:({translations})))";
    }
}

public class KnownLanguageAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is not string language || Languages.Exists(language);
}
