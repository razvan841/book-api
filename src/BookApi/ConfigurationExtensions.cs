namespace BookApi;

public static class ConfigurationExtensions
{
    public static string Required(this IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"Setting '{key}' is missing. See the README for setup.")
            : value;
    }
}
