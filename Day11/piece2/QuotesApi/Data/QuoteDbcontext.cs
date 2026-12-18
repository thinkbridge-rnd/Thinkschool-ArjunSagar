using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;

namespace QuotesApi.Data;

public class QuotesDbContext : DbContext
{
    public QuotesDbContext(
        DbContextOptions<QuotesDbContext> options)
        : base(options)
    {
    }

    /// <summary>For provider-specific subclasses (e.g. <see cref="SqlServerQuotesDbContext"/>) that bring their own options type.</summary>
    protected QuotesDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<Quote> Quotes => Set<Quote>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Quote>(entity =>
        {
            entity.Property(q => q.Author).IsRequired();
            entity.Property(q => q.Text).IsRequired();
            entity.Property(q => q.CreatedByIssuer).HasMaxLength(256);
            entity.Property(q => q.CreatedBySubject).HasMaxLength(256);

            // Soft-deleted quotes are hidden from every normal query.
            entity.HasQueryFilter(q => !q.IsDeleted);
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(u => u.Email).IsRequired().HasMaxLength(254);
            entity.Property(u => u.PasswordHash).IsRequired();
            entity.HasIndex(u => u.Email).IsUnique();
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.Property(t => t.Token).IsRequired().HasMaxLength(64);
            entity.Property(t => t.ReplacedByToken).HasMaxLength(64);
            entity.HasIndex(t => t.Token).IsUnique();
            entity.HasIndex(t => t.FamilyId);
            entity.HasIndex(t => t.UserId);

            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Collection>(entity =>
        {
            entity.HasKey(c => c.Id);

            entity.Property(c => c.Name)
                .IsRequired()
                .HasMaxLength(80);

            entity.Property(c => c.CreatedByIssuer).HasMaxLength(256);
            entity.Property(c => c.CreatedBySubject).HasMaxLength(256);

            entity.OwnsMany(c => c.Items, item =>
            {
                item.ToTable("CollectionItems");

                item.WithOwner()
                    .HasForeignKey("CollectionId");

                item.HasKey("CollectionId", "QuoteId");
                item.Property(i => i.QuoteId)
                    .ValueGeneratedNever();

                item.Property<int>("CollectionId")
                    .ValueGeneratedNever();

                item.Property(i => i.AddedAt)
                    .IsRequired();
            });

            entity.Navigation(c => c.Items)
                .HasField("_items")
                .UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}