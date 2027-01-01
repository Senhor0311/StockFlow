using System.Security.Cryptography;

namespace StockFlow;

public sealed class DemoProfile(string username, string name, StaffRole role, string access, Func<Location, bool> assigned)
{
    public string Username { get; } = username;
    public string Name { get; } = name;
    public StaffRole Role { get; } = role;
    public string Access { get; } = access;
    public Func<Location, bool> Assigned { get; } = assigned;
    public string Passcode { get; } = RandomNumberGenerator.GetHexString(32);
    public bool Available { get; internal set; } = true;
}

// Public shortcuts for a disposable local demo. Each process gets fresh values.
public sealed class DemoAccounts
{
    public DemoProfile[] Profiles { get; } =
    [
        new("iris", "Iris Vale", StaffRole.Staff, "Dispatch · Warehouse 1",
            p => p.Kind == LocationKind.Warehouse && p.Label == "1" || p.Kind == LocationKind.Container && p.Label is "1" or "2"),
        new("finn", "Finn Reed", StaffRole.Staff, "Receiving · Warehouse 2",
            p => p.Kind == LocationKind.Warehouse && p.Label == "2"),
        new("tess", "Tess Brook", StaffRole.Staff, "Warehouse 3",
            p => p.Kind == LocationKind.Warehouse && p.Label == "3" || p.Kind == LocationKind.Container && p.Label is "3" or "4"),
        new("robin", "Robin Lake", StaffRole.Manager, "Manager", _ => true),
        new("director", "Ellis Pine", StaffRole.Director, "Director", _ => false)
    ];
}
