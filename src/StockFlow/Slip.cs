namespace StockFlow;

public sealed class Slip
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long? HandoffId { get; set; }
    public string Number { get; set; } = "";
    public string? LegacyLine { get; set; }
    public Guid SenderId { get; set; }
    public string Sender { get; set; } = "";
    public DateTime SentUtc { get; set; }
    public DateTime CapturedUtc { get; set; }
    public List<SlipItem> Items { get; set; } = [];
    public List<Receipt> Receipts { get; set; } = [];
}

public sealed class SlipItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SlipId { get; set; }
    public int Position { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal Sent { get; set; }
    public Guid FromId { get; set; }
    public Guid ToId { get; set; }
    public string FromLabel { get; set; } = "";
    public string ToLabel { get; set; } = "";
    public ReceiptCount? Count { get; set; }
    public List<Decision> Decisions { get; set; } = [];
}

// One destination signature per slip. A single API command can sign several.
public sealed class Receipt
{
    public Guid SlipId { get; set; }
    public Guid ToId { get; set; }
    public Guid ReceiverId { get; set; }
    public string Receiver { get; set; } = "";
    public DateTime ReceivedUtc { get; set; }
    public DateTime CapturedUtc { get; set; }
    public string? LegacyReference { get; set; }
    public string? LegacyLine { get; set; }
}

public sealed class ReceiptCount
{
    public Guid ItemId { get; set; }
    public Guid SlipId { get; set; }
    public Guid ToId { get; set; }
    public decimal Received { get; set; }
}

public sealed class Decision
{
    public long Id { get; set; }
    public Guid ItemId { get; set; }
    public Guid ManagerId { get; set; }
    public string Manager { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Outcome { get; set; } = "";
    public decimal? Recount { get; set; }
    public string? Evidence { get; set; }
    public DateTime CapturedUtc { get; set; }
}

public sealed record Reservation(Guid FromId, string NumberKey, Guid SlipId);
public sealed record CommandLog(Guid ActorId, string Operation, Guid RequestId, string Digest, Guid SlipId, string Status);
public sealed record SendInput(Guid RequestId, string? Number, DateTimeOffset Effective, SendRow[]? Items);
public sealed record SendRow(string Code, string Unit, Guid FromId, Guid ToId, decimal? Quantity);
public sealed record ReceiveInput(Guid RequestId, DateTimeOffset Effective, Guid[]? Destinations, CountInput[]? Counts);
public sealed record CountInput(Guid ItemId, decimal? Quantity);
public sealed record ReviewInput(Guid RequestId, Guid ItemId, string? Reason, string? Outcome, decimal? Recount, string? Evidence);
public sealed record Posted(Guid SlipId, string Status);
public sealed record SlipView(Guid Id, string Number, string? LegacyLine, long? HandoffId, string Sender, Guid SenderId,
    DateTime SentUtc, DateTime CapturedUtc, string Status, bool Differs, RowView[] Items);
public sealed record RowView(Guid Id, string Code, string Description, string Unit, Guid FromId, Guid ToId,
    string From, string To, decimal? Sent, Receipt? Receipt, decimal? Received, decimal? Difference,
    bool CanReceive, bool CanReview, Decision[] Decisions);
