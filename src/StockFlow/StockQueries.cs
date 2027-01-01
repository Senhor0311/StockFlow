using Microsoft.EntityFrameworkCore;
using static StockFlow.StockLedger;

namespace StockFlow;

public sealed class StockQueries(StockDb db)
{
    public async Task<Item[]> Search(string? q, bool removed = false)
    {
        var term = HandoffRules.Optional(q, 300) ?? "";
        const StringComparison compare = StringComparison.OrdinalIgnoreCase;
        return (await db.Catalogue(removed).AsNoTracking().ToListAsync())
            .Where(i => i.Code.Contains(term, compare) || i.Description.Contains(term, compare))
            .OrderByDescending(i => i.Code == term).ThenByDescending(i => i.Code.StartsWith(term, compare))
            .ThenByDescending(i => i.Description.Equals(term, compare)).ThenBy(i => i.Code, StringComparer.Ordinal)
            .Take(40).ToArray();
    }

    public async Task<SlipView[]> History(Person actor, Guid? id = null)
    {
        var all = db.Slips.AsNoTracking().AsSingleQuery().Include(x => x.Items).ThenInclude(x => x.Count)
            .Include(x => x.Items).ThenInclude(x => x.Decisions).Include(x => x.Receipts)
            .Where(x => id == null || x.Id == id).OrderByDescending(x => x.CapturedUtc);
        var result = new List<SlipView>();
        foreach (var slip in await all.ToListAsync())
        {
            var owner = actor.Id == slip.SenderId || actor.Role == StaffRole.Director;
            var rows = slip.Items.Where(x => owner || Allowed(actor, x.ToId)).OrderBy(x => x.Position).Select(x =>
            {
                bool blind = !owner && x.Count is null;
                return new RowView(x.Id, x.Code, x.Description, x.Unit, x.FromId, x.ToId, x.FromLabel, x.ToLabel,
                    blind ? null : x.Sent, slip.Receipts.SingleOrDefault(r => r.ToId == x.ToId),
                    x.Count?.Received, x.Count?.Received - x.Sent, blind, MayReview(actor, slip, x),
                    x.Decisions.OrderBy(d => d.Id).ToArray());
            }).ToArray();
            if (rows.Length == 0) continue;
            result.Add(new(slip.Id, slip.Number, slip.LegacyLine, slip.HandoffId, slip.Sender, slip.SenderId,
                slip.SentUtc, slip.CapturedUtc, State(slip), slip.Items.Any(i => i.Count != null && i.Count.Received != i.Sent), rows));
        }
        return result.ToArray();
    }

    public async Task<HistoricalEntry[]> Archive(Person actor)
    {
        var old = await db.Entries.AsNoTracking().Include(e => e.Papers).OrderByDescending(x => x.Id).ToListAsync();
        return old.Where(e => actor.Role == StaffRole.Director || Allowed(actor, e.ToId) || Allowed(actor, e.FromId ?? Guid.Empty))
            .Select(e => new HistoricalEntry(e.Id,e.Kind,e.Code,e.Unit,e.FromLabel,e.ToLabel,e.Quantity,e.EffectiveUtc,
                e.CapturedUtc,e.CapturedBy,e.Mover,e.EvidenceIssue,e.Reason,e.CorrectsId,e.Late,
                e.Papers.Select(p => new HistoricalPaper(p.Kind.ToString(),p.Reference,p.Line,p.Issue)).ToArray())).ToArray();
    }
}
