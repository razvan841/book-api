using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BookApi.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BookApi.Tests;

[Collection("api")]
public class AuthTests(ApiFixture fixture)
{
    private const string Password = "A-good-password1";
    private readonly HttpClient _client = fixture.Api.CreateClient();

    [Fact]
    public async Task Registering_returns_a_one_hour_token_that_opens_protected_endpoints()
    {
        var name = NewName();

        var response = await Register(name);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var token = await response.Content.ReadFromJsonAsync<Token>();
        Assert.InRange(token!.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(60));
        var me = await (await GetMe(token.AccessToken)).Content.ReadFromJsonAsync<Me>();
        Assert.Equal(name, me!.UserName);
    }

    // Docker's clock sometimes jumps back, which makes a start time of "now" lie in the future.
    [Fact]
    public async Task A_token_has_an_end_but_no_start_time()
    {
        var token = await (await Register(NewName())).Content.ReadFromJsonAsync<Token>();

        var content = new JsonWebToken(token!.AccessToken);

        Assert.False(content.TryGetPayloadValue<long>("nbf", out _));
        Assert.InRange(content.ValidTo, DateTime.UtcNow.AddMinutes(59), DateTime.UtcNow.AddMinutes(60));
    }

    [Fact]
    public async Task Demo_account_from_the_readme_can_log_in()
    {
        var response = await Login("demo", "Demo-books1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Password_is_stored_as_a_hash()
    {
        var name = NewName();
        await Register(name);

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync(u => u.UserName == name);

        Assert.NotEmpty(user.PasswordHash);
        Assert.DoesNotContain(Password, user.PasswordHash);
    }

    [Fact]
    public async Task Unknown_user_and_wrong_password_get_the_same_answer()
    {
        var name = NewName();
        await Register(name);

        var wrongPassword = await Login(name, "Not-the-password1");
        var unknownUser = await Login(NewName(), Password);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Equal(await Detail(wrongPassword), await Detail(unknownUser));
    }

    [Theory]
    [InlineData("""{"userName":"ab","password":"A-good-password1"}""")]
    [InlineData("""{"userName":"has space","password":"A-good-password1"}""")]
    [InlineData("""{"userName":"nul\u0000byte","password":"A-good-password1"}""")]
    [InlineData("""{"userName":"someone","password":"five5"}""")]
    [InlineData("""{"userName":"someone"}""")]
    [InlineData("""{"password":"A-good-password1"}""")]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task Invalid_input_is_rejected_by_register_and_login(string json)
    {
        foreach (var path in new[] { "/api/auth/register", "/api/auth/login" })
        {
            var response = await _client.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task Overlong_password_is_rejected()
    {
        var response = await Register(NewName(), "A1" + new string('a', 127));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Any_six_characters_are_enough()
    {
        Assert.Equal(HttpStatusCode.Created, (await Register(NewName(), "simple")).StatusCode);
    }

    [Fact]
    public async Task Taken_username_is_a_conflict_whatever_the_casing()
    {
        var name = NewName();
        await Register(name);

        var response = await Register(name.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Registering_the_same_name_at_the_same_time_creates_one_account()
    {
        var name = NewName();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Register(name)));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Equal(7, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Login_ignores_username_casing()
    {
        var name = NewName();
        await Register(name);

        Assert.Equal(HttpStatusCode.OK, (await Login(name.ToUpperInvariant())).StatusCode);
    }

    [Fact]
    public async Task Too_many_login_requests_are_rate_limited()
    {
        await using var api = fixture.CreateApi(("RateLimits:AuthPerMinute", "3"));
        var client = api.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewName(), Password, client)).StatusCode);
        }

        var response = await Login(NewName(), Password, client);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.InRange(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
    }

    [Fact]
    public async Task Forged_or_expired_tokens_are_rejected()
    {
        var registered = await (await Register(NewName())).Content.ReadFromJsonAsync<Token>();
        var userId = new JsonWebToken(registered!.AccessToken).Subject;

        // The control: a token built the same way but with nothing wrong is accepted.
        Assert.Equal(HttpStatusCode.OK, (await GetMe(Forge(userId))).StatusCode);

        var payload = registered.AccessToken.Split('.')[1];
        var rejected = new Dictionary<string, string?>
        {
            ["no token"] = null,
            ["garbage"] = "garbage",
            ["expired a second ago"] = Forge(userId, expiresIn: TimeSpan.FromSeconds(-1)),
            ["signed with another key"] = Forge(userId, key: new string('x', 48)),
            ["other issuer"] = Forge(userId, issuer: "someone-else"),
            ["other audience"] = Forge(userId, audience: "someone-else"),
            ["unsigned"] = $"{Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""")}.{payload}."
        };
        foreach (var (reason, token) in rejected)
        {
            var status = (await GetMe(token)).StatusCode;
            Assert.True(status == HttpStatusCode.Unauthorized, $"{reason}: {status}");
        }
    }

    [Fact]
    public async Task Token_of_a_deleted_user_no_longer_works()
    {
        var name = NewName();
        var token = await (await Register(name)).Content.ReadFromJsonAsync<Token>();
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => u.UserName == name).ExecuteDeleteAsync();

        var response = await GetMe(token!.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Fails when someone adds a public endpoint, so opening one up is always a deliberate choice.
    [Fact]
    public async Task Only_register_login_and_health_are_public()
    {
        var publicRoutes = fixture.Api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(endpoint => endpoint.RoutePattern.RawText)
            .Order();

        Assert.Equal(["/api/auth/login", "/api/auth/register", "/health"], publicRoutes);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/does-not-exist")).StatusCode);
    }

    private static string NewName() => $"user-{Guid.NewGuid():N}"[..20];

    private Task<HttpResponseMessage> Register(string userName, string password = Password) =>
        _client.PostAsJsonAsync("/api/auth/register", new { userName, password });

    private Task<HttpResponseMessage> Login(string userName, string password = Password, HttpClient? client = null) =>
        (client ?? _client).PostAsJsonAsync("/api/auth/login", new { userName, password });

    private Task<HttpResponseMessage> GetMe(string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }

    private static string Forge(
        string userId, string issuer = "book-api", string audience = "book-api",
        string key = ApiFactory.SigningKey, TimeSpan? expiresIn = null)
    {
        var expires = DateTime.UtcNow + (expiresIn ?? TimeSpan.FromMinutes(5));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expires.AddHours(-1),
            NotBefore = expires.AddHours(-1),
            Expires = expires,
            Subject = new ClaimsIdentity([new Claim("sub", userId)]),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256)
        });
    }

    private static async Task<string?> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    private record Token(string AccessToken, DateTimeOffset ExpiresAt);

    private record Me(Guid Id, string UserName);
}
