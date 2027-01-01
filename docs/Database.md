# Database design

One SQLite file lives at `src/StockFlow/.demo/stockflow.db` when launched as documented. EF Core creates the schema from `StockDb.cs` and `Schema.cs`. `StoreSetup.Upgrade` computes additive table and index operations from the EF model for older shapes covered by the tests. There is no separate migration history to apply. Always start the portfolio version with a fresh store.

```mermaid
erDiagram
    People ||--o{ PersonLocations : assigned
    Locations ||--o{ PersonLocations : permits
    People ||--o{ Slips : sends
    Slips ||--|{ SlipItems : contains
    Locations ||--o{ SlipItems : source
    Locations ||--o{ SlipItems : destination
    Slips ||--o{ Receipts : signed
    People ||--o{ Receipts : receives
    Receipts ||--|{ Counts : records
    SlipItems ||--o| Counts : measured
    SlipItems ||--o{ Decisions : reviewed
    People ||--o{ Decisions : writes
    Slips ||--|{ Reservations : reserves
    Slips ||--o{ Commands : records
    Items ||--o{ ItemChanges : lifecycle
    Locations ||--o{ LocationChanges : lifecycle
    InitialLoads ||--|{ InitialLoadLines : observes
```

## How to read a transfer

- `Slips.Id` is a GUID. The preserved paper number remains text. `Reservations` makes the trimmed uppercase number unique per source. Multiple lines share the same reservation.
- `SlipItems` stores the code, description, unit, labels, position, routes and decimal sent quantity as evidence. Later label or catalogue changes cannot rewrite the evidence. A code is a snapshot here, without a live foreign key to the catalogue.
- `Receipts` has a composite key of slip and destination. `Counts` links a unique item to both that receipt and the matching line, including its destination. A missing count means pending. A count of zero is a signed observation.
- `Decisions` stores a manager, timestamp, reason and outcome. A recount needs an evidence reference. The original difference is still visible.
- `Commands` stores actor, operation, request ID, digest and the original result. The digest detects a changed payload on retry. It is separate from authentication.
- `StockDb.Write` takes the SQLite writer lock before the operation, enlists EF, saves and commits. Disposing an uncommitted transaction rolls it back. Each send, receipt or review is its own transaction.
- UTC timestamps distinguish effective time from capture. The desk displays UTC+2. Counts use decimal quantities, up to three decimal places, with no automatic unit conversions.

## Other tables

`Sites` marks the demo. `People` holds hashes, role, session version and lockout state. The most recent `ItemChanges` event determines removal. Location retirement is stored on the location and recorded in `LocationChanges`. Initial loads are dated observations with a digest and a unique date/reference pair.

`Entries` and `Papers` preserve earlier history, including an example with an unknown receiver. `Handoffs`, `HandoffReceipts` and `DifferenceReviews` support the additive compatibility test. The inherited `Balances` and `CatalogueImports` tables are unused by the transfer and sample catalogue workflows. No balance is calculated.

For a reversible fresh demo, see [Reset the demo](Demo-Guide.md#reset-the-demo).
