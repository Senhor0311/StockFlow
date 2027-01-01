namespace StockFlow;

// Fixed local sample only. No caller-supplied paths or remote resources.
public sealed class SampleCatalogue(string path)
{
    public (string ProductCode, string Description)[] Read()
    {
        try
        {
            if (new FileInfo(path).Length > 2_000_000) throw new StockProblem("Sample file too large.");
            var (headers, rows) = InitialLoadService.Parse(File.ReadAllText(path), ",", minimum: 2);
            if (headers[0] != "Code" || headers[1] != "Description")
                throw new StockProblem("Expected Code and Description as the first two columns.");
            return rows.Select(row => (row[0], row[1])).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StockProblem("Cannot read the local sample catalogue.");
        }
    }
}
