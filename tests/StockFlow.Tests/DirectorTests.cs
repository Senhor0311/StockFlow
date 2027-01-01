using static StockFlow.Tests.StockTestHost;
using static StockFlow.Tests.WorkflowTests;
using static System.Net.HttpStatusCode;

namespace StockFlow.Tests;

public sealed class DirectorTests
{
    [Fact]
    public async Task OpeningTheSignInPageDoesNotCountAsAPasswordAttempt()
    {
        using var store = new TestStore();
        using var host = new StockTestHost(store);
        using var client = host.Session();
        for (int i = 0; i < 42; i++) Assert.Contains("Try a Demo account", await client.Html("/SignIn"));
        await client.SignIn("director");
        Assert.Equal("Director", (await client.Get<LoginView>("/session")).Role);
    }

    [Fact]
    public async Task ProductsAndLocationsAreDirectorOnlyAndReversible()
    {
        using var store = new TestStore();
        var input = new NewItem("00/Ab-07", "Fictional product", "pack");
        var key = new ProductKey(input.Code);
        Guid location;
        Guid slip;
        using (var host = new StockTestHost(store))
        using (var director = await host.SignIn("director"))
        using (var manager = await host.SignIn())
        using (var staff = await host.SignIn("finn"))
        {
            var (a, b, _) = await Warehouses(manager);
            foreach (var user in new[] { manager, staff })
            {
                await Denied(user, "/items", input, Forbidden);
                await Denied(user, "/items/remove", key, Forbidden);
                await Denied(user, "/items/restore", key, Forbidden);
                Assert.Equal(Forbidden, (await user.Read("/items/removed")).StatusCode);
                await Denied(user, "/locations", new PlaceInput(LocationKind.Container,"z"), Forbidden);
                await Denied(user, $"/locations/{a}/retire", new {}, Forbidden);
                await Denied(user, $"/locations/{a}/restore", new {}, Forbidden);
            }
            Assert.Equal(BadRequest, (await director.Post("/items",input,false)).StatusCode);
            await Denied(director, "/items", new NewItem("","missing"));
            await Denied(director, "/items", new NewItem("invalid","  "));
            var item = await director.Save<Item>("/items",input);
            Assert.Equal(input.Code,item.Code);
            await Denied(director,"/items",input,Conflict);
            var request = Send(a,b) with { Items = [new(item.Code,"pack",a,b,2)] };
            slip = (await manager.Save<Posted>("/slips",request)).SlipId;
            await Denied(director,"/items/remove",key,Conflict);
            var blind = await staff.Get<SlipView>("/slips/"+slip);
            await staff.Save<Posted>($"/slips/{slip}/receive",Count(blind,2));
            await director.Save<Item>("/items/remove",key);
            Assert.Empty(await manager.Get<Item[]>("/items?q=00%2FAb-07"));
            await Denied(director,"/items",input,Conflict);
            await Denied(manager,"/slips",request with {RequestId=Guid.NewGuid(), Number="FRESH"});
            await Denied(director,"/initial-loads",new InitialLoadInput(new(2026,1,1),"Paper",[new(item.Code,a,1)]));
            await Denied(director,"/initial-loads/preview",new InitialCsvInput("Code,Location,Quantity\n00/Ab-07,Warehouse 1,2",","));
            location = await director.Save<Guid>("/locations",new PlaceInput(LocationKind.Container,"0015"));
            await director.Save<Guid>($"/locations/{location}/retire",new {});
        }
        using var restart = new StockTestHost(store);
        using var admin = await restart.SignIn("director");
        using var person = await restart.SignIn();
        Assert.DoesNotContain(await person.Get<PlaceView[]>("/locations"), x=>x.Id==location);
        Assert.Equal(input.Code, Assert.Single(await admin.Get<Item[]>("/items/removed")).Code);
        var evidence = Assert.Single((await person.Get<SlipView>("/slips/"+slip)).Items);
        Assert.Equal(input.Description, evidence.Description);
        Assert.Equal(2m,evidence.Received);
        await admin.Save<Item>("/items/restore",key);
        Assert.Equal(input.Code, Assert.Single(await person.Get<Item[]>("/items?q=00%2FAb-07")).Code);
        Assert.Equal(location,await admin.Save<Guid>($"/locations/{location}/restore",new {}));
        Assert.Contains(await person.Get<PlaceView[]>("/locations"), x=>x.Id==location && x.Label=="0015");
        Assert.Equal(3, await store.Sql("SELECT COUNT(*) FROM ItemChanges"));
    }

    [Fact]
    public async Task ExistingSchemaUpgradesWithoutReactivatingProductsOnImport()
    {
        using var store = new TestStore();
        using (var original = new StockTestHost(store))
        using (var admin = await original.SignIn("director"))
        {
            CatalogueTests.Sample(store,"fake");
            var preview=await admin.Save<CatalogueResult>("/catalogue/preview",new {});
            await admin.Save<CatalogueResult>("/catalogue/import",new Approval(preview.Token));
            await store.Sql("DROP TABLE ItemChanges");
        }
        using var upgraded = new StockTestHost(store);
        using var director = await upgraded.SignIn("director");
        Assert.Equal(2,(await director.Get<Item[]>("/items?q=001%2F")).Length);
        await director.Save<Item>("/items/remove",new ProductKey("001/a-B"));
        var next=await director.Save<CatalogueResult>("/catalogue/preview",new {});
        await director.Save<CatalogueResult>("/catalogue/import",new Approval(next.Token));
        Assert.Equal("001/A-B", Assert.Single(await director.Get<Item[]>("/items?q=001%2F")).Code);
        Assert.Equal("001/a-B", Assert.Single(await director.Get<Item[]>("/items/removed")).Code);
    }
}
