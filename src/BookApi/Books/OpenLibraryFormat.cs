using System.Text.RegularExpressions;

namespace BookApi.Books;

public static partial class OpenLibraryFormat
{
    public static int? BookId(string key) => Number(BookKey().Match(key));

    public static int? AuthorId(string key) => Number(AuthorKey().Match(key));

    // Books keep the title of their original language, such as 三体. The title of an English edition is only used for those,
    // because some are wrong: for Slaughterhouse-Five, it is the title of a study guide.
    public static string Title(OpenLibraryBook book) =>
        book.Title.Any(letter => char.IsLetter(letter) && !char.IsAscii(letter))
        && book.Editions?.Docs.FirstOrDefault() is { Title: { } title, Language: { } languages } && languages.Contains("eng")
            ? title
            : book.Title;

    // Descriptions are Markdown. They often end with a line, and then links to related books or the same text in German.
    public static string? Description(string? text)
    {
        if (text is null)
            return null;

        text = Ending().Replace(text.ReplaceLineEndings("\n"), "");
        text = LinkAddress().Replace(text, "");
        text = Source().Replace(text, "");
        text = Link().Replace(text, "$1");
        text = Markup().Replace(text, "");
        text = EmptyLines().Replace(text, "\n\n").Trim();
        return text == "" ? null : text;
    }

    private static int? Number(Match match) => int.TryParse(match.Groups[1].Value, out var number) ? number : null;

    [GeneratedRegex(@"^/works/OL(\d+)W$")]
    private static partial Regex BookKey();

    [GeneratedRegex(@"^(?:/authors/)?OL(\d+)A$")]
    private static partial Regex AuthorKey();

    [GeneratedRegex(@"\n[ \t]*-{3,}[ \t]*\n(?=.*(?:\]\(|-language description)).*", RegexOptions.Singleline)]
    private static partial Regex Ending();

    // [1]: https://example.com
    [GeneratedRegex(@"^[ \t]*\[\d+\]:.*$", RegexOptions.Multiline)]
    private static partial Regex LinkAddress();

    // ([source][1]) or ([source](https://example.com))
    [GeneratedRegex(@"\(?\[source\](\[\d*\]|\([^)]*\))\)?", RegexOptions.IgnoreCase)]
    private static partial Regex Source();

    // [text][1] or [text](https://example.com)
    [GeneratedRegex(@"\[([^\[\]]+)\](?:\[\d*\]|\([^)\s]*\))")]
    private static partial Regex Link();

    [GeneratedRegex(@"</?[a-zA-Z][^<>]*>|\*{1,3}")]
    private static partial Regex Markup();

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex EmptyLines();
}
