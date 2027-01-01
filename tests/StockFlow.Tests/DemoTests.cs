using static System.Net.HttpStatusCode;
using static StockFlow.Tests.WorkflowTests;

namespace StockFlow.Tests;

public sealed class DemoTests
{
    [Fact]
    public async Task ExamplesAndAccessSurviveRestart()
    {
        using var store = new TestStore();
        using (var host = new StockTestHost(store, examples: true))
        {
            using var guest = host.Session();
            Assert.Equal(Unauthorized, (await guest.Read("/slips")).StatusCode);
            using var staff = await host.SignIn("iris");
            using var receiver = await host.SignIn("finn");
            using var manager = await host.SignIn();
            using var admin = await host.SignIn("director");
            Assert.Equal(90, await store.Sql("SELECT COUNT(*) FROM Items WHERE Code LIKE 'PKG-%'"));
            Assert.Equal(7, (await staff.Get<PlaceView[]>("/locations")).Length);
            Assert.Contains(await staff.Get<Item[]>("/items?q=packaging%20tape"), x => x.Code == "PKG-032");
            var history = await manager.Get<SlipView[]>("/slips");
            Assert.Equal(6, history.Length);
            Assert.Single(history.Single(x => x.Number == "SF-101").Items[0].Decisions);
            Assert.Equal("Received", history.Single(x => x.Number == "SF-102").Status);
            Assert.Equal(2m, history.Single(x => x.Number == "SF-103").Items[0].Difference);
            Assert.Equal(-2m, history.Single(x => x.Number == "SF-104").Items[0].Difference);
            Assert.Single(await manager.Get<HistoricalEntry[]>("/archive"));
            var pending = (await receiver.Get<SlipView[]>("/slips")).Where(x => x.Status == "Awaiting receipt").ToArray();
            Assert.Equal(2, pending.Length);
            Assert.All(pending.SelectMany(x => x.Items), x => Assert.True(x.CanReceive && x.Sent == null));
            var (a,b,c) = await Warehouses(staff);
            await Denied(staff,"/slips",Send(c,b),Forbidden);
            await Denied(staff,"/catalogue/preview",new {},Forbidden);
            var sent = await staff.Save<Posted>("/slips",Send(a,b));
            var path = "/slips/" + sent.SlipId;
            var blind = await receiver.Get<SlipView>(path);
            await Denied(staff, path + "/receive", Count(blind,25,10,6), Forbidden);
            Assert.Equal("Received",(await receiver.Save<Posted>(path + "/receive",Count(blind,25,10,6))).Status);
            var iris = (await admin.Get<PersonView[]>("/users")).Single(p => p.Username == "iris");
            await admin.Save<PersonView>($"/users/{iris.Id}/access", new AccessInput(true));
            Assert.Equal(Unauthorized, (await staff.Read("/slips")).StatusCode);
        }
        using var again = new StockTestHost(store, examples: true);
        using var session = again.Session();
        Assert.False(await session.TrySignIn("iris"));
        using var reader = await again.SignIn();
        Assert.Equal(7, (await reader.Get<SlipView[]>("/slips")).Length);
        Assert.Equal(0, await store.Sql("SELECT COUNT(*) FROM pragma_foreign_key_check"));
    }

    [Fact]
    public async Task ResetReplacesShortcutWithoutBeingUndoneAtStartup()
    {
        using var store = new TestStore();
        string replacement;
        using (var host = new StockTestHost(store))
        using (var director = await host.SignIn("director"))
        using (var original = await host.SignIn("tess"))
        {
            var tess = (await director.Get<PersonView[]>("/users")).Single(p => p.Username == "tess");
            var issued = await director.Save<PersonIssued>($"/users/{tess.Id}/passcode", new PasscodeInput(null));
            replacement = issued.GeneratedPasscode!;
            Assert.Equal(Unauthorized, (await original.Read("/slips")).StatusCode);
            using var guest = host.Session();
            Assert.DoesNotContain("Tess Brook", await guest.Html("/SignIn"));
        }
        using var restart = new StockTestHost(store);
        using var client = restart.Session();
        Assert.DoesNotContain("Tess Brook", await client.Html("/SignIn"));
        await client.SignIn("tess", replacement);
    }
}
