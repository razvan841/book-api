using BookApi.Data;
using Microsoft.EntityFrameworkCore;

namespace BookApi.Interactions;

public class InteractionService(AppDbContext db)
{
    public Task<string[]> GetTypesAsync(Guid userId, int bookId, CancellationToken cancellation) =>
        OfBook(userId, bookId).Select(i => i.Type).Order().ToArrayAsync(cancellation);

    // The oldest come first. A new one then only changes the last request for books, and the others stay in the cache.
    public Task<Interaction[]> GetAllAsync(Guid userId, CancellationToken cancellation) =>
        db.Interactions.AsNoTracking().Where(i => i.UserId == userId).OrderBy(i => i.CreatedAt).ToArrayAsync(cancellation);

    // Returns false when the user no longer exists.
    public async Task<bool> AddAsync(Guid userId, int bookId, string type, CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation);
        // Locks the user until the end of the transaction. Otherwise a like and a dislike at the same time could both be stored.
        var user = await db.Users
            .FromSql($"""SELECT * FROM "Users" WHERE "Id" = {userId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellation);
        if (user is null)
            return false;

        var opposites = OppositesOf(type);
        await OfBook(userId, bookId).Where(i => opposites.Contains(i.Type)).ExecuteDeleteAsync(cancellation);
        if (!await OfBook(userId, bookId).AnyAsync(i => i.Type == type, cancellation))
        {
            db.Interactions.Add(new Interaction { UserId = userId, BookId = bookId, Type = type, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync(cancellation);
        }

        await transaction.CommitAsync(cancellation);
        return true;
    }

    public Task RemoveAsync(Guid userId, int bookId, string type, CancellationToken cancellation) =>
        OfBook(userId, bookId).Where(i => i.Type == type).ExecuteDeleteAsync(cancellation);

    // The books that were added last come first.
    public async Task<(int[] BookIds, int Total)> ListAsync(
        Guid userId, string type, int page, int pageSize, CancellationToken cancellation)
    {
        var all = db.Interactions.Where(i => i.UserId == userId && i.Type == type);
        var bookIds = await all
            .OrderByDescending(i => i.CreatedAt).ThenBy(i => i.BookId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(i => i.BookId)
            .ToArrayAsync(cancellation);
        return (bookIds, await all.CountAsync(cancellation));
    }

    private IQueryable<Interaction> OfBook(Guid userId, int bookId) =>
        db.Interactions.Where(i => i.UserId == userId && i.BookId == bookId);

    private static string[] OppositesOf(string type) => type switch
    {
        Interaction.Dislike => [Interaction.Like, Interaction.Favorite],
        Interaction.Like or Interaction.Favorite => [Interaction.Dislike],
        _ => []
    };
}
