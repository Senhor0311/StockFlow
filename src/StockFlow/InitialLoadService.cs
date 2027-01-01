using Microsoft.VisualBasic.FileIO;
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace StockFlow;

public sealed class InitialLoadService(StockDb db, TimeProvider clock)
{
    public async Task<InitialLineView[]> PreviewCsv(InitialCsvInput input)
    {
        var (headers, rows) = Parse(input.Csv, input.Delimiter);
        int Column(string name)
        {
            var matches = headers.Select((text, index) => (text, index))
                .Where(x => string.Equals(x.text.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1) throw new StockProblem($"The count export needs one {name} column.");
            return matches[0].index;
        }
        int code = Column("Code"), location = Column("Location"), quantity = Column("Quantity");
        if (rows.Count > 1000) throw new StockProblem("Limit an initial load to 1,000 count rows.");
        var places = (await db.Locations.AsNoTracking().Where(x => x.RetiredUtc == null).ToListAsync())
            .ToDictionary(HandoffRules.LocationName, StringComparer.OrdinalIgnoreCase);
        var items = await db.Catalogue().AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Unit);
        var keys = new HashSet<(string, Guid)>();
        var result = new List<InitialLineView>();
        foreach (var row in rows)
        {
            if (!places.TryGetValue(row[location].Trim(), out var place) || !items.TryGetValue(row[code], out var unit))
                throw new StockProblem($"Data row {result.Count + 1} needs an exact item code and a full active location name.");
            if (!decimal.TryParse(row[quantity], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var counted))
                throw new StockProblem($"Data row {result.Count + 1} needs a quantity in dot-decimal format.");
            if (!keys.Add((row[code], place.Id))) throw new StockProblem("Each item and location can occur once per snapshot.");
            result.Add(new InitialLineView(row[code], place.Id, HandoffRules.LocationName(place), unit,
                HandoffRules.Quantity(counted, allowZero: true)));
        }
        return result.ToArray();
    }

    public Task<ImportResult> Save(InitialLoadInput input, Guid director) => db.Write(async () =>
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (input.CountDate == default || input.CountDate > DateOnly.FromDateTime(now.AddHours(2)))
            throw new StockProblem("Enter a count date at or before today.");
        var reference = HandoffRules.Required(input.Reference, 100, "Enter the count paper reference.");
        var referenceKey = HandoffRules.Key(reference);
        if (input.Lines is not { Length: > 0 and <= 1000 }) throw new StockProblem("Enter 1 to 1,000 count rows.");
        var keys = new HashSet<(string, Guid)>();
        var lines = new List<InitialLoadLine>();
        foreach (var row in input.Lines)
        {
            if (row?.Code is null || row.Code.Length > 100 || row.LocationId == Guid.Empty)
                throw new StockProblem("Choose an item and a location for every row.");
            if (!keys.Add((row.Code, row.LocationId))) throw new StockProblem("Each item and location can occur once per snapshot.");
            lines.Add(new InitialLoadLine
            {
                Code = row.Code, LocationId = row.LocationId, Quantity = HandoffRules.Quantity(row.Quantity, allowZero: true), Unit = row.Unit ?? ""
            });
        }

        var payload = new
        {
            input.CountDate, referenceKey,
            Lines = lines.OrderBy(x => x.Code, StringComparer.Ordinal).ThenBy(x => x.LocationId)
                .Select(x => new { x.Code, x.LocationId, Quantity = x.Quantity.ToString("G29", CultureInfo.InvariantCulture) })
        };
        var digest = lines.All(x => x.Unit == "") ? HandoffRules.Fingerprint(payload) :
            HandoffRules.Fingerprint(new { payload, Units = lines.OrderBy(x => x.Code, StringComparer.Ordinal).ThenBy(x => x.LocationId).Select(x => x.Unit) });
        var previous = await db.InitialLoads.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Digest == digest);
        if (previous is not null) return new ImportResult(previous.Id, previous.Lines.Count, true);
        if (await db.InitialLoads.AnyAsync(x => x.CountDate == input.CountDate && x.ReferenceKey == referenceKey))
            throw new StockProblem("That date and paper already identify an initial load with different counts.", 409);

        var locations = await db.Locations.AsNoTracking().Where(x => x.RetiredUtc == null).ToDictionaryAsync(x => x.Id);
        var codes = lines.Select(x => x.Code).Distinct().ToArray();
        var items = await db.Catalogue().AsNoTracking().Where(x => codes.Contains(x.Code)).ToDictionaryAsync(x => x.Code);
        foreach (var line in lines)
        {
            if (!locations.TryGetValue(line.LocationId, out var place) || !items.TryGetValue(line.Code, out var item))
                throw new StockProblem("Every row must use an exact catalogue item and an active location.");
            line.LocationLabel = HandoffRules.LocationName(place);
            if (item.Unit != "" && line.Unit != "" && line.Unit != item.Unit) throw new StockProblem("Check the count unit.");
            line.Unit = item.Unit != "" ? item.Unit : HandoffRules.Required(line.Unit, 50, "Confirm the unit from the count paper.");
        }
        var snapshot = new InitialLoad { Digest = digest, CountDate = input.CountDate, Reference = reference,
            ReferenceKey = referenceKey, CapturedUtc = now, DirectorId = director, Lines = lines };
        db.InitialLoads.Add(snapshot);
        await db.SaveChangesAsync();
        return new ImportResult(snapshot.Id, lines.Count, false);
    });

    public async Task<IReadOnlyList<InitialLoadView>> List()
    {
        var batches = await db.InitialLoads.AsNoTracking().Include(x => x.Lines).OrderByDescending(x => x.Id).Take(25).ToListAsync();
        return batches.Select(batch => new InitialLoadView(batch.Id, batch.CountDate, batch.Reference, batch.CapturedUtc,
            batch.Lines.OrderBy(x => x.Code).ThenBy(x => x.LocationLabel)
                .Select(x => new InitialLineView(x.Code, x.LocationId, x.LocationLabel, x.Unit, x.Quantity)).ToArray())).ToArray();
    }
    internal static (string[] Headers, List<string[]> Rows) Parse(string? csv, string? delimiter, int minimum = 3)
    {
        if (string.IsNullOrWhiteSpace(csv) || csv.Length > 2_000_000 || csv.Contains('\uFFFD'))
            throw new StockProblem("Choose a readable UTF-8 export with no more than two million characters.");
        if (delimiter is not ("," or ";" or "\t")) throw new StockProblem("Choose comma, semicolon or tab.");
        using var parser = new TextFieldParser(new StringReader(csv.TrimStart('\uFEFF')))
        {
            TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false
        };
        parser.SetDelimiters(delimiter);
        try
        {
            var headers = parser.ReadFields() ?? [];
            if (headers.Length < minimum || headers.Length > 60 || headers.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 150))
                throw new StockProblem($"The export needs a header row with {minimum} to 60 named columns.");
            var rows = new List<string[]>();
            while (!parser.EndOfData)
            {
                var row = parser.ReadFields()!;
                if (row.Length != headers.Length)
                    throw new StockProblem($"Data row {rows.Count + 1} has a different number of columns from the header.");
                if (rows.Count == 15_000) throw new StockProblem("Limit each catalogue import to 15,000 rows.");
                rows.Add(row);
            }
            if (rows.Count == 0) throw new StockProblem("The export has no item rows.");
            return (headers, rows);
        }
        catch (MalformedLineException) { throw new StockProblem("The export has a malformed delimited row."); }
    }

}
