using System.Net;
using static StockFlow.Tests.StockTestHost;
using static System.Net.HttpStatusCode;

[assembly: CollectionBehavior(DisableTestParallelization = true)]
namespace StockFlow.Tests;

public sealed class WorkflowTests
{
    internal static async Task<(Guid A,Guid B,Guid C)> Warehouses(StockClient client)
    {
        var p = await client.Get<PlaceView[]>("/locations");
        Guid Id(string n) => p.Single(x => x.Kind == LocationKind.Warehouse && x.Label == n).Id;
        return (Id("1"),Id("2"),Id("3"));
    }
    internal static SendInput Send(Guid a,Guid b,string n="SF-T01") => new(Guid.NewGuid(),n,DateTimeOffset.UtcNow.AddMinutes(-2),
        [new("PKG-005","pack",a,b,25),new("PKG-032","roll",a,b,10),new("PKG-056","each",a,b,6)]);
    internal static ReceiveInput Count(SlipView s, params decimal[] values) => new(Guid.NewGuid(),DateTimeOffset.UtcNow,
        s.Items.Select(x => x.ToId).Distinct().ToArray(),s.Items.Select((r,i)=>new CountInput(r.Id,values[i])).ToArray());
    internal static async Task Denied(StockClient client,string path,object input,HttpStatusCode status=BadRequest)
    {
        using var response = await client.Post(path,input);
        Assert.Equal(status,response.StatusCode);
    }

    [Fact]
    public async Task BlindSwitchReviewAndRestart()
    {
        using var store = new TestStore();
        using (var host = new StockTestHost(store))
        using (var client = await host.SignIn())
        {
            var (a,b,_) = await Warehouses(client);
            var input=Send(a,b);
            var posted=await client.Save<Posted>("/slips",input);
            var path="/slips/"+posted.SlipId;
            var send=Assert.Single(await client.Get<SlipView[]>("/slips"));
            Assert.Equal("SF-T01",send.Number);
            Assert.All(send.Items,x=>Assert.False(x.CanReceive));
            await Denied(client,path+"/receive",Count(send,24,10,6),Forbidden);
            await client.Switch("finn");
            var blind=await client.Get<SlipView>(path);
            Assert.All(blind.Items.Concat(Assert.Single(await client.Get<SlipView[]>("/slips")).Items),
                r=>Assert.True(r.CanReceive && r.Sent==null && r.Difference==null && r.Received==null));
            Assert.DoesNotContain("PKG-005",await client.Html("/"));
            var receipt=Count(blind,24,10,6);
            var result=await client.Save<Posted>(path+"/receive",receipt);
            Assert.Equal("Count differs",result.Status);
            Assert.Equal(result,await client.Save<Posted>(path+"/receive",receipt));
            await Denied(client,path+"/receive",receipt with {Effective=DateTimeOffset.UtcNow.AddMinutes(-1)},Conflict);
            Assert.Equal(result,(await client.Get<Lookup>("/requests/receive/"+receipt.RequestId)).Result);
            var review=new ReviewInput(Guid.NewGuid(),blind.Items[0].Id,"Damaged","Checked",24,"Recount 1");
            await Denied(client,path+"/review",review,Forbidden);
            await client.Switch("robin");
            await client.Save<Posted>(path+"/review",review);
            await client.Save<Posted>(path+"/review",review);
            Assert.Equal(posted,await client.Save<Posted>("/slips",input));
        }
        using var restart = new StockTestHost(store);
        using var mgr=await restart.SignIn();
        var s=Assert.Single(await mgr.Get<SlipView[]>("/slips"));
        Assert.Equal(new decimal?[]{-1,0,0},s.Items.Select(x=>x.Difference));
        Assert.Equal(25,s.Items[0].Sent);
        Assert.Equal(24,s.Items[0].Received);
        Assert.Contains("Robin",s.Sender);
        Assert.Contains("Finn",s.Items[0].Receipt!.Receiver);
        Assert.Equal(s.SenderId,Assert.Single(s.Items[0].Decisions).ManagerId);
    }

    [Fact]
    public async Task MultiRouteRightsAtomicGroupsAndRace()
    {
        using var store=new TestStore();
        using var host=new StockTestHost(store);
        using var sender=await host.SignIn();
        using var n=await host.SignIn("finn");
        using var t=await host.SignIn("tess");
        using var director=await host.SignIn("director");
        var issued=await director.Save<PersonIssued>("/users", new PersonInput("Riley Frost", StaffRole.Manager,
            (await director.Get<PlaceView[]>("/locations")).Select(x => x.Id).ToArray(), null));
        using var both=await host.SignIn(issued.Person.Username, issued.GeneratedPasscode!);
        var (a,b,c)=await Warehouses(sender);
        var input=Send(a,b," 00/a ");
        input.Items![2]=input.Items[2] with {FromId=b,ToId=c};
        var slip=await sender.Save<Posted>("/slips",input);
        await Denied(sender,"/slips",Send(b,a,"00/A"),Conflict);
        await Denied(sender,"/slips",Send(a,c,"00/a"),Conflict);
        await Denied(sender,"/slips",input with { Number="different" },Conflict);
        var path="/slips/"+slip.SlipId;
        var ns=await n.Get<SlipView>(path);
        Assert.Equal(2,ns.Items.Length);
        Assert.DoesNotContain("Warehouse 3",await n.Html("/api/stock/slips"));
        var all=await both.Get<SlipView>(path);
        await Denied(n,path+"/receive",Count(all,25,10,6),Forbidden);
        var half=Count(ns,24,11);
        await Denied(n,path+"/receive",half with {Counts=[half.Counts![0]]});
        await Denied(n,path+"/receive",half with {Counts=[half.Counts![0],half.Counts[0]]});
        await Denied(n,path+"/receive",half with {Counts=[half.Counts![0],new(Guid.NewGuid(),0)]});
        Assert.Equal("Partly received",(await n.Save<Posted>(path+"/receive",half)).Status);
        var partial=await sender.Get<SlipView>(path);
        Assert.True(partial.Differs);
        Assert.Equal(new decimal?[]{-1,1,null},partial.Items.Select(r=>r.Difference));
        await Denied(both,path+"/receive",Count(all,25,10,6),Conflict);
        Assert.Equal("Count differs",(await t.Save<Posted>(path+"/receive",Count(await t.Get<SlipView>(path),0))).Status);
        foreach (var number in new[]{"ALL","RACE"})
        {
            var next=await sender.Save<Posted>("/slips",input with {RequestId=Guid.NewGuid(),Number=number});
            path="/slips/"+next.SlipId;
            var group=Count(await both.Get<SlipView>(path),25,10,6);
            if (number=="ALL") Assert.Equal("Received",(await both.Save<Posted>(path+"/receive",group)).Status);
            else
            {
                var one=Count(await n.Get<SlipView>(path),25,10);
                var race=await Task.WhenAll(Task.Run(()=>both.Post(path+"/receive",group)),Task.Run(()=>n.Post(path+"/receive",one)));
                Assert.Single(race,x=>x.IsSuccessStatusCode);
                Assert.Single(race,x=>x.StatusCode==Conflict);
                Assert.Equal(2,(await sender.Get<SlipView>(path)).Items.Count(x=>x.ToId==b && x.Receipt!=null));
            }
        }
    }

    [Fact]
    public async Task BadRowsReplayAndForcedRollback()
    {
        using var store=new TestStore();
        using var host=new StockTestHost(store);
        using var sender=await host.SignIn();
        using var n=await host.SignIn("finn");
        var (a,b,c)=await Warehouses(sender);
        var send=Send(a,b);
        var first=send.Items![0];
        await Denied(n,"/slips",send with {Items=[first with {FromId=b,ToId=c},first]},Forbidden);
        await Denied(sender,"/slips",send with {Items=[]});
        await Denied(sender,"/slips",send with {Items=[first,first]});
        foreach(var bad in new[]{first with {Quantity=0},first with {Quantity=null},first with {Quantity=-1},
            first with {Quantity=1.2345m},first with {ToId=a},first with {Unit="box"},first with {Code="pkg-005"}})
            await Denied(sender,"/slips",send with {Items=[bad]});
        await store.Sql("CREATE TRIGGER fail BEFORE INSERT ON SlipItems WHEN NEW.Position=2 BEGIN SELECT RAISE(ABORT,'test'); END");
        await Denied(sender,"/slips",send,InternalServerError);
        Assert.Equal(0,await store.Sql("SELECT COUNT(*) FROM Slips"));
        await store.Sql("DROP TRIGGER fail");
        var taps=await Task.WhenAll(sender.Save<Posted>("/slips",send),sender.Save<Posted>("/slips",send));
        Assert.Equal(taps[0],taps[1]);
        var s=Assert.Single(await n.Get<SlipView[]>("/slips"));
        var path="/slips/"+s.Id+"/receive";
        var receipt=Count(s,25,10,6);
        foreach(var value in new decimal?[]{null,-1,0.0001m})
            await Denied(n,path,receipt with {Counts=[receipt.Counts![0] with {Quantity=value},..receipt.Counts.Skip(1)]});
        await store.Sql("CREATE TRIGGER fail BEFORE INSERT ON Counts WHEN (SELECT COUNT(*) FROM Counts)=1 BEGIN SELECT RAISE(ABORT,'test'); END");
        await Denied(n,path,receipt,InternalServerError);
        Assert.Equal(0,await store.Sql("SELECT COUNT(*) FROM Receipts"));
        Assert.Equal(0,await store.Sql("SELECT COUNT(*) FROM Counts"));
        await store.Sql("DROP TRIGGER fail");
        Assert.Equal("Received",(await n.Save<Posted>(path,receipt)).Status);
        await Denied(n,path,Count(s,25,10,6),Conflict);
    }

    [Fact]
    public async Task RolesLabelsAndUnitFromPaper()
    {
        using var store=new TestStore();
        using var host=new StockTestHost(store);
        using var mgr=await host.SignIn();
        using var director=await host.SignIn("director");
        using var n=await host.SignIn("finn");
        var (a,b,c)=await Warehouses(mgr);
        var item=new SendRow("PKG-090","carton",a,b,0.001m);
        var send=Send(a,b) with {Items=[item]};
        await Denied(director,"/slips",send,Forbidden);
        await Denied(mgr,"/slips",send with {Items=[item with {Unit=""}]});
        Assert.Equal(Unauthorized,await mgr.Stale(send));
        Assert.Equal(BadRequest,(await mgr.Post("/slips",send,false)).StatusCode);
        await Denied(mgr,"/users",new PersonInput("Fake",StaffRole.Manager,[a],null),Forbidden);
        await Denied(mgr,"/catalogue/preview",new {},Forbidden);
        await Denied(mgr,"/locations",new PlaceInput(LocationKind.Container,"Z"),Forbidden);
        await Denied(mgr,"/handoffs",new {},Gone);
        var slip=await mgr.Save<Posted>("/slips",send);
        await Denied(director,$"/locations/{a}/retire",new {},Conflict);
        await Denied(director,$"/locations/{b}/retire",new {},Conflict);
        await director.Save<Guid>($"/locations/{a}/rename",new LabelInput("East"));
        var before=await n.Get<SlipView>("/slips/"+slip.SlipId);
        Assert.Equal("Warehouse 1",before.Items[0].From);
        Assert.Equal("carton",before.Items[0].Unit);
        await n.Save<Posted>($"/slips/{slip.SlipId}/receive",Count(before,0));
        await director.Save<Guid>($"/locations/{a}/retire",new {});
        foreach (var label in new[] { "07", "7", "A" })
            await director.Save<Guid>("/locations", new PlaceInput(LocationKind.Container, label));
        var labels=(await mgr.Get<PlaceView[]>("/locations")).Select(p=>p.Label);
        Assert.Contains("07",labels);Assert.Contains("7",labels);Assert.Contains("A",labels);
        await Denied(mgr,"/slips",Send(a,c,"NEW"));
    }

    [Fact]
    public async Task OtherSlipRowsAndFreshNumberAtAnotherSource()
    {
        using var store=new TestStore();
        using var host=new StockTestHost(store);
        using var mgr=await host.SignIn();
        using var n=await host.SignIn("finn");
        var (a,b,c)=await Warehouses(mgr);
        var send=Send(a,b,"0008");
        var one=await mgr.Save<Posted>("/slips",send);
        var two=await mgr.Save<Posted>("/slips",Send(c,b,"0008"));
        var s=await n.Get<SlipView>("/slips/"+one.SlipId);
        var other=await n.Get<SlipView>("/slips/"+two.SlipId);
        var receipt=Count(s,25,10,6);
        var path="/slips/"+one.SlipId+"/receive";
        await Denied(n,path,Count(other,25,10,6));
        await Denied(n,path,receipt with {Counts=[..receipt.Counts!,new(other.Items[0].Id,0)]});
        await Denied(n,path,receipt with {Destinations=[b,b]});
        await Denied(n,path,receipt with {Counts=[]});
        await Denied(n,path,receipt with {Effective=send.Effective.AddMinutes(-1)});
        await Denied(n,path,new{receipt.RequestId,receipt.Counts,receipt.Destinations,receipt.Effective,SenderId=Guid.NewGuid()});
        Assert.Equal(0,await store.Sql("SELECT COUNT(*) FROM Counts"));
        await n.Save<Posted>(path,receipt);
        await Denied(n,"/slips/"+two.SlipId+"/receive",Count(other,25,10,6) with {RequestId=receipt.RequestId},Conflict);
        using var admin=await host.SignIn("director");
        var access=await admin.Get<PersonView[]>("/users");
        var finn=access.Single(p=>p.Username=="finn");
        await admin.Save<PersonView>("/users/"+finn.Id+"/assign",new AssignmentInput(StaffRole.Staff,[c]));
        await Denied(n,"/slips/"+two.SlipId+"/receive",Count(other,25,10,6),Unauthorized);
        using var changed=await host.SignIn("finn");
        Assert.Empty(await changed.Get<SlipView[]>("/slips"));
        Assert.Equal(NotFound,(await changed.Read("/slips/"+two.SlipId)).StatusCode);
    }
}
