using System.Security.Claims;
using BookApi.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.IdentityModel.JsonWebTokens;

namespace BookApi.Auth;

public record CurrentUser(Guid Id, string UserName);

public static class AuthEndpoints
{
    public static void MapAuth(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").AllowAnonymous().RequireRateLimiting(RateLimits.Auth);
        auth.MapPost("/register", Register);
        auth.MapPost("/login", Login);

        app.MapGet("/api/me", Me);
    }

    private static async Task<Results<Created<TokenResponse>, ProblemHttpResult>> Register(
        Credentials credentials, UserService users, TokenService tokens) =>
        await users.RegisterAsync(credentials.UserName, credentials.Password) is { } user
            ? TypedResults.Created("/api/me", tokens.Create(user))
            : TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: "That username is already taken.");

    private static async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> Login(
        Credentials credentials, UserService users, TokenService tokens) =>
        await users.AuthenticateAsync(credentials.UserName, credentials.Password) is { } user
            ? TypedResults.Ok(tokens.Create(user))
            : TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, detail: "Wrong username or password.");

    private static async Task<Results<Ok<CurrentUser>, UnauthorizedHttpResult>> Me(ClaimsPrincipal principal, AppDbContext db) =>
        await db.Users.FindAsync(principal.Id()) is { } user
            ? TypedResults.Ok(new CurrentUser(user.Id, user.UserName))
            : TypedResults.Unauthorized();

    // Every token we sign contains the user's id.
    public static Guid Id(this ClaimsPrincipal principal) => Guid.Parse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
}
