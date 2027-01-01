using Microsoft.EntityFrameworkCore;

namespace StockFlow;

public sealed class LocationService(StockDb db, TimeProvider clock)
{
    public async Task<IReadOnlyList<PlaceView>> List(Person actor)
    {
        var locations = await db.Locations.AsNoTracking().OrderBy(x => x.Kind).ThenBy(x => x.Label).ToListAsync();
        var permitted = actor.Locations.Select(x => x.LocationId).ToHashSet();
        return locations.Where(x => actor.Role == StaffRole.Director || x.RetiredUtc is null)
            .Select(x => new PlaceView(x.Id, x.Kind, x.Label, x.RetiredUtc is not null, permitted.Contains(x.Id))).ToArray();
    }

    public Task<Guid> Add(PlaceInput input, string actor) => db.Write(async () =>
    {
        if (!Enum.IsDefined(input.Kind)) throw new StockProblem("Choose a storage type.");
        var place = new Location { Kind = input.Kind, Label = await Label(input.Kind, input.Label, null) };
        db.Locations.Add(place);
        Audit(place, "Added", actor);
        return place.Id;
    });

    public Task<Guid> Rename(Guid id, LabelInput input, string actor) => db.Write(async () =>
    {
        var place = await Active(id);
        string previous = place.Label;
        place.Label = await Label(place.Kind, input.Label, id);
        Audit(place, "Renamed", actor, previous);
        return place.Id;
    });

    public Task<Guid> Retire(Guid id, string actor) => db.Write(async () =>
    {
        var place = await Active(id);
        if (await db.Slips.AnyAsync(s => s.Items.Any(x => x.FromId == id || x.ToId == id)
            && s.Items.Any(x => x.Count == null)))
            throw new StockProblem("Resolve transfers awaiting receipt at this location before retirement.", 409);
        place.RetiredUtc = clock.GetUtcNow().UtcDateTime;
        place.RetiredBy = actor;
        Audit(place, "Retired", actor);
        return place.Id;
    });

    public Task<Guid> Restore(Guid id, string actor) => db.Write(async () =>
    {
        var place = await db.Locations.FindAsync(id);
        if (place?.RetiredUtc is null) throw new StockProblem("Select a removed location.", 409);
        place.RetiredUtc = null;
        place.RetiredBy = null;
        Audit(place, "Restored", actor);
        return place.Id;
    });

    internal async Task<Location> Active(Guid id) =>
        await db.Locations.FindAsync(id) is { RetiredUtc: null } place ? place :
            throw new StockProblem("Choose an active location.");

    private async Task<string> Label(LocationKind kind, string? value, Guid? except)
    {
        var label = HandoffRules.Required(value, 40, "Enter a location label.");
        var labels = await db.Locations.Where(x => x.Kind == kind && x.Id != except).Select(x => x.Label).ToListAsync();
        if (labels.Contains(label, StringComparer.OrdinalIgnoreCase))
            throw new StockProblem("That location label is already assigned.", 409);
        return label;
    }

    private void Audit(Location place, string action, string actor, string? before = null) =>
        db.LocationChanges.Add(new LocationChange
        {
            LocationId = place.Id, Action = action, PreviousLabel = before, Label = place.Label,
            Actor = actor, ChangedUtc = clock.GetUtcNow().UtcDateTime
        });
}
