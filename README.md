A warehouse stock movement and reconciliation application built with C#, ASP.NET Core, Blazor and Entity Framework Core, featuring role-based access control, multi-item transfers, independent receiving and discrepancy management.# StockFlow

## Project overview

A C# web app for verifying warehouse transfers. One person records a dispatch, another counts the delivery independently and a manager can explain differences without changing either signature.

[Run locally](#running-the-application) · [Five-minute demo](docs/Demo-Guide.md) · [Architecture](docs/Architecture.md) · [Database](docs/Database.md) · [Security](docs/Security.md)

![Three packaging products on one transfer slip, ready to send](docs/screenshots/multi-item.png)

## Project background

StockFlow is a warehouse stock movement and reconciliation application developed to address practical operational challenges within a packaging and distribution environment.

The application was designed around an existing paper-based stock movement process, allowing authorised employees to digitally record, verify and reconcile stock transfers between warehouses and storage containers while maintaining individual accountability.

The development process incorporated stakeholder feedback, iterative prototyping and the refinement of functional and security requirements to accommodate real-world operational needs.

## Confidentiality and demonstration data

This repository contains an anonymised portfolio version of an application developed for a private business environment.

All company-identifying information, employee details, product codes, inventory records, credentials and internal infrastructure configurations have been removed or replaced with fictional demonstration data.

The core functionality, software architecture, security principles and operational concepts have been preserved to demonstrate the technical implementation while protecting business confidentiality.

No confidential business data is distributed within this repository.

## Problem statement

When a paper slip says 25 packs and only 24 arrive, a single editable quantity loses part of the story. StockFlow retains both observations, who signed each one and what the manager found.

## Key features

- Search 90 synthetic products by code or description. Route multiple lines on one slip across three warehouses and four containers.
- Count each destination independently. Track partial receipts, shortages, excesses, reviews and recounts.
- Search history by slip, person, product, place, date or status. Preserve earlier labels and signatures.
- Manage accounts, permissions, locations and products. Preview a sample CSV and record dated count observations.

## Technology stack

C# and .NET 10 · ASP.NET Core Razor Pages · Blazor Server over SignalR · Minimal APIs · EF Core 10 and SQLite · JavaScript and CSS · xUnit and WebApplicationFactory · optional Playwright browser test.

## Application screenshots

| Access and oversight | Transfer | Reconciliation |
| --- | --- | --- |
| [Sign-in](docs/screenshots/login.png) | [Dispatch](docs/screenshots/dispatch.png) | [Manager review](docs/screenshots/review.png) |
| [Manager dashboard](docs/screenshots/dashboard.png) | [Multiple items](docs/screenshots/multi-item.png) | [Signed history](docs/screenshots/history.png) |
| [User management](docs/screenshots/users.png) | [Blind receiving](docs/screenshots/receiving.png) | [Tablet view](docs/screenshots/tablet.png) |

## System architecture

One web project hosts the UI and authenticated API. The browser sends same-origin requests so that the API can validate the current session on each write.

```mermaid
flowchart LR
    A[Browser] <-->|SignalR| B[Blazor Server desk]
    A <-->|Sign-in| C[Razor Pages]
    A <-->|JSON| D[Stock API]
    D --> E[Services and rules]
    C --> E
    E --> F[EF Core]
    F --> G[(SQLite)]
```

## Database design

A slip owns product lines and destination receipts. Each line can have one count and multiple review decisions. Unique source/reference reservations and per-user request records guard against duplicates. [Entity diagram and constraints](docs/Database.md)

## User roles and permissions

| Demo account | Role | Initial access |
| --- | --- | --- |
| Iris Vale | Authorised staff | Warehouse 1, Containers 1 and 2 |
| Finn Reed | Authorised staff | Warehouse 2 |
| Tess Brook | Authorised staff | Warehouse 3, Containers 3 and 4 |
| Robin Lake | Manager | All seven locations and discrepancy review |
| Ellis Pine | Director | Administration and full history, no physical sign-off |

## Stock transfer workflow

```mermaid
flowchart LR
    A[Send slip] --> B[Awaiting receipt]
    B --> C[Another user counts]
    C --> D{All destinations signed?}
    D -->|No| E[Partly received]
    E --> C
    D -->|Yes| F{All lines match?}
    F -->|Yes| G[Received]
    F -->|No| H[Count differs]
    H --> I[Append manager review]
```

A manager can also review a signed difference while other destinations are pending. A review preserves the original status.

## Security implementation

Password hashing, lockout, cookie authentication, session revocation, antiforgery checks and role policies protect the API. The server withholds pending quantities from receivers. **Local demo only.** Anyone at the sign-in screen can use the demo shortcuts. Use fictional data and keep the port private. [Security boundaries](docs/Security.md)

## Installation instructions

Install a .NET 10 SDK. The first restore needs NuGet access or cached dependencies. No separate database installation or external account is required.

**Visual Studio** — Use a version supporting .NET 10 with the ASP.NET and web development workload. Open `StockFlow.sln`, restore packages, set `StockFlow` as the startup project, select **Demo** and press **Ctrl+F5**.

**CLI** — From the directory containing `StockFlow.sln` run

```sh
dotnet restore StockFlow.sln
dotnet build StockFlow.sln --no-restore
```

## Running the application

```sh
dotnet run --project src/StockFlow --launch-profile Demo --no-build
```

Open [StockFlow on loopback](http://127.0.0.1:5186/). Stop with **Ctrl+C**. The first run creates `src/StockFlow/.demo/stockflow.db`. [Reset instructions](docs/Demo-Guide.md#reset-the-demo)

## Demonstration user setup

Select a name under **Try a Demo account**. The app generates temporary shortcut passcodes and submits them through the normal login form. No password setup is needed.

Try **Iris → Send stock** from Warehouse 1 to Warehouse 2. Switch to **Finn** to count, then **Robin** to review. For existing examples open SF-103 for an excess or SF-101 for a reviewed shortage. [Step-by-step guide](docs/Demo-Guide.md)

## Testing

```sh
dotnet test StockFlow.sln --no-build
```

The integration tests use isolated SQLite files and exercise real HTTP handlers, including permission failures, concurrent receipts, rollback, restart and replay. In Visual Studio use **Test Explorer → Run All**.

For the optional UI rehearsal, stop the app after a Debug build. With Node.js, Chrome and the `playwright` package available to Node, run `node tests/browser.cjs`. It uses a disposable store and deliberately interrupts a response to exercise recovery.

## Known limitations

The desk needs a running local server, including in standalone display mode. It has no offline queue, live balances, financial integration or purchasing and sales workflows. Times display in UTC+2. The demonstration uses small datasets and has no production deployment claim.

## Potential future improvements

Add server-side history pagination, broaden physical-device accessibility testing and evaluate configurable time zones.

## Author

Leandro Amaro  
GitHub: [Senhor0311](https://github.com/Senhor0311)
