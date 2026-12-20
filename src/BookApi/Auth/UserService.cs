using BookApi.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BookApi.Auth;

public class UserService(AppDbContext db, IPasswordHasher<User> hasher)
{
    // Returns null when the username is taken.
    public async Task<User?> RegisterAsync(string userName, string password)
    {
        var name = userName.ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.UserName == name))
            return null;

        var user = new User { UserName = name };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync();
            return user;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null;
        }
    }

    // Returns null when the username or password is wrong.
    public async Task<User?> AuthenticateAsync(string userName, string password)
    {
        var name = userName.ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.UserName == name);
        if (user is null)
            return null;

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        return result == PasswordVerificationResult.Failed ? null : user;
    }
}
