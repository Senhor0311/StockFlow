namespace StockFlow;

public enum StaffRole { Director, Manager, Staff }
public enum HandoffStatus { AwaitingReceipt, Received, CountDiffers, Historical }
public enum ReviewKind { Resolution, Recount }

public sealed class Person
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Username { get; set; } = "";
    public string Name { get; set; } = "";
    public StaffRole Role { get; set; }
    public string PasscodeHash { get; set; } = "";
    public Guid SessionVersion { get; set; } = Guid.NewGuid();
    public bool DemoShortcut { get; set; }
    public bool Disabled { get; set; }
    public int Failures { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public List<PersonLocation> Locations { get; set; } = [];
}

public sealed class PersonLocation
{
    public Guid PersonId { get; set; }
    public Guid LocationId { get; set; }
}

public sealed class Handoff
{
    public long Id { get; set; }
    public Guid RequestId { get; set; }
    public string Fingerprint { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string Unit { get; set; } = "";
    public Guid FromId { get; set; }
    public Guid ToId { get; set; }
    public string FromLabel { get; set; } = "";
    public string ToLabel { get; set; } = "";
    public decimal Quantity { get; set; }
    public DateTime EffectiveUtc { get; set; }
    public DateTime CapturedUtc { get; set; }
    public Guid SenderId { get; set; }
    public string SenderName { get; set; } = "";
    public string SenderUsername { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Line { get; set; } = "";
    public string ReferenceKey { get; set; } = "";
    public string LineKey { get; set; } = "";
    public HandoffReceipt? Receipt { get; set; }
    public DifferenceReview? Review { get; set; }
}

public sealed class HandoffReceipt
{
    public long HandoffId { get; set; }
    public Guid RequestId { get; set; }
    public string Fingerprint { get; set; } = "";
    public Guid ToId { get; set; }
    public Guid ReceiverId { get; set; }
    public string ReceiverName { get; set; } = "";
    public string ReceiverUsername { get; set; } = "";
    public decimal Quantity { get; set; }
    public bool Matches { get; set; }
    public DateTime EffectiveUtc { get; set; }
    public DateTime CapturedUtc { get; set; }
    public string Reference { get; set; } = "";
    public string Line { get; set; } = "";
    public string ReferenceKey { get; set; } = "";
    public string LineKey { get; set; } = "";
}

public sealed class DifferenceReview
{
    public long HandoffId { get; set; }
    public Guid RequestId { get; set; }
    public string Fingerprint { get; set; } = "";
    public Guid ManagerId { get; set; }
    public string ManagerName { get; set; } = "";
    public string ManagerUsername { get; set; } = "";
    public ReviewKind Kind { get; set; }
    public string Reason { get; set; } = "";
    public string Outcome { get; set; } = "";
    public decimal? RecountQuantity { get; set; }
    public string? Reference { get; set; }
    public string? Line { get; set; }
    public DateTime CapturedUtc { get; set; }
}

public sealed class CatalogueImport
{
    public long Id { get; set; }
    public string Digest { get; set; } = "";
    public DateTime ImportedUtc { get; set; }
    public Guid DirectorId { get; set; }
    public int RowCount { get; set; }
}

public sealed class InitialLoad
{
    public long Id { get; set; }
    public string Digest { get; set; } = "";
    public DateOnly CountDate { get; set; }
    public string Reference { get; set; } = "";
    public string ReferenceKey { get; set; } = "";
    public DateTime CapturedUtc { get; set; }
    public Guid DirectorId { get; set; }
    public List<InitialLoadLine> Lines { get; set; } = [];
}

public sealed class InitialLoadLine
{
    public long InitialLoadId { get; set; }
    public string Code { get; set; } = "";
    public Guid LocationId { get; set; }
    public string LocationLabel { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal Quantity { get; set; }
}

public sealed record PlaceInput(LocationKind Kind, string? Label);
public sealed record LabelInput(string? Label);
public sealed record PlaceView(Guid Id, LocationKind Kind, string Label, bool Retired, bool Permitted);
public sealed record PersonInput(string? Name, StaffRole Role, Guid[]? Locations, string? Passcode);
public sealed record AssignmentInput(StaffRole Role, Guid[]? Locations);
public sealed record PasscodeInput(string? Passcode);
public sealed record AccessInput(bool Disabled);
public sealed record PersonView(Guid Id, string Username, string Name, StaffRole Role, bool Disabled, Guid[] Locations);
public sealed record PersonIssued(PersonView Person, string? GeneratedPasscode);
public sealed record HistoricalPaper(string Kind, string Reference, string Line, string? Issue);
public sealed record HistoricalEntry(long Id, EntryKind Kind, string Code, string Unit, string? From, string To, decimal Quantity,
    DateTime EffectiveUtc, DateTime CapturedUtc, string CapturedBy, string? Mover, string? EvidenceIssue, string? Reason,
    long? CorrectsId, bool Late, IReadOnlyList<HistoricalPaper> Papers)
{
    public HandoffStatus Status => HandoffStatus.Historical;
    public string? Receiver => null;
}
public sealed record ImportResult(long Id, int RowCount, bool AlreadySaved);
public sealed record InitialLoadInput(DateOnly CountDate, string? Reference, InitialLineInput[]? Lines);
public sealed record InitialCsvInput(string? Csv, string? Delimiter);
public sealed record InitialLineInput(string? Code, Guid LocationId, decimal? Quantity, string? Unit = null);
public sealed record InitialLineView(string Code, Guid LocationId, string Location, string Unit, decimal Quantity);
public sealed record InitialLoadView(long Id, DateOnly CountDate, string Reference, DateTime CapturedUtc, InitialLineView[] Lines);
