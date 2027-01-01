using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static StockFlow.HandoffRules;

namespace StockFlow;

public sealed class StockLedger(StockDb db, AccountService accounts, LocationService places, TimeProvider clock)
{
    internal static string PaperKey(string number) => number.Trim().ToUpperInvariant();
    internal static bool Allowed(Person actor, Guid id) => actor.Locations.Any(x => x.LocationId == id);
    internal static bool MayReview(Person actor, Slip slip, SlipItem row) => actor.Role == StaffRole.Manager &&
        (Allowed(actor, row.ToId) || (actor.Id == slip.SenderId && Allowed(actor, row.FromId))) &&
        row.Count is not null && row.Count.Received != row.Sent;

    internal static string State(Slip slip) =>
        slip.Items.All(x => x.Count is null) ? "Awaiting receipt" :
        slip.Items.Any(x => x.Count is null) ? "Partly received" :
        slip.Items.Any(x => x.Count!.Received != x.Sent) ? "Count differs" : "Received";

    private Task<Posted> Execute(ClaimsPrincipal user, string action, Guid request, object input,
        Func<Person,DateTime,Task<Slip>> apply) => db.Write(async () =>
    {
        var actor = await accounts.Require(user, personal: true);
        RequireRequest(request);
        var digest = Fingerprint(input);
        var previous = await db.Commands.FindAsync(actor.Id, action, request);
        if (previous != null)
        {
            CheckReplay(request, digest, previous.Digest, actor.Id, previous.ActorId);
            return new Posted(previous.SlipId, previous.Status);
        }
        var slip = await apply(actor, clock.GetUtcNow().UtcDateTime);
        var status = State(slip);
        db.Commands.Add(new(actor.Id, action, request, digest, slip.Id, status));
        return new Posted(slip.Id, status);
    });

    public Task<Posted> Send(SendInput input, ClaimsPrincipal user) =>
        Execute(user, "send", input.RequestId, input, async (actor, now) =>
    {
        var number = Required(input.Number, 100, "Enter the slip number.");
        if (input.Items is not { Length: > 0 and <= 500 }) throw new StockProblem("Add 1 to 500 items.");
        var slip = new Slip { Number = number, SenderId = actor.Id, Sender = $"{actor.Name} ({actor.Username})",
            SentUtc = BusinessTime(input.Effective, now), CapturedUtc = now };
        var routes = new HashSet<(string, Guid, Guid)>();
        foreach (var row in input.Items)
        {
            var n = slip.Items.Count + 1;
            if (row is null || string.IsNullOrWhiteSpace(row.Code)) throw new StockProblem($"Item {n} needs a product.");
            if (!Allowed(actor, row.FromId)) throw new StockProblem($"Item {n} has a source outside your assignments.", 403);
            if (row.FromId == row.ToId) throw new StockProblem($"Choose different locations for item {n}.");
            var from = await places.Active(row.FromId);
            var to = await places.Active(row.ToId);
            if (!routes.Add((row.Code, row.FromId, row.ToId)))
                throw new StockProblem($"Item {n} repeats a route. Edit the earlier quantity.");
            var product = await db.Catalogue().SingleOrDefaultAsync(i => i.Code == row.Code)
                ?? throw new StockProblem($"Choose an active product for item {n}.");
            var unit = Required(row.Unit, 50, $"Confirm the paper unit for item {n}.");
            if (product.Unit.Length > 0 && unit != product.Unit) throw new StockProblem($"Check the verified unit on item {n}.");
            slip.Items.Add(new SlipItem { Code = product.Code, Description = product.Description, Unit = unit,
                FromId = from.Id, ToId = to.Id, FromLabel = LocationName(from), ToLabel = LocationName(to),
                Position = n, Sent = Quantity(row.Quantity, false) });
        }
        string key = PaperKey(number);
        foreach (var source in slip.Items.Select(x => x.FromId).Distinct())
        {
            var historical = await (from p in db.Papers join e in db.Entries on p.EntryId equals e.Id
                where e.FromId == source && e.Kind == EntryKind.Transfer select p.Reference).ToListAsync();
            if (historical.Any(n => PaperKey(n) == key) ||
                await db.Reservations.AnyAsync(x => x.FromId == source && x.NumberKey == key))
                throw new StockProblem("That source already used this slip number. Check history.", 409);
            db.Reservations.Add(new(source, key, slip.Id));
        }
        db.Slips.Add(slip);
        return slip;
    });

    private async Task<Slip> Open(Guid id) => await db.Slips.Include(x => x.Items).ThenInclude(x => x.Count)
        .SingleOrDefaultAsync(x => x.Id == id) ?? throw new StockProblem("Slip unavailable.", 404);

    public Task<Posted> Receive(Guid id, ReceiveInput input, ClaimsPrincipal user) =>
        Execute(user, "receive", input.RequestId, new { id, input }, async (actor, now) =>
    {
        var slip = await Open(id);
        if (actor.Id == slip.SenderId) throw new StockProblem("Another person must receive.", 403);
        var time = BusinessTime(input.Effective, now);
        if (time < slip.SentUtc) throw new StockProblem("Receipt cannot precede sending.");
        if (input.Destinations is not { Length: > 0 } targets || targets.Distinct().Count() != targets.Length ||
            input.Counts is not { Length: > 0 } counts || counts.Any(x => x is null))
            throw new StockProblem("Choose complete destination groups and count each item.");
        var expected = slip.Items.Where(x => targets.Contains(x.ToId)).ToDictionary(x => x.Id);
        if (targets.Any(t => !Allowed(actor, t))) throw new StockProblem("This destination is outside your assignments.", 403);
        if (expected.Values.Any(x => x.Count != null)) throw new StockProblem("Already received. Check history.", 409);
        if (expected.Values.Select(x => x.ToId).Distinct().Count() != targets.Length || counts.Length != expected.Count)
            throw new StockProblem("Count all items in each selected group.");
        foreach (var target in targets)
        {
            await places.Active(target);
            slip.Receipts.Add(new Receipt { ToId = target, ReceiverId = actor.Id, Receiver = $"{actor.Name} ({actor.Username})",
                ReceivedUtc = time, CapturedUtc = now });
        }
        foreach (var count in counts)
        {
            if (!expected.Remove(count.ItemId, out var row)) throw new StockProblem("Unexpected or repeated item.");
            row.Count = new ReceiptCount { ItemId = row.Id, SlipId = slip.Id, ToId = row.ToId, Received = Quantity(count.Quantity, true) };
        }
        return slip;
    });

    public Task<Posted> Review(Guid id, ReviewInput input, ClaimsPrincipal user) =>
        Execute(user, "review", input.RequestId, new { id, input }, async (actor, now) =>
    {
        var slip = await Open(id);
        var row = slip.Items.SingleOrDefault(x => x.Id == input.ItemId);
        if (row == null || !MayReview(actor, slip, row)) throw new StockProblem("Choose an authorised difference.", 403);
        var recount = input.Recount is not null;
        db.Decisions.Add(new Decision { ItemId = row.Id, ManagerId = actor.Id, Manager = $"{actor.Name} ({actor.Username})",
            Reason = Required(input.Reason, 500, "Give a reason."),
            Outcome = recount ? Optional(input.Outcome, 500) ?? "Recount" : Required(input.Outcome, 500, "Record the resolution."),
            Evidence = recount ? Required(input.Evidence, 150, "Give the recount evidence.") : Optional(input.Evidence, 150),
            Recount = recount ? Quantity(input.Recount, true) : null, CapturedUtc = now });
        return slip;
    });
}
