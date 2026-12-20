using BookApi.Auth;
using Microsoft.EntityFrameworkCore;

namespace BookApi.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Interaction> Interactions => Set<Interaction>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<User>(user =>
        {
            user.Property(u => u.UserName).HasMaxLength(Credentials.MaxUserNameLength);
            user.HasIndex(u => u.UserName).IsUnique();
        });

        builder.Entity<Interaction>(interaction =>
        {
            interaction.HasKey(i => new { i.UserId, i.BookId, i.Type });
            interaction.Property(i => i.Type).HasMaxLength(10);
            interaction.HasOne<User>().WithMany().HasForeignKey(i => i.UserId);
        });
    }
}
