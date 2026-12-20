namespace BookApi.Tests;

public class StartupTests
{
    [Theory]
    [InlineData("ConnectionStrings:Postgres", "", "'ConnectionStrings:Postgres' is missing")]
    [InlineData("ConnectionStrings:Redis", "", "'ConnectionStrings:Redis' is missing")]
    [InlineData("Jwt:SigningKey", "", "'Jwt:SigningKey' is missing")]
    [InlineData("Jwt:SigningKey", "too-short", "'Jwt:SigningKey' must be at least 32")]
    public void Bad_settings_stop_startup_with_a_clear_message(string key, string value, string expected)
    {
        using var api = new ApiFactory("Host=unused", (key, value));

        var error = Assert.Throws<InvalidOperationException>(() => api.CreateClient());

        Assert.Contains(expected, error.Message);
    }
}
