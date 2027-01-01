using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace StockFlow;

public sealed record NewItem(string? Code, string? Description, string? Unit = null);
public sealed record ProductKey(string? Code);

public sealed class ItemChange
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Action { get; set; } = "";
    public Guid DirectorId { get; set; }
    public DateTime ChangedUtc { get; set; }
}

public sealed class ItemService(StockDb db, AccountService accounts, TimeProvider clock)
{
    public Task<Item> Add(NewItem input, ClaimsPrincipal user) => db.Write(async () =>
    {
        var director = await Director(user);
        string code = HandoffRules.Required(input.Code, 100, "Enter the product code.");
        string description = HandoffRules.Required(input.Description, 300, "Enter the product description.");
        string unit = HandoffRules.Optional(input.Unit, 50) ?? "";
        if (await db.Items.AnyAsync(i => i.Code == code))
            throw new StockProblem("This code already exists. Check active and removed products.", 409);
        var item = new Item { Code = code, Description = description, Unit = unit };
        db.Items.Add(item);
        Audit(item, director, "Added");
        return item;
    });

    public Task<Item> SetRemoved(ProductKey input, bool remove, ClaimsPrincipal user) => db.Write(async () =>
    {
        var director = await Director(user);
        if (string.IsNullOrWhiteSpace(input.Code)) throw new StockProblem("Select a product.");
        var item = await db.Catalogue(!remove).SingleOrDefaultAsync(i => i.Code == input.Code)
            ?? throw new StockProblem("Product unavailable or already changed. Refresh and try again.", 409);
        if (remove && await db.Slips.AnyAsync(s => s.Items.Any(r => r.Code == item.Code)
            && s.Items.Any(r => r.Count == null)))
            throw new StockProblem("Finish receiving all open slips for this product before removing it.", 409);
        Audit(item, director, remove ? "Removed" : "Restored");
        return item;
    });

    private async Task<Person> Director(ClaimsPrincipal user)
    {
        var person = await accounts.Require(user);
        if (person.Role != StaffRole.Director) throw new StockProblem("Director access required.", 403);
        return person;
    }

    private void Audit(Item item, Person director, string action) =>
        db.ItemChanges.Add(new ItemChange
        {
            Code = item.Code, Action = action, DirectorId = director.Id, ChangedUtc = clock.GetUtcNow().UtcDateTime
        });
}
