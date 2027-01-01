using System.Text;
using System.Net;
using static StockFlow.Tests.StockTestHost;
using static StockFlow.Tests.WorkflowTests;

namespace StockFlow.Tests;

public sealed class CatalogueTests
{
    internal static void Sample(TestStore store, string noise, string title="Trial bags", bool extra=false)
    {
        File.WriteAllText(store.Report, $"""
            Code,Description,Ignored
            001/a-B,{title},{noise}
            001/a-B,{title},{noise}
            001/A-B,Case matters,{noise}
            dup,One,
            dup,Two,
            missing,,
            ,Missing code,
            """ + (extra ? "\nZZZ,New," : ""));
    }

    [Fact]
    public async Task OnlyTwoFieldsRestartConflictReplayAndRollback()
    {
        using var store=new TestStore();
        const string preview="/catalogue/preview",publish="/catalogue/import",noise="IGNORED-A";
        using (var host=new StockTestHost(store))
        using (var director=await host.SignIn("director"))
        {
            Sample(store,noise);
            var previewResponse = await director.Post(preview,new {});
            Assert.True(previewResponse.Headers.CacheControl!.NoStore);
            var previewText = await previewResponse.Content.ReadAsStringAsync();
            var first=await director.Save<CatalogueResult>(preview,new {});
            Assert.Equal((2,0,0,3,1),(first.Added,first.Updated,first.Unchanged,first.Rejected,first.Conflicts));
            var approved=new Approval(first.Token);
            Sample(store,"IGNORED-B");
            Assert.Equal(first,await director.Save<CatalogueResult>(preview,new {}));
            Assert.Equal(first,await director.Save<CatalogueResult>(publish,approved));
            Assert.Equal(2,(await director.Save<CatalogueResult>(publish,approved)).Unchanged);
            Sample(store,noise,"Updated",true);
            await Denied(director,publish,approved,HttpStatusCode.Conflict);
            var changed=await director.Save<CatalogueResult>(preview,new {});
            Assert.Equal((1,1,1),(changed.Added,changed.Updated,changed.Unchanged));
            await store.Sql("CREATE TRIGGER fail BEFORE INSERT ON Items WHEN NEW.Code='ZZZ' BEGIN SELECT RAISE(ABORT,'test'); END");
            await Denied(director,publish,new Approval(changed.Token),HttpStatusCode.InternalServerError);
            Assert.Equal(1,await store.Sql("SELECT COUNT(*) FROM Items WHERE Description='Trial bags'"));
            await store.Sql("DROP TRIGGER fail");
            await director.Save<CatalogueResult>(publish,new Approval(changed.Token));
            foreach(var marker in new[]{noise,"IGNORED-B"})
            {
                Assert.DoesNotContain(marker,previewText);
                Assert.DoesNotContain(host.Logs.Written,x=>x.Contains(marker));
            }
            File.WriteAllText(store.Report,"unreadable");
            await Denied(director,preview,new {});
            Assert.Equal(3,await store.Sql("SELECT COUNT(*) FROM Items WHERE Unit='' AND Category IS NULL AND Code NOT LIKE 'PKG-%'"));
            Assert.Equal(0,await store.Sql("SELECT (SELECT COUNT(*) FROM Slips)+(SELECT COUNT(*) FROM Balances)+(SELECT COUNT(*) FROM InitialLoads)"));
        }
        using var restart=new StockTestHost(store);
        using var admin=await restart.SignIn("director");
        var item=Assert.Single(await admin.Get<Item[]>("/items?q=Updated"));
        Assert.Equal("001/a-B",item.Code);
        Assert.Equal(item.Code,(await admin.Get<Item[]>("/items?q=001%2Fa-B"))[0].Code);
        using var response=await admin.Read("/items");
        Assert.True(response.Headers.CacheControl!.NoStore);
        var text=await response.Content.ReadAsStringAsync();
        using var read=File.Open(store.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        using var bytes=new MemoryStream();
        await read.CopyToAsync(bytes);
        foreach(var excluded in new[]{noise,"IGNORED-B"})
            Assert.DoesNotContain(excluded,text+Encoding.UTF8.GetString(bytes.ToArray()));
        var (a,_,_)=await Warehouses(admin);
        var input=new InitialLoadInput(new DateOnly(2026,1,1),"COUNT/1",[new(item.Code,a,0,"bundle")]);
        await admin.Save<ImportResult>("/initial-loads",input);
        Assert.True((await admin.Save<ImportResult>("/initial-loads",input)).AlreadySaved);
        Assert.Equal(1,await store.Sql("SELECT COUNT(*) FROM InitialLoadLines"));
    }

    [Fact]
    public async Task SessionRevocationAndPermissions()
    {
        using var store=new TestStore();
        using var host=new StockTestHost(store);
        using var admin=await host.SignIn("director");
        var (a,b,c)=await Warehouses(admin);
        var input=new PersonInput("Jamie Bay",StaffRole.Staff,[a],null);
        var first=await admin.Save<PersonIssued>("/users",input);
        var other=await admin.Save<PersonIssued>("/users",input);
        Assert.Equal("jamie-bay",first.Person.Username);
        Assert.Equal("jamie-bay-2",other.Person.Username);
        var path="/users/"+first.Person.Id;
        using var sam=await host.SignIn("jamie-bay",first.GeneratedPasscode!);
        await admin.Save<PersonView>(path+"/assign",new AssignmentInput(StaffRole.Manager,[c]));
        await Denied(sam,"/slips",Send(a,b),HttpStatusCode.Unauthorized);
        await sam.SignIn("jamie-bay",first.GeneratedPasscode!);
        await Denied(sam,"/slips",Send(a,b),HttpStatusCode.Forbidden);
        var reset=await admin.Save<PersonIssued>(path+"/passcode",new PasscodeInput(null));
        var replacement=reset.GeneratedPasscode!;
        Assert.Equal(HttpStatusCode.Unauthorized,(await sam.Read("/slips")).StatusCode);
        await sam.SignIn("jamie-bay",replacement);
        await admin.Save<PersonView>(path+"/access",new AccessInput(true));
        await Denied(sam,"/slips",Send(c,b),HttpStatusCode.Unauthorized);
        Assert.False(await sam.TrySignIn("jamie-bay",replacement));
        await admin.Save<PersonView>(path+"/access",new AccessInput(false));
        for(int i=0;i<5;i++) Assert.False(await sam.TrySignIn("jamie-bay","bad"));
        Assert.False(await sam.TrySignIn("jamie-bay",replacement));
        await Denied(sam,"/catalogue/preview",new {},HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SameSizeEditRequiresAnotherPreview()
    {
        using var store = new TestStore();
        using var host = new StockTestHost(store);
        using var director = await host.SignIn("director");
        Sample(store, "unused");
        var preview = await director.Save<CatalogueResult>("/catalogue/preview", new {});
        Sample(store, "unused", "Other bags");
        await Denied(director, "/catalogue/import", new Approval(preview.Token), HttpStatusCode.Conflict);
        Assert.Empty(await director.Get<Item[]>("/items?q=001%2F"));
        var current = await director.Save<CatalogueResult>("/catalogue/preview", new {});
        Assert.NotEqual(preview.Token, current.Token);
        await director.Save<CatalogueResult>("/catalogue/import", new Approval(current.Token));
        var results = await director.Get<Item[]>("/items?q=001%2Fa-B");
        Assert.Equal("Other bags", results.Single(x => x.Code == "001/a-B").Description);
    }
}
