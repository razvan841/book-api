namespace BookApi.Books;

// Open Library searches with Solr, which has its own query language.
public static class SolrQuery
{
    private static readonly char[] Symbols = [.. "+-&|!(){}[]^\"~*?:\\/<>=;, \t\r\n"];

    // Lowercase, because AND, OR and NOT are only commands in uppercase.
    public static string Words(string text) => string.Join(' ', text
        .ToLowerInvariant()
        .Replace('’', '\'')
        .Split(Symbols, StringSplitOptions.RemoveEmptyEntries)
        .Where(word => word.Any(char.IsLetterOrDigit)));

    public static string Subjects(IEnumerable<string> anyOf) =>
        $"subject_key:({string.Join(" OR ", anyOf.Select(subject => $"\"{subject}\""))})";
}
