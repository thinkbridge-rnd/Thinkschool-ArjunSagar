using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;
using QuotesApi.Outbox;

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

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Quote>(entity =>
        {
            // Bounded like the domain rule (Quote.MaxAuthorLength), so Author can be an index key (nvarchar(max) cannot).
            entity.Property(q => q.Author).IsRequired().HasMaxLength(Quote.MaxAuthorLength);
            entity.Property(q => q.Text).IsRequired();
            entity.Property(q => q.CreatedByIssuer).HasMaxLength(256);
            entity.Property(q => q.CreatedBySubject).HasMaxLength(256);

            // Author lookups and the ordered author list. IsDeleted is included (SQL Server only) because the global filter below
            // reads it on every query; the clustered key Id is part of every non-clustered index, so rows are ordered (Author, Id).
            entity.HasIndex(q => q.Author).HasDatabaseName("IX_Quotes_Author").IncludeProperties(q => q.IsDeleted);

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

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(m => m.EventId);
            entity.Property(m => m.EventId).ValueGeneratedNever();
            entity.Property(m => m.Payload).IsRequired();

            // The relay only looks for pending events, so sent ones stay out of the index.
            entity.HasIndex(m => m.CreatedAtUtc)
                .HasDatabaseName("IX_OutboxMessages_Pending")
                .HasFilter("SentAtUtc IS NULL");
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