using Microsoft.EntityFrameworkCore;

namespace StockFlow;

public sealed record Approval(string Token);
public sealed record CatalogueResult(int Added, int Updated, int Unchanged, int Rejected, int MissingOrInvalid, int Conflicts, string Token);

public sealed class CatalogueService(StockDb db, SampleCatalogue sample)
{
    public Task<CatalogueResult> Run(Approval? approval)
    {
        var pairs = sample.Read();
        return db.Write(async () =>
        {
            var existing = await db.Items.ToDictionaryAsync(i => i.Code, StringComparer.Ordinal);
            int add = 0, update = 0, same = 0, invalid = 0, conflict = 0;
            var rows = pairs.Distinct().OrderBy(x => x.ProductCode,StringComparer.Ordinal).ToArray();
            foreach (var group in rows.GroupBy(x => x.ProductCode, StringComparer.Ordinal))
            {
                if (group.Any(p => !Valid(p.ProductCode,100) || !Valid(p.Description,300)))
                {
                    invalid += string.IsNullOrWhiteSpace(group.Key) ? group.Count() : 1;
                    continue;
                }
                if (group.Count() != 1) { conflict++; continue; }
                var pair = group.First();
                if (!existing.TryGetValue(pair.ProductCode, out var item))
                {
                    add++;
                    if (approval != null) db.Items.Add(new Item { Code = pair.ProductCode, Description = pair.Description });
                }
                else if (item.Description == pair.Description) same++;
                else
                {
                    update++;
                    if (approval != null) item.Description = pair.Description;
                }
            }
            // Serialize named properties so an edit with the same number of rows changes the digest.
            var token = HandoffRules.Fingerprint(rows.Select(x => new { x.ProductCode, x.Description }).ToArray());
            if (approval != null && token != approval.Token) throw new StockProblem("The sample changed. Preview again.",409);
            return new CatalogueResult(add,update,same,invalid+conflict,invalid,conflict,token);
        });
    }

    private static bool Valid(string value, int length) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= length && !value.Any(char.IsControl);
}
