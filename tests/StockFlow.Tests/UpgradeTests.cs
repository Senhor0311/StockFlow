using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using static StockFlow.Tests.WorkflowTests;
using static StockFlow.Tests.StockTestHost;
using System.Net;
using System.Security.Cryptography;

namespace StockFlow.Tests;

public sealed class UpgradeTests
{
    private static async Task Fixture(TestStore source)
    {
        using(var app=new StockTestHost(source))
        using(var director=await app.SignIn("director"))
        {
            var (a,_,_)=await Warehouses(director);
            await director.Save<ImportResult>("/initial-loads",new InitialLoadInput(new(2026,1,3),"LOAD",[new("PKG-005",a,7)]));
        }
        await using var db=new StockDb(new DbContextOptionsBuilder<StockDb>().UseSqlite(
            new SqliteConnectionStringBuilder { DataSource=source.Path }.ToString()).Options);
        var a1=await db.Locations.SingleAsync(x=>x.Kind==LocationKind.Warehouse && x.Label=="1");
        var b=await db.Locations.SingleAsync(x=>x.Kind==LocationKind.Warehouse && x.Label=="2");
        var sender=await db.People.SingleAsync(x=>x.Username=="robin");
        var receiver=await db.People.SingleAsync(x=>x.Username=="finn");
        var when=new DateTime(2026,1,5,8,0,0,DateTimeKind.Utc);
        db.Entries.Add(new Entry {Id=91,Kind=EntryKind.Transfer,Code="PKG-005",Unit="pack",Quantity=12,
            FromId=a1.Id,FromLabel="Original 1",ToId=b.Id,ToLabel="Original 2",EffectiveUtc=when,CapturedUtc=when,
            Mover="Historic",CapturedBy="Recorder",Papers=[new Paper{Id=100,Reference="Early",Line="01",Kind=PaperKind.TransferSlip}]});
        for(int i=1;i<=2;i++)
        {
            var h=new Handoff{Id=i,RequestId=Guid.NewGuid(),Reference="SAME",ReferenceKey="SAME",Line="0"+i,LineKey="0"+i,
                Code="PKG-005",Description="Previous bag",Unit="pack",Quantity=5,FromId=a1.Id,ToId=b.Id,
                FromLabel="Original 1",ToLabel="Original 2",SenderId=sender.Id,SenderName=sender.Name,SenderUsername=sender.Username,
                CapturedUtc=when,EffectiveUtc=when};
            if(i==1)
            {
                h.Receipt=new HandoffReceipt{Reference="OTHER",Line="08",ReceiverId=receiver.Id,ReceiverName=receiver.Name,
                    ReceiverUsername=receiver.Username,ToId=b.Id,Quantity=4,CapturedUtc=when,EffectiveUtc=when};
                h.Review=new DifferenceReview{ManagerId=sender.Id,ManagerName=sender.Name,ManagerUsername=sender.Username,
                    Reason="Fictional",Outcome="Filed",CapturedUtc=when};
            }
            db.Handoffs.Add(h);
        }
        await db.SaveChangesAsync();
        // Remove only the new schema in this disposable fictional fixture.
        await source.Sql("DROP TABLE ItemChanges; DROP TABLE Commands; DROP TABLE Reservations; DROP TABLE Decisions; DROP TABLE Counts; DROP TABLE Receipts; DROP TABLE SlipItems; DROP TABLE Slips;");
        SqliteConnection.ClearAllPools();
    }

    private static void Backup(TestStore from,TestStore to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to.Path)!);
        using var input=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=from.Path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
        using var output=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=to.Path,Pooling=false}.ToString());
        input.Open();output.Open();input.BackupDatabase(output);
    }

    [Fact]
    public async Task UpgradeIndependentPapersCompleteOnceBackupRestore()
    {
        using var source=new TestStore();
        await Fixture(source);
        var before=SHA256.HashData(File.ReadAllBytes(source.Path));
        using var copy=new TestStore();
        Backup(source,copy);
        Guid key;
        using(var app=new StockTestHost(copy))
        using(var n=await app.SignIn("finn"))
        using(var mgr=await app.SignIn())
        {
            var slips=await n.Get<SlipView[]>("/slips");
            Assert.Equal(2,slips.Length);
            var pending=slips.Single(s=>s.HandoffId==2);
            Assert.Null(pending.Items[0].Sent);
            Assert.Equal("02",pending.LegacyLine);
            var done=slips.Single(s=>s.HandoffId==1);
            Assert.Equal("OTHER",done.Items[0].Receipt!.LegacyReference);
            Assert.Equal("08",done.Items[0].Receipt!.LegacyLine);
            Assert.Equal("Filed",Assert.Single(done.Items[0].Decisions).Outcome);
            var old=Assert.Single(await n.Get<HistoricalEntry[]>("/archive"));
            Assert.Null(old.Receiver);
            Assert.Equal("Early",Assert.Single(old.Papers).Reference);
            key=pending.Id;
            var path="/slips/"+key+"/receive";
            await n.Save<Posted>(path,Count(pending,5));
            await Denied(n,path,Count(pending,5),HttpStatusCode.Conflict);
            var (a,b,_)=await Warehouses(mgr);
            await Denied(mgr,"/slips",Send(a,b,"same"),HttpStatusCode.Conflict);
            await Denied(mgr,"/slips",Send(a,b,"EARLY"),HttpStatusCode.Conflict);
        }
        using var restored=new TestStore();
        SqliteConnection.ClearAllPools();
        Backup(copy,restored);
        using var restart=new StockTestHost(restored);
        using var user=await restart.SignIn();
        Assert.Equal("Received",(await user.Get<SlipView>("/slips/"+key)).Status);
        Assert.Equal(2,await restored.Sql("SELECT COUNT(*) FROM Slips"));
        Assert.Equal(1,await restored.Sql("SELECT COUNT(*) FROM HandoffReceipts"));
        Assert.Equal(1,await restored.Sql("SELECT COUNT(*) FROM InitialLoadLines"));
        Assert.Equal(1,await restored.Sql("SELECT COUNT(*) FROM Papers WHERE Id=100 AND EntryId=91"));
        Assert.Equal(0,await restored.Sql("SELECT COUNT(*) FROM pragma_foreign_key_check"));
        Assert.Equal(1,await restored.Sql("SELECT COUNT(*) FROM pragma_integrity_check WHERE integrity_check='ok'"));
        Assert.Equal(before,SHA256.HashData(File.ReadAllBytes(source.Path)));
    }
}
