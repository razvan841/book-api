namespace BookApi.Books;

public record Genre(string Id, string Name);

public static class Genres
{
    // Open Library has no genres, only subjects that its readers type in. So one genre goes by many names.
    private static readonly (Genre Genre, string[] Subjects)[] Known =
    [
        (new("adventure", "Adventure"), ["adventure", "adventure_fiction", "adventure_stories", "action__adventure", "fiction_action__adventure", "adventure_and_adventurers_fiction"]),
        (new("biography", "Biography"), ["biography", "biographies", "biography__autobiography", "autobiography"]),
        (new("business", "Business"), ["business", "business__economics", "management", "success_in_business", "personal_finance"]),
        (new("children", "Children"), ["children's_fiction", "children's_stories", "children's_literature", "juvenile_fiction", "juvenile_literature"]),
        (new("classics", "Classics"), ["classics", "classic_literature", "fiction_classics"]),
        (new("comics", "Comics"), ["comics__graphic_novels", "comic_books_strips", "graphic_novels", "cartoons_and_comics"]),
        (new("cooking", "Cooking"), ["cooking", "cookery", "cookbooks"]),
        (new("crime", "Crime"), ["crime", "crime_fiction", "fiction_crime", "true_crime", "murder"]),
        (new("drama", "Drama"), ["drama", "plays", "drama_(dramatic_works_by_one_author)"]),
        (new("fantasy", "Fantasy"), ["fantasy", "fantasy_fiction", "fiction_fantasy_general", "fiction_fantasy_epic"]),
        (new("historical-fiction", "Historical Fiction"), ["historical_fiction", "fiction_historical", "fiction_historical_general"]),
        (new("history", "History"), ["history", "world_history"]),
        (new("horror", "Horror"), ["horror", "horror_fiction", "horror_stories", "horror_tales", "fiction_horror"]),
        (new("humor", "Humor"), ["humor", "humorous", "humorous_stories", "humorous_fiction", "fiction_humorous", "fiction_humorous_general"]),
        (new("music", "Music"), ["music", "musicians"]),
        (new("mystery", "Mystery"), ["mystery", "mystery_fiction", "mystery_and_detective_stories", "detective_and_mystery_stories", "fiction_mystery__detective_general"]),
        (new("philosophy", "Philosophy"), ["philosophy"]),
        (new("poetry", "Poetry"), ["poetry"]),
        (new("psychology", "Psychology"), ["psychology"]),
        (new("religion", "Religion"), ["religion", "christianity", "spirituality"]),
        (new("romance", "Romance"), ["romance", "romance_fiction", "love_stories", "contemporary_romance", "fiction_romance_general", "fiction_romance_contemporary"]),
        (new("science", "Science"), ["science"]),
        (new("science-fiction", "Science Fiction"), ["science_fiction", "science-fiction", "american_science_fiction", "fiction_science_fiction_general"]),
        (new("self-help", "Self-Help"), ["self-help", "self-help_techniques", "self-improvement", "personal_growth"]),
        (new("thriller", "Thriller"), ["thriller", "thrillers", "suspense", "suspense_fiction", "fiction_suspense", "fiction_thrillers_general", "fiction_thrillers_suspense"]),
        (new("war", "War"), ["war", "war_stories", "fiction_war__military", "world_war_1939-1945"]),
        (new("western", "Western"), ["western", "western_stories", "fiction_westerns"]),
        (new("young-adult", "Young Adult"), ["young_adult", "young_adult_fiction"])
    ];

    public static readonly Genre[] All = [.. Known.Select(known => known.Genre)];

    // Leaves out broader ones like "erotic_fiction", because readers also gave those to Lolita.
    public static readonly string[] AdultSubjects =
        ["fiction_erotica", "fiction_romance_erotica", "fiction_romance_erotic", "erotic_stories", "bdsm", "smut"];

    public static bool Exists(string id) => All.Any(genre => genre.Id == id);

    public static string[] SubjectsOf(string id) => Known.Single(known => known.Genre.Id == id).Subjects;

    public static string[] NamesOf(string[] subjects) =>
        [.. Known.Where(known => known.Subjects.Any(subjects.Contains)).Select(known => known.Genre.Name)];
}
