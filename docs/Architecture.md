# Architecture

StockFlow runs as one ASP.NET Core application. The test project references the web project. Razor Pages owns the sign-in form and authenticated shell. Interactive Blazor Server components handle the desk. The same host exposes Minimal API endpoints under `/api/stock`.

```mermaid
sequenceDiagram
    actor User
    participant Browser
    participant Desk as Blazor Server
    participant API as StockApi
    participant Ledger as StockLedger
    participant DB as EF Core and SQLite
    User->>Browser: Confirm send
    Browser->>Desk: Component event via SignalR
    Desk->>Browser: Bridge.Call invokes stockFlow
    Browser->>API: POST /api/stock/slips with session and tokens
    API->>Ledger: Send(input, principal)
    Ledger->>DB: Lock, check request and rights, save slip and command
    DB-->>Ledger: Commit
    Ledger-->>API: Posted with slip ID and status
    API-->>Browser: JSON
    Browser-->>Desk: JS stream result
    Desk->>Browser: Refresh visible history and expand slip
```

## Code map

| Responsibility | Implementation under `src/StockFlow` |
| --- | --- |
| Startup and sessions | `Program.cs`, `Pages/SignIn.cshtml.cs`, `AccountService.cs` |
| Desk and requests | `Desk.razor`, `SendPanel.razor`, `ReceiptPanel.razor`, `Evidence.razor`, `ReviewForm.razor`, `Bridge.cs`, `wwwroot/bridge.js` |
| Transport and rules | `StockApi.cs`, `StockLedger.cs`, `HandoffRules.cs`, `StockQueries.cs` |
| Administration | `Administration.razor`, `ProductAdmin.razor`, item, location, catalogue and initial load services |
| Storage | `StockDb.cs`, `Schema.cs`, `StoreSetup.cs` and the entities in `Domain.cs`, `HandoffDomain.cs` and `Slip.cs` |
| Fictional fixtures | `DemoAccounts.cs`, `DemoData.cs`, `Samples/catalogue.csv` |

## API map

The paths below are relative to `/api/stock`. Authentication applies to the entire group.

| Scope | Method and route |
| --- | --- |
| Signed-in desk | GET `/session`, `/items?q=`, `/locations`, `/slips`, `/slips/{id}`, `/archive` |
| Staff or manager | POST `/slips`, `/slips/{id}/receive` and GET `/requests/{action}/{id}` |
| Manager | POST `/slips/{id}/review` |
| Director reads | GET `/users`, `/items/removed`, `/initial-loads` |
| Director accounts | POST `/users` and `/users/{id}/assign`, `/passcode` or `/access` under that user |
| Director catalogue | POST `/items`, `/items/remove`, `/items/restore`, `/catalogue/preview`, `/catalogue/import` |
| Director locations | POST `/locations` and `/locations/{id}/rename`, `/retire` or `/restore` under that location |
| Director observations | POST `/initial-loads/preview`, `/initial-loads` |

A request carries a cookie and the desk login ID. Active POST endpoints also validate an antiforgery token. The service decides which lines are visible. Historical write routes and the balance route return 410. See [Security](Security.md) and [Database](Database.md).

## Failure handling

A pending command keeps the same GUID during retry. The desk asks the API for the result before repeating the POST. A known result opens history immediately. The application does not queue offline writes. The browser manifest and icons support standalone display while the Blazor circuit still needs the server.
