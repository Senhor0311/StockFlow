using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace StockFlow;

public static class StoreSetup
{
    private static readonly string[] AddedTables = [
        "Slips", "SlipItems", "Receipts", "Counts", "Decisions", "Reservations", "Commands"
    ];

    public static async Task Initialize(StockDb db, AccountService accounts, DemoAccounts demo, bool examples)
    {
        await db.Database.EnsureCreatedAsync();
        var firstRun = await db.Write(async () =>
        {
            var site = await db.Sites.SingleOrDefaultAsync();
            if (site is not null && site.Mode != StockMode.Demo)
                throw new InvalidOperationException("Expected a demonstration database.");
            await Upgrade(db);
            if (site == null)
            {
                db.Sites.Add(new Site { Mode = StockMode.Demo });
                foreach (var kind in Enum.GetValues<LocationKind>())
                    for (int n = 1; n <= (kind == LocationKind.Warehouse ? 3 : 4); n++)
                        db.Locations.Add(new Location { Kind = kind, Label = n.ToString() });
                db.Items.AddRange(DemoData.Products());
                await db.SaveChangesAsync();
            }
            await accounts.PrepareShortcuts(demo, site == null);
            return site == null;
        });
        if (firstRun && examples) await DemoData.Movements(db, accounts, demo);
    }

    private static async Task Upgrade(StockDb db)
    {
        var existing = await db.Database.SqlQueryRaw<string>(
            "SELECT name AS Value FROM sqlite_master WHERE type = 'table'").ToListAsync();
        int added = AddedTables.Count(existing.Contains);
        if (added != 0 && added != AddedTables.Length)
            throw new InvalidOperationException("The transfer schema is incomplete. Check the app database before starting.");
        var missing = AddedTables.Append("ItemChanges").Except(existing).ToHashSet();
        if (missing.Count == 0) return;

        // Take only CREATE operations for the additive tables from the EF model.
        var model = db.GetService<IDesignTimeModel>().Model;
        var operations = db.GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model.GetRelationalModel())
            .Where(operation => operation switch
            {
                CreateTableOperation table => missing.Contains(table.Name),
                CreateIndexOperation index => missing.Contains(index.Table),
                _ => false
            }).ToArray();
        if (operations.OfType<CreateTableOperation>().Count() != missing.Count)
            throw new InvalidOperationException("The transfer schema does not match the additive upgrade.");
        foreach (var command in db.GetService<IMigrationsSqlGenerator>().Generate(operations, model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        if (added == AddedTables.Length) return;
 
        var used = new HashSet<(Guid,string)>();
        var old = await db.Handoffs.AsNoTracking().Include(h => h.Receipt).Include(h => h.Review).OrderBy(h => h.Id).ToListAsync();
        foreach (var h in old)
        {
            var row = new SlipItem { Position = 1, Code = h.Code, Description = h.Description, Unit = h.Unit,
                FromId = h.FromId, ToId = h.ToId, FromLabel = h.FromLabel, ToLabel = h.ToLabel, Sent = h.Quantity };
            var slip = new Slip { HandoffId = h.Id, Number = h.Reference, LegacyLine = h.Line,
                SenderId = h.SenderId, Sender = $"{h.SenderName} ({h.SenderUsername})",
                SentUtc = h.EffectiveUtc, CapturedUtc = h.CapturedUtc, Items = [row] };
            if (h.Receipt is { } r)
            {
                slip.Receipts.Add(new Receipt { ReceiverId = r.ReceiverId, Receiver = $"{r.ReceiverName} ({r.ReceiverUsername})",
                    ToId = h.ToId, ReceivedUtc = r.EffectiveUtc, CapturedUtc = r.CapturedUtc,
                    LegacyReference = r.Reference, LegacyLine = r.Line });
                row.Count = new ReceiptCount { SlipId = slip.Id, ToId = h.ToId, ItemId = row.Id, Received = r.Quantity };
            }
            if (h.Review is { } d)
                row.Decisions.Add(new Decision { ManagerId = d.ManagerId, Manager = $"{d.ManagerName} ({d.ManagerUsername})",
                    Reason = d.Reason, Outcome = d.Outcome, Evidence = $"{d.Reference} {d.Line}".Trim(),
                    Recount = d.RecountQuantity, CapturedUtc = d.CapturedUtc });
            db.Slips.Add(slip);
            var key = StockLedger.PaperKey(h.Reference);
            if (used.Add((h.FromId,key))) db.Reservations.Add(new(h.FromId,key,slip.Id));
        }
    }
}
