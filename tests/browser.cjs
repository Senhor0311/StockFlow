// Local fictional browser rehearsal. Run after a Debug build.
const {chromium} = require("playwright");
const {spawn} = require("node:child_process");
const fs = require("node:fs"), path = require("node:path"), os = require("node:os");
const assert = require("node:assert/strict");
const id = require("node:crypto").randomUUID();
const root = path.join(os.tmpdir(), "stockflow-test-" + id.replaceAll("-", ""));
const project = path.resolve(__dirname, "../src/StockFlow");
fs.mkdirSync(root);
fs.copyFileSync(path.join(project, "Samples/catalogue.csv"), path.join(root, "catalogue.csv"));
const url = "http://127.0.0.1:5186";
const server = spawn("dotnet", ["bin/Debug/net10.0/StockFlow.dll"], {
  cwd:project, windowsHide:true, env:{...process.env,StockFlow__TestId:id,StockFlow__Examples:"true",
    Logging__LogLevel__Default:"Information"}
});
server.stderr.pipe(process.stderr);
let listening = false;
server.stdout.on("data", data => { if(data.toString().includes("Now listening on: "+url)) listening = true; });
async function rehearse(){
  
  const context = await chromium.launchPersistentContext("",{channel:"chrome",headless:true,viewport:{width:1366,height:850}});
  const page = await context.newPage();
  page.setDefaultTimeout(16000);page.on("response",x=>{if(x.status()>=400)console.log(x.status(),x.url())});
  page.on("pageerror",e=>console.error(e.message));
  page.on("console",e=>{if(e.type()==="error")console.log(e.text().slice(0,180))});
  const button = name => page.getByRole("button",{name,exact:true});
  const click = name => button(name).click();
  const field = label => page.getByLabel(label,{exact:true});
  const seen = text => page.getByText(text,{exact:false}).first().waitFor();
  async function login(name){
    await page.locator("button.demo-account").filter({hasText:name}).click();
    await button("History").waitFor();
    await page.locator("nav button:enabled").first().waitFor();
  }
  async function capture(name){
    const selection = process.env.STOCKFLOW_SCREENSHOTS;
    if(selection !== "1" && !selection?.split(",").includes(name))return;
    await page.mouse.move(1,1);
    await page.evaluate(()=>window.scrollTo(0,0));
    await page.waitForTimeout(250);
    await page.screenshot({path:path.join(__dirname,"../docs/screenshots",name+".png"),fullPage:true});
  }
  const summary = () => page.locator(".summary").filter({hasText:"SF-210"});
  try{
    for(let i=0;i<100;i++){
      if(server.exitCode!=null)throw Error("App failed to start");
      if(listening)break;
      await new Promise(r=>setTimeout(r,400));
    }
    assert(listening, "Local test server did not bind");
    await page.goto(url);
    assert.equal((await page.title()).includes("StockFlow"),true);
    await field("Username").waitFor();
    await capture("login");
    for(const name of ["Tess Brook","Iris Vale","Robin Lake","Finn Reed","Ellis Pine"]){
      await login(name);
      assert.equal(await page.locator(".session span").innerText(),name);
      await click("Switch account");
      await field("Username").waitFor();
    }
    console.log("All five Demo account buttons signed in and out");
    const manifest=await (await page.request.get(url+"/app.webmanifest")).json();
    assert.equal(manifest.display,"standalone"); assert.equal(manifest.start_url,"/");
    for(const icon of manifest.icons){
      const img=await (await page.request.get(url+icon.src)).body();
      assert.equal(img.readUInt32BE(16)+"x"+img.readUInt32BE(20),icon.sizes);
    }
    const cdp = await context.newCDPSession(page);
    const install = await cdp.send("Page.getInstallabilityErrors");
    console.log("Chrome installability", install.installabilityErrors.map(x=>x.errorId));
    assert.equal(await page.evaluate(async()=> (await caches.keys()).length),0);
    await login("Iris Vale");
    await click("Send stock");
    await context.setOffline(true);
    await seen("Disconnected");
    await context.setOffline(false);
    await page.locator("#network").getByText("Connected",{exact:true}).or(page.locator("#network").filter({hasText: /^Connected$/})).first().waitFor();
    await field("Slip number").fill("SF-210");
    await page.locator("select").nth(0).selectOption({label:"Warehouse 1"});
    await page.locator("select").nth(1).selectOption({label:"Warehouse 2"});
    for(const [code,quantity] of [["PKG-005","25"],["PKG-032","10"],["PKG-056","6"]]){
      await field("Find a product").fill(code==="PKG-032" ? "Brown 48" : code);
      await page.locator(".hit").filter({hasText:code}).waitFor();
      if(code==="PKG-032") await capture("dispatch");
      await page.locator(".hit").filter({hasText:code}).click();
      await page.locator("section.panel").filter({has:page.locator("strong").filter({hasText:code})}).getByLabel("Quantity").fill(quantity);
    }
    await click("Review slip");
    await button("Confirm send").waitFor();
    await capture("multi-item");
    let dropped=false;
    await page.route("**/api/stock/slips",async route=>{
      if(!dropped&&route.request().method()==="POST"){
        const response=await route.fetch(); assert.equal(response.status(),200);
        dropped=true;await route.abort();return;
      }
      await route.continue();
    });
    await click("Confirm send");
    await click("Check server and retry identical request");
    await seen("Saved · Awaiting receipt");
    assert.equal(await summary().count(),1);
    await click("Receive stock");
    await seen("No slips here");
    assert.equal(await summary().count(),0);
    await click("Send stock");
    await field("Slip number").fill("discard-on-switch");
    const other = await context.newPage();
    await other.goto(url);
    await other.getByRole("button",{name:"History",exact:true}).waitFor();
    await click("Switch account");
    await other.getByLabel("Username").waitFor();
    await other.close();
    await page.setViewportSize({width:768,height:1024});
    await login("Finn Reed");
    assert(!await page.locator("body").innerText().then(t=>t.includes("discard-on-switch")));
    await summary().click();
    await page.locator(".group").first().waitFor();
    await page.setViewportSize({width:390,height:844});
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
    await page.setViewportSize({width:768,height:1024});
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
    await capture("tablet");
    await page.setViewportSize({width:1366,height:850});
    await field("Find a slip").fill("SF-210");
    await capture("receiving");
    const counts=page.locator('.group input[inputmode=decimal]');
    await counts.first().waitFor();
    assert.equal(await counts.count(),3);
    assert.equal(await page.locator("body").innerText().then(t=>t.includes("Sent 25")),false);
    for(let i=0;i<3;i++){
      assert.equal(await counts.nth(i).inputValue(),"");
      await counts.nth(i).fill(["24","10","6"][i]);
    }
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
    await click("Confirm receipt");
    await seen("1 pack short");
    assert.equal(await page.getByText("Matched",{exact:true}).count(),2);
    await click("Switch account");
    await login("Robin Lake");
    await click("History");
    await summary().waitFor();
    await capture("dashboard");
    await click("Review differences");
    await field("Find a slip").fill("SF-210");
    await summary().click();
    await page.locator("article").filter({hasText:"SF-210"}).getByText("Add manager review").first().click();
    await field("Reason").fill("Fictional torn pack");
    await field("Resolution").fill("Filed with slip");
    await capture("review");
    await click("Save review");
    await seen("Reviewed by Robin Lake");
    await field("Find a slip").fill("SF-210");
    await capture("history");
    await click("Switch account");
    await login("Ellis Pine");
    await page.getByText("Named users",{exact:true}).click();
    await click("iris");
    await field("Name").waitFor();
    await capture("users");
    await click("New user");
    await field("Name").fill("Sample User");
    await click("Create account");
    await seen("Saved sample-user");
    await page.getByText("Product catalogue",{exact:true}).click();
    await page.getByText("Import sample catalogue",{exact:true}).click();
    await click("Preview sample");
    await seen("3 added");
    await click("Import valid products");
    await button("Import valid products").waitFor({state:"hidden"});
    await field("Find by code or description").fill("PKG-091");
    await seen("Paper packing cord 25 m");
    await field("Product code").fill("00/A-42");
    await field("Description").fill("Fictional test stock");
    await click("Add item");
    await seen("Added 00/A-42");
    await page.locator(".product-row summary").click();
    await click("Confirm removal of 00/A-42");
    await seen("Removed 00/A-42");
    await page.locator('select').filter({has:page.locator('option[value="removed"]')}).selectOption("removed");
    await click("Restore item");
    await seen("Restored 00/A-42");
    await page.getByText("Locations",{exact:true}).click();
    await field("New label").fill("045");
    await click("Add location");
    await seen("Location added.");
    const place=page.locator(".row").filter({hasText:"Warehouse 045"});
    await place.locator("summary").click();
    await click("Confirm removal of Warehouse 045");
    await seen("Location removed.");
    await place.locator("summary").click();
    await click("Confirm restore");
    await seen("Location restored.");
    console.log("Director added, removed and restored a product and location");
    await click("Switch account");
    await field("Username").waitFor();
    assert.equal(await page.evaluate(async()=> (await caches.keys()).length),0);
    await page.goBack();
    await field("Username").waitFor();
    assert.equal(await page.locator("#desk").count(),0);
    console.log("Desktop, tablet viewport, manifest, icons, switch, lost response, receipt, review and administration passed");
  }catch(e){console.log("Browser test failed at",page.url().split("?")[0]);throw e;}
  finally{await context.close();}
}
server.once("exit",()=>{
  for(const file of ["catalogue.csv","stockflow.db","stockflow.db-wal","stockflow.db-shm","stockflow.db-journal"]){
    const target = path.join(root,file);
    if(fs.existsSync(target))fs.unlinkSync(target);
  }
  fs.rmdirSync(root);
});
rehearse().catch(e=>{console.error(e);process.exitCode=1;}).finally(()=>server.kill());
