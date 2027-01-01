# Security boundaries

**This is a single-machine demonstration. Anyone who can access the sign-in page can try every preset role, including Director.** Use fictional data only. Keep it on loopback and never forward the port. The separation of duties applies to account identities. One reviewer can switch identities during a walkthrough.

## Authentication

`DemoAccounts` generates random shortcut values in memory on startup. The sign-in page deliberately supplies these values in hidden form fields. They are visible to a local visitor. The buttons submit through the normal antiforgery-protected Razor form and `AccountService.Authenticate`. SQLite stores ASP.NET Core Identity password hashes. No fixed demo passcodes are required.

After five failed attempts an account locks for 15 minutes. A separate IP rate limit covers sign-in submissions. A Director can issue or reset a staff or manager passcode. A reset permanently disconnects that account from its shortcut for that database. Assignment changes, access changes, resets and sign-out rotate the session version. A disabled account cannot sign in.

The authentication cookie has a fixed eight-hour lifetime and strict same-site policy. Data Protection keys live in process memory. Restarting requires fresh sign-in. Local HTTP uses the request's security level. This setup assumes a trusted machine and offers no protection against someone modifying the database file directly.

## Authorisation and request integrity

- Kestrel listens on IPv4 loopback. Middleware checks the Host and remote address. The demo rejects configured Kestrel endpoints.
- `StockApi` groups require authentication. Named staff and managers can sign, managers can review and only Directors can administer. The API checks the permissions independently of navigation.
- `AccountService.Current` loads the current identity, role, version and assignments. `StockLedger` checks the sender's source rights and receiver's destination rights inside a transaction. A sender cannot receive their own slip.
- `StockQueries.History` filters lines on the server. For a pending destination it withholds the sent quantity and difference from other potential receivers. A Director has oversight without receiving rights.
- Active writes require an antiforgery token and a matching login identifier. Unknown JSON fields are rejected. The browser clears stale desks on account switches and checks the session periodically.
- A request ID plus a payload digest supports replay of a confirmed result. A new request using a reserved paper number still conflicts. Database keys constrain duplicate receipts.

## Scope

No database or credentials ship with this source. Only the bundled fictional CSV is used for the catalogue preview. Avoid real names and passcodes even when trying account creation. Browser screenshots should never include generated passcodes. The standalone manifest does not provide an offline queue. This demo has no production security certification or deployment configuration.
