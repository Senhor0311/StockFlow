using Microsoft.EntityFrameworkCore;

namespace StockFlow;

public sealed partial class StockDb
{
    public DbSet<Slip> Slips => Set<Slip>();
    public DbSet<SlipItem> SlipItems => Set<SlipItem>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptCount> Counts => Set<ReceiptCount>();
    public DbSet<Decision> Decisions => Set<Decision>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<CommandLog> Commands => Set<CommandLog>();

    private static void SlipSchema(ModelBuilder model)
    {
        var slip = model.Entity<Slip>();
        slip.HasIndex(x => x.HandoffId).IsUnique();
        slip.HasOne<Handoff>().WithMany().HasForeignKey(x => x.HandoffId);
        slip.HasOne<Person>().WithMany().HasForeignKey(x => x.SenderId);
        slip.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.SlipId);
        slip.HasMany(x => x.Receipts).WithOne().HasForeignKey(x => x.SlipId);
        var row = model.Entity<SlipItem>();
        row.HasIndex(x => new { x.SlipId, x.Code, x.FromId, x.ToId }).IsUnique();
        row.HasIndex(x => new { x.SlipId, x.Position }).IsUnique();
        row.HasOne<Location>().WithMany().HasForeignKey(x => x.FromId);
        row.HasOne<Location>().WithMany().HasForeignKey(x => x.ToId);
        row.HasOne(x => x.Count).WithOne()
            .HasPrincipalKey<SlipItem>(x => new { x.Id, x.SlipId, x.ToId })
            .HasForeignKey<ReceiptCount>(x => new { x.ItemId, x.SlipId, x.ToId });
        row.HasMany(x => x.Decisions).WithOne().HasForeignKey(x => x.ItemId);
        model.Entity<Receipt>().HasKey(x => new { x.SlipId, x.ToId });
        model.Entity<Receipt>().HasOne<Person>().WithMany().HasForeignKey(x => x.ReceiverId);
        model.Entity<Receipt>().HasOne<Location>().WithMany().HasForeignKey(x => x.ToId);
        model.Entity<ReceiptCount>().HasKey(x => x.ItemId);
        model.Entity<ReceiptCount>().HasOne<Receipt>().WithMany().HasForeignKey(x => new { x.SlipId, x.ToId });
        model.Entity<Decision>().HasOne<Person>().WithMany().HasForeignKey(x => x.ManagerId);
        model.Entity<Reservation>().HasKey(x => new { x.FromId, x.NumberKey });
        model.Entity<Reservation>().HasOne<Location>().WithMany().HasForeignKey(x => x.FromId);
        model.Entity<Reservation>().HasOne<Slip>().WithMany().HasForeignKey(x => x.SlipId);
        model.Entity<CommandLog>().HasKey(x => new { x.ActorId, x.Operation, x.RequestId });
        model.Entity<CommandLog>().HasOne<Person>().WithMany().HasForeignKey(x => x.ActorId);
        model.Entity<CommandLog>().HasOne<Slip>().WithMany().HasForeignKey(x => x.SlipId);
    }
}
