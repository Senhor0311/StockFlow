using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace StockFlow;

public sealed partial class StockDb(DbContextOptions<StockDb> options) : DbContext(options)
{
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<ItemChange> ItemChanges => Set<ItemChange>();

    // Old items have no events and remain available. An import cannot undo a removal.
    public IQueryable<Item> Catalogue(bool removed = false) =>
        Items.Where(item => (ItemChanges.Where(c => c.Code == item.Code)
            .OrderByDescending(c => c.Id).Select(c => c.Action).FirstOrDefault() == "Removed") == removed);
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<LocationChange> LocationChanges => Set<LocationChange>();
    public DbSet<Balance> Balances => Set<Balance>();
    public DbSet<Entry> Entries => Set<Entry>();
    public DbSet<Paper> Papers => Set<Paper>();
    public DbSet<Person> People => Set<Person>();
    public DbSet<PersonLocation> PersonLocations => Set<PersonLocation>();
    public DbSet<Handoff> Handoffs => Set<Handoff>();
    public DbSet<HandoffReceipt> HandoffReceipts => Set<HandoffReceipt>();
    public DbSet<DifferenceReview> DifferenceReviews => Set<DifferenceReview>();
    public DbSet<CatalogueImport> CatalogueImports => Set<CatalogueImport>();
    public DbSet<InitialLoad> InitialLoads => Set<InitialLoad>();
    public DbSet<InitialLoadLine> InitialLoadLines => Set<InitialLoadLine>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        SlipSchema(model);
        model.Entity<Item>().HasKey(x => x.Code);
        model.Entity<ItemChange>().HasIndex(x => new { x.Code, x.Id });
        model.Entity<ItemChange>().HasOne<Item>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ItemChange>().HasOne<Person>().WithMany().HasForeignKey(x => x.DirectorId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Balance>().HasKey(x => new { x.Code, x.LocationId });
        model.Entity<Entry>().HasIndex(x => x.RequestId).IsUnique();
        model.Entity<Entry>().HasIndex(x => x.CorrectsId).IsUnique();
        model.Entity<Entry>().HasIndex(x => new { x.Code, x.EffectiveUtc });
        model.Entity<Paper>().HasIndex(x => new { x.Kind, x.ReferenceKey, x.LineKey }).IsUnique();
        model.Entity<Entry>().HasMany(x => x.Papers).WithOne().HasForeignKey(x => x.EntryId);
        model.Entity<Balance>().HasOne<Item>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Balance>().HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Entry>().HasOne<Location>().WithMany().HasForeignKey(x => x.FromId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Entry>().HasOne<Location>().WithMany().HasForeignKey(x => x.ToId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Entry>().HasOne<Entry>().WithMany().HasForeignKey(x => x.CorrectsId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<LocationChange>().HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);

        model.Entity<Person>().HasIndex(x => x.Username).IsUnique();
        model.Entity<Person>().HasMany(x => x.Locations).WithOne().HasForeignKey(x => x.PersonId);
        model.Entity<PersonLocation>().HasKey(x => new { x.PersonId, x.LocationId });
        model.Entity<PersonLocation>().HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Handoff>().HasIndex(x => x.RequestId).IsUnique();
        model.Entity<Handoff>().HasIndex(x => new { x.FromId, x.ReferenceKey, x.LineKey }).IsUnique();
        model.Entity<Handoff>().HasOne<Location>().WithMany().HasForeignKey(x => x.FromId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Handoff>().HasOne<Location>().WithMany().HasForeignKey(x => x.ToId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Handoff>().HasOne<Person>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Handoff>().HasOne(x => x.Receipt).WithOne().HasForeignKey<HandoffReceipt>(x => x.HandoffId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Handoff>().HasOne(x => x.Review).WithOne().HasForeignKey<DifferenceReview>(x => x.HandoffId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<HandoffReceipt>().HasKey(x => x.HandoffId);
        model.Entity<HandoffReceipt>().HasIndex(x => x.RequestId).IsUnique();
        model.Entity<HandoffReceipt>().HasIndex(x => new { x.ToId, x.ReferenceKey, x.LineKey }).IsUnique();
        model.Entity<HandoffReceipt>().HasOne<Person>().WithMany().HasForeignKey(x => x.ReceiverId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<HandoffReceipt>().HasOne<Location>().WithMany().HasForeignKey(x => x.ToId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<DifferenceReview>().HasKey(x => x.HandoffId);
        model.Entity<DifferenceReview>().HasIndex(x => x.RequestId).IsUnique();
        model.Entity<DifferenceReview>().HasOne<Person>().WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<CatalogueImport>().HasIndex(x => x.Digest).IsUnique();
        model.Entity<CatalogueImport>().HasOne<Person>().WithMany().HasForeignKey(x => x.DirectorId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<InitialLoad>().HasIndex(x => x.Digest).IsUnique();
        model.Entity<InitialLoad>().HasIndex(x => new { x.CountDate, x.ReferenceKey }).IsUnique();
        model.Entity<InitialLoad>().HasOne<Person>().WithMany().HasForeignKey(x => x.DirectorId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<InitialLoad>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.InitialLoadId);
        model.Entity<InitialLoadLine>().HasKey(x => new { x.InitialLoadId, x.Code, x.LocationId });
        model.Entity<InitialLoadLine>().HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
    }

    // Acquire SQLite's writer lock before checking assignments, open groups and duplicate keys.
    public async Task<T> Write<T>(Func<Task<T>> operation)
    {
        await Database.OpenConnectionAsync();
        try
        {
            var connection = (SqliteConnection)Database.GetDbConnection();
            await using var transaction = connection.BeginTransaction(deferred: false);
            await using var enlisted = await Database.UseTransactionAsync(transaction);
            var result = await operation();
            await SaveChangesAsync();
            await transaction.CommitAsync();
            return result;
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }
}
