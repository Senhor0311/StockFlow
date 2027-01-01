namespace StockFlow;

public enum StockMode { Demo }
public enum LocationKind { Warehouse, Container }
public enum EntryKind { Opening, Transfer, Correction }
public enum PaperKind { CountSheet, ContainerBook, TransferSlip }

public sealed class Site
{
    public int Id { get; set; } = 1;
    public StockMode Mode { get; set; }
    public string? CatalogueSource { get; set; }
    public DateTime? CatalogueReadUtc { get; set; }
    public bool RefreshFailed { get; set; }
}

public sealed class Item
{
    public string Code { get; set; } = "";
    public string? Category { get; set; }
    public string Description { get; set; } = "";
    public string Unit { get; set; } = "";
}

public sealed class Location
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public LocationKind Kind { get; set; }
    public string Label { get; set; } = "";
    public DateOnly? CheckedThrough { get; set; }
    public DateTime? CheckedUtc { get; set; }
    public string? CheckedBy { get; set; }
    public DateTime? RetiredUtc { get; set; }
    public string? RetiredBy { get; set; }
}

public sealed class Balance
{
    public string Code { get; set; } = "";
    public Guid LocationId { get; set; }
    public decimal Quantity { get; set; }
}

public sealed class LocationChange
{
    public long Id { get; set; }
    public Guid LocationId { get; set; }
    public string Action { get; set; } = "";
    public string? PreviousLabel { get; set; }
    public string Label { get; set; } = "";
    public DateOnly? Through { get; set; }
    public string Actor { get; set; } = "";
    public DateTime ChangedUtc { get; set; }
}

public sealed class Entry
{
    public long Id { get; set; }
    public Guid RequestId { get; set; }
    public string Fingerprint { get; set; } = "";
    public EntryKind Kind { get; set; }
    public string Code { get; set; } = "";
    public string Unit { get; set; } = "";
    public Guid? FromId { get; set; }
    public Guid ToId { get; set; }
    public string? FromLabel { get; set; }
    public string ToLabel { get; set; } = "";
    // A transfer subtracts this amount from FromId and adds it to ToId.
    // An opening or opening correction applies its signed amount to ToId only.
    public decimal Quantity { get; set; }
    public DateTime EffectiveUtc { get; set; }
    public DateTime CapturedUtc { get; set; }
    public string CapturedBy { get; set; } = "";
    public string? Mover { get; set; }
    public string? EvidenceIssue { get; set; }
    public bool Late { get; set; }
    public long? CorrectsId { get; set; }
    public string? Reason { get; set; }
    public decimal? ResultFrom { get; set; }
    public decimal ResultTo { get; set; }
    public List<Paper> Papers { get; set; } = [];
}

public sealed class Paper
{
    public long Id { get; set; }
    public long EntryId { get; set; }
    public PaperKind Kind { get; set; }
    public string Reference { get; set; } = "";
    public string Line { get; set; } = "";
    public string ReferenceKey { get; set; } = "";
    public string LineKey { get; set; } = "";
    public string LinkedBy { get; set; } = "";
    public DateTime LinkedUtc { get; set; }
    public string? Issue { get; set; }
}

public sealed class StockProblem(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}
