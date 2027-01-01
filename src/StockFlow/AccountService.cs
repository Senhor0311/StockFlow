using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace StockFlow;

public static class Permissions
{
    public const string Named = "Personal sign-off";
    public const string Review = "Manager review";
    public const string Admin = "Director administration";
    public const string Session = "stock-session";
}

public sealed class AccountService(StockDb db, TimeProvider clock, DemoAccounts shortcuts)
{
    private static readonly PasswordHasher<string> Hasher = new();
    private static readonly string DummyHash = Hash(RandomNumberGenerator.GetHexString(32));

    public async Task<ClaimsPrincipal?> Authenticate(string username, string passcode)
    {
        string key = username.Trim().ToLowerInvariant();
        return await db.Write(async () =>
        {
            var person = await db.People.SingleOrDefaultAsync(x => x.Username == key);
            var now = clock.GetUtcNow().UtcDateTime;
            if (person?.LockedUntilUtc > now) return null;
            var result = Hasher.VerifyHashedPassword("", person?.PasscodeHash ?? DummyHash, passcode);
            if (person is null || person.Disabled) return null;

            if (result == PasswordVerificationResult.Failed)
            {
                person.Failures = person.LockedUntilUtc.HasValue ? 1 : person.Failures + 1;
                person.LockedUntilUtc = person.Failures >= 5 ? now.AddMinutes(15) : null;
                return null;
            }
            person.Failures = 0;
            person.LockedUntilUtc = null;
            if (result == PasswordVerificationResult.SuccessRehashNeeded) person.PasscodeHash = Hash(passcode);
            return new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, person.Id.ToString()), new Claim(ClaimTypes.Name, person.Name),
                new Claim("login", Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, person.Role.ToString()), new Claim(Permissions.Session, person.SessionVersion.ToString())
            }, CookieAuthenticationDefaults.AuthenticationScheme));
        });
    }

    public Task<bool> Revoke(ClaimsPrincipal user) => db.Write(async () =>
    {
        var current = await Current(user);
        if (current == null) return false;
        var account = await db.People.SingleAsync(x => x.Id == current.Id);
        account.SessionVersion = Guid.NewGuid();
        return true;
    });

    public static async Task ValidateSession(CookieValidatePrincipalContext context)
    {
        var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
        if (await accounts.Current(context.Principal) is not null) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    }

    public async Task<Person> Require(ClaimsPrincipal user, bool personal = false)
    {
        var person = await Current(user);
        if (person is null) throw new StockProblem("Sign in again.", 401);
        if (personal && person.Role == StaffRole.Director)
            throw new StockProblem("A named personal account must sign off.", 403);
        return person;
    }

    private Task<Person?> Current(ClaimsPrincipal? user)
    {
        if (!Guid.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ||
            !Guid.TryParse(user?.FindFirstValue(Permissions.Session), out var version))
            return Task.FromResult<Person?>(null);
        if (!Enum.TryParse<StaffRole>(user.FindFirstValue(ClaimTypes.Role), out var role)) return Task.FromResult<Person?>(null);
        return db.People.AsNoTracking().Include(x => x.Locations)
            .SingleOrDefaultAsync(x => x.Id == id && x.Role == role && !x.Disabled && x.SessionVersion == version);
    }

    public async Task<IReadOnlyList<PersonView>> List()
    {
        var people = await db.People.AsNoTracking().Include(x => x.Locations)
            .Where(x => x.Role != StaffRole.Director).OrderBy(x => x.Name).ThenBy(x => x.Username).ToListAsync();
        return people.Select(View).ToArray();
    }

    public Task<PersonIssued> Create(PersonInput input) => db.Write(async () =>
    {
        string name = HandoffRules.Required(input.Name, 100, "Enter the person's name.");
        var stem = UsernameStem(name);
        var candidate = stem;
        for (int suffix = 2; await db.People.AnyAsync(x => x.Username == candidate); suffix++)
            candidate = $"{stem}-{suffix}";

        var ids = await Assignable(input.Role, input.Locations);
        var (hash, generated) = Issue(input.Passcode);
        var person = new Person { Name = name, Username = candidate, Role = input.Role, PasscodeHash = hash };
        foreach (var id in ids) person.Locations.Add(new PersonLocation { LocationId = id });
        db.People.Add(person);
        return new PersonIssued(View(person), generated);
    });

    public Task<PersonView> Assign(Guid id, AssignmentInput input) => db.Write(async () =>
    {
        var person = await Manageable(id);
        var next = await Assignable(input.Role, input.Locations);
        person.Role = input.Role;
        foreach (var previous in person.Locations.Where(x => !next.Contains(x.LocationId)).ToArray())
            person.Locations.Remove(previous);
        foreach (var place in next.Where(place => !person.Locations.Any(x => x.LocationId == place)))
            person.Locations.Add(new PersonLocation { LocationId = place });
        person.SessionVersion = Guid.NewGuid();
        return View(person);
    });

    public async Task<PersonIssued> Reset(Guid id, PasscodeInput input)
    {
        var result = await db.Write(async () =>
        {
            var person = await Manageable(id);
            var (hash, generated) = Issue(input.Passcode);
            person.DemoShortcut = false;
            person.PasscodeHash = hash;
            person.SessionVersion = Guid.NewGuid();
            person.Failures = 0;
            person.LockedUntilUtc = null;
            return new PersonIssued(View(person), generated);
        });
        var shortcut = shortcuts.Profiles.SingleOrDefault(p => p.Username == result.Person.Username);
        if (shortcut != null) shortcut.Available = false;
        return result;
    }

    public Task<PersonView> ChangeAccess(Guid id, AccessInput input) => db.Write(async () =>
    {
        var person = await Manageable(id);
        person.Disabled = input.Disabled;
        person.SessionVersion = Guid.NewGuid();
        return View(person);
    });

    private async Task<Person> Manageable(Guid id) =>
        await db.People.Include(x => x.Locations).SingleOrDefaultAsync(x => x.Id == id && x.Role != StaffRole.Director)
        ?? throw new StockProblem("Named user not found.", 404);

    private async Task<Guid[]> Assignable(StaffRole role, Guid[]? locations)
    {
        if (role is not (StaffRole.Manager or StaffRole.Staff)) throw new StockProblem("Choose Manager or Staff.");
        var ids = locations?.Distinct().ToArray() ?? [];
        if (ids.Length > 250) throw new StockProblem("Too many assigned locations.");
        if (await db.Locations.CountAsync(x => ids.Contains(x.Id) && x.RetiredUtc == null) != ids.Length)
            throw new StockProblem("Choose active locations.");
        return ids;
    }

    private static PersonView View(Person person) => new(person.Id, person.Username, person.Name, person.Role,
        person.Disabled, person.Locations.Select(x => x.LocationId).ToArray());

    private static string UsernameStem(string name)
    {
        var builder = new StringBuilder();
        foreach (char character in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character)) builder.Append(character);
            else if (char.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark &&
                builder.Length > 0 && builder[^1] != '-') builder.Append('-');
            if (builder.Length >= 55) break;
        }
        var stem = builder.ToString().TrimEnd('-');
        return stem.Length == 0 || stem == "director" ? "staff" : stem;
    }

    private static (string Hash, string? Generated) Issue(string? passcode)
    {
        string? generated = string.IsNullOrEmpty(passcode) ? RandomNumberGenerator.GetHexString(16) : null;
        string value = generated ?? passcode!;
        if (value.Length is < 8 or > 128 || string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
            throw new StockProblem("Use a passcode of 8 to 128 characters.");
        return (Hash(value), generated);
    }

    private static string Hash(string value) => Hasher.HashPassword("", value);

    // Only untouched demonstration shortcuts rotate. A Director reset permanently opts out.
    internal async Task PrepareShortcuts(DemoAccounts demo, bool firstRun)
    {
        var places = await db.Locations.ToListAsync();
        foreach (var profile in demo.Profiles)
        {
            var user = await db.People.SingleOrDefaultAsync(p => p.Username == profile.Username);
            if (firstRun)
            {
                user = new Person { Username = profile.Username, Name = profile.Name, Role = profile.Role,
                    DemoShortcut = true, Locations = places.Where(profile.Assigned)
                        .Select(p => new PersonLocation { LocationId = p.Id }).ToList() };
                db.People.Add(user);
            }
            if (user?.DemoShortcut == true) user.PasscodeHash = Hash(profile.Passcode);
            else profile.Available = false;
        }
    }
}
