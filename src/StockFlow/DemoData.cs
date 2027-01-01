using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace StockFlow;

internal static class DemoData
{
    public static IEnumerable<Item> Products()
    {
        // Each family has nine distinct sizes or finishes. Codes follow this fixed order.
        (string Name, string Unit, string Variants)[] families =
        [
            ("Clear packaging bags", "pack", "100 x 150|120 x 200|150 x 230|180 x 260|200 x 300|250 x 350|280 x 420|300 x 450|400 x 600"),
            ("Carrier bags", "bundle", "White mini|White standard|White large|Natural mini|Natural standard|Natural large|Blue mini|Blue standard|Blue large"),
            ("Refuse bags", "roll", "Black 25 L|Black 45 L|Black 80 L|Green 45 L|Green 80 L|Clear 30 L|Clear 60 L|Heavy duty 90 L|Heavy duty 120 L"),
            ("Packaging tape", "roll", "Clear 24 mm|Clear 48 mm|Clear 72 mm|Brown 24 mm|Brown 48 mm|Brown 72 mm|Paper 36 mm|Paper 48 mm|Reinforced 50 mm"),
            ("Stretch film", "roll", "Clear 100 mm|Clear 250 mm|Clear 400 mm|Clear 500 mm|Black 400 mm|Black 500 mm|Blue 250 mm|Blue 400 mm|Blue 500 mm"),
            ("Bubble wrap", "roll", "Fine 250 mm|Fine 500 mm|Fine 750 mm|Standard 250 mm|Standard 500 mm|Standard 750 mm|Large 500 mm|Large 750 mm|Large 1000 mm"),
            ("Corrugated box", "each", "150 x 100 x 60|200 x 150 x 100|240 x 180 x 120|260 x 200 x 180|300 x 200 x 150|320 x 220 x 200|400 x 300 x 220|500 x 350 x 300|600 x 400 x 350"),
            ("Protective packaging", "pack", "Foam corners|Edge guards|Padded sleeves|Paper cushions|Foam sheets|Honeycomb pads|Card dividers|Glass sleeves|Paper void fill"),
            ("Zip seal bags", "pack", "50 x 75|60 x 90|75 x 100|90 x 130|100 x 150|120 x 170|150 x 200|180 x 250|220 x 300"),
            ("Packing accessories", "pack", "Fragile labels|Arrow labels|Document wallets|Cable ties|Strap clips|Paper ties|Sealing tabs|Address labels|Reusable straps")
        ];
        int index = 0;
        foreach (var (name, unit, variants) in families)
        foreach (var variant in variants.Split('|'))
        {
            var suffix = variant.Contains(" x ") ? " mm" : "";
            yield return new Item { Code = $"PKG-{++index:000}", Description = $"{name} · {variant}{suffix}",
                Unit = index == 90 ? "" : unit };
        }
    }

    // Reuse the actual sign-in and posting services so the examples obey the same rules as UI requests.
    public static async Task Movements(StockDb db, AccountService accounts, DemoAccounts demo)
    {
        async Task<ClaimsPrincipal> Login(string username)
        {
            var profile = demo.Profiles.Single(p => p.Username == username);
            return await accounts.Authenticate(username, profile.Passcode)
                ?? throw new InvalidOperationException("Unable to prepare demo history.");
        }
        var sender = await Login("iris");
        var receiver = await Login("finn");
        var manager = await Login("robin");
        var places = await db.Locations.ToDictionaryAsync(HandoffRules.LocationName);
        var warehouse = places["Warehouse 1"].Id;
        var destination = places["Warehouse 2"].Id;
        var time = new ExampleClock(DateTimeOffset.UtcNow.AddDays(-8));
        var ledger = new StockLedger(db, accounts, new LocationService(db, time), time);
        async Task Transfer(string number, Guid source, int? count, bool review = false)
        {
            time.Now = time.Now.AddDays(1);
            var send = new SendInput(Guid.NewGuid(), number, time.Now,
                [new("PKG-005", "pack", source, destination, 18), new("PKG-032", "roll", source, destination, 8)]);
            var posted = await ledger.Send(send, sender);
            if (count == null) return;
            time.Now = time.Now.AddMinutes(30);
            var rows = await db.SlipItems.Where(r => r.SlipId == posted.SlipId).OrderBy(r => r.Position).ToListAsync();
            var receipt = new ReceiveInput(Guid.NewGuid(), time.Now, [destination],
                [new(rows[0].Id, count), new(rows[1].Id, 8)]);
            await ledger.Receive(posted.SlipId, receipt, receiver);
            if (!review) return;
            time.Now = time.Now.AddMinutes(15);
            await ledger.Review(posted.SlipId, new ReviewInput(Guid.NewGuid(), rows[0].Id,
                "One pack stayed at the source", "Recount recorded", count, "CHECK-101"), manager);
        }
        await Transfer("SF-101", warehouse, 17, review: true);
        await Transfer("SF-102", places["Container 1"].Id, 18);
        await Transfer("SF-103", warehouse, 20);
        await Transfer("SF-104", warehouse, 16);
        await Transfer("SF-105", places["Container 2"].Id, null);
        await Transfer("SF-106", warehouse, null);

        // An older paper entry has no receiver signature. Never infer one.
        var earlier = time.Now.AddDays(-30).UtcDateTime;
        db.Entries.Add(new Entry
        {
            RequestId = Guid.NewGuid(), Kind = EntryKind.Transfer, Code = "PKG-032", Unit = "roll", Quantity = 6,
            FromId = warehouse, ToId = destination, FromLabel = "Warehouse 1", ToLabel = "Warehouse 2",
            EffectiveUtc = earlier, CapturedUtc = earlier.AddHours(1), Mover = "Iris Vale", CapturedBy = "Robin Lake",
            Papers = [new Paper { Kind = PaperKind.TransferSlip, Reference = "ARC-100", ReferenceKey = "ARC-100",
                Line = "01", LineKey = "01", LinkedBy = "Robin Lake", LinkedUtc = earlier.AddHours(1) }]
        });
        await db.SaveChangesAsync();
    }

    private sealed class ExampleClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
