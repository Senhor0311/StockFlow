# Walk through a transfer

Start the [local demo](../README.md#running-the-application). Use the account buttons and **Switch account** between roles. No typed credentials are needed. Keep a single tab open during this exercise.

## Five-minute walkthrough

1. Choose **Iris Vale**. Open **Send stock**. Type `SF-210` once, use the current time and set **Warehouse 1 → Warehouse 2**. If that source already used the number, choose a fresh one.
2. Search for each line below. Click its result and enter its quantity. The verified unit is read-only. Choose **Review slip**, check the route and select **Confirm send**.

   | Search | Product | Send | Independent count |
   | --- | --- | ---: | ---: |
   | PKG-005 | Clear packaging bags, 200 × 300 mm | 25 packs | 24 |
   | Brown 48 | PKG-032 packaging tape | 10 rolls | 10 |
   | PKG-056 | Corrugated box, 200 × 150 × 100 mm | 6 each | 6 |

3. The slip is **Awaiting receipt** in History. Iris cannot sign its receipt. Switch to **Finn Reed**. In **Receive stock**, open the slip. All three count fields start blank. Enter the counts above in line order and choose **Confirm receipt**. Zero means counted and absent. Blank means uncounted.
4. Expect **Count differs**, one pack short and two matches. Switch to **Robin Lake**. Open **Review differences**, search for the slip and expand **Add manager review**. Enter “Torn outer pack” and “Filed with slip” under Reason and Resolution. Choose **Save review**. A recount additionally needs evidence.
5. In **History**, expand the slip. Check the two names, original figures and separate review. The discrepancy remains visible after review. Restart and sign in again to see the saved record.

## More scenarios

- **Start with existing evidence.** SF-101 has a reviewed shortage, SF-102 matches, SF-103 is two packs over and SF-104 is two short. SF-105 and SF-106 await receipt. Choose **Historical** in History as Robin to see ARC-100 with no receiver signature. Expand the row to see its reference.
- **Split a route.** As Iris send a new slip from Container 1 to Warehouse 2. Under **Change route for this item** change the last destination to Warehouse 3. Finn signs only the Warehouse 2 group. Check **Partly received** as Iris, then sign the remaining group as Tess. Each destination must be counted in full.
- **Check units.** PKG-090 requires a unit from the fictional slip. Products added through the sample import also start without a verified unit.
- **Administer the demo.** Choose **Ellis Pine → Administration → Named users**. Create a fictional user, assign a location and leave Passcode blank for a generated value. Record it privately for this exercise. Try the manual form, then disable the account. A reset removes a preset user's shortcut. Shortcut captions describe initial assignments.
- **Import products.** Under **Product catalogue → Import sample catalogue**, preview the [sample](../src/StockFlow/Samples/catalogue.csv). The first import adds three codes. Repeating the preview should show three unchanged. An import cannot restore removed items.
- **Capture an observation.** Under **Initial load**, enter a date and unique reference. Paste the example below in **Paste count CSV**, preview and save. This records a dated observation only.

```csv
Code,Location,Quantity
PKG-005,Warehouse 1,34
PKG-032,Container 2,12
```

If a save is unconfirmed, stay on the page, restore connectivity and select **Check server and retry identical request**. If the session expired, look up the number in History before entering anything again.

## Reset the demo

Stop StockFlow completely. From the solution root, rename only its local demo directory with PowerShell. This keeps the old fictional store together with any SQLite journal files.

```powershell
Rename-Item -LiteralPath ./src/StockFlow/.demo -NewName (".demo-saved-" + [guid]::NewGuid().ToString("N"))
dotnet run --project src/StockFlow --launch-profile Demo
```

The next launch creates a fresh database. For a first launch simply start the app. The reset has no web endpoint and requires no database server.
