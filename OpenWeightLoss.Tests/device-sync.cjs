// Run from the repository root after building the Android APK. Needs Playwright and JDK 17.
const engine = process.env.OWL_BROWSER || 'chromium';
const browserType = require('playwright')[engine];
const {spawn,execFileSync} = require('node:child_process');
const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict');
const temp = fs.mkdtempSync(path.join(require('node:os').tmpdir(),'owl-test-'));
const cp = temp+path.delimiter+'OpenWeightLoss.Android/bin/dependencies/*';
const main = 'org.openweightloss.app.LocalPeer';
const origin = 'http://127.0.0.1:42762';
const site = require('node:http').createServer((req,res) => {
    const asset = new URL(req.url,origin).pathname.slice(1) || 'index.html';
    const file = process.env.OWL_DEV_JS && /^[a-z-]+[.]js$/.test(asset) ? path.join('OpenWeightLoss.Web/wwwroot',asset) : path.join(temp,'assets',asset);
    if (!fs.existsSync(file) || !fs.statSync(file).isFile()) return res.writeHead(404).end();
    const types = {js:'text/javascript',wasm:'application/wasm',css:'text/css',json:'application/json',html:'text/html',svg:'image/svg+xml'};
    res.setHeader('Content-Type',types[asset.split('.').pop()] || 'application/octet-stream');
    // Non-Chromium test engines have no host-resolver-rules option.
    if (engine !== 'chromium' && asset === 'lan.js')
        return res.end(fs.readFileSync(file,'utf8').replace("alias + '.local'", "'127.0.0.1'"));
    fs.createReadStream(file).pipe(res);
});
const click = (page,name) => page.getByRole('button',{name,exact:true}).last().click();
const check = (page,text) => page.getByText(text,{exact:true}).last().waitFor();
const state = page => page.evaluate(async()=>{
    const {PlanStore} = await import('/plan-store.js');
    const store = new PlanStore();
    await store.open();
    const s = store.state;
    return {plan:JSON.parse(s.plan || 'null'),backup:s.backup,paired:!!s.peer,ack:s.ack};
});
async function run(){
    execFileSync('unzip',['-q','OpenWeightLoss.Android/bin/OpenWeightLoss.apk','assets/*','-d',temp]);
    execFileSync('javac',['-cp',cp,'-d',temp,'OpenWeightLoss.Android/LocalListener.java','OpenWeightLoss.Tests/LocalPeer.java']);
    const java = spawn('java',['-cp',cp,main,origin],{stdio:['pipe','pipe','inherit']});
    const lines = require('readline').createInterface({input:java.stdout});
    await new Promise((resolve,reject)=>{lines.once('line',resolve);java.once('exit',()=>reject(Error('Java listener failed')))});
    site.listen(42762,'127.0.0.1');
    const browser = await browserType.launch(engine !== 'chromium' ? {} : {executablePath:process.env.CHROMIUM || '/usr/bin/chromium',
        chromiumSandbox:true,args:['--host-resolver-rules=MAP *.local 127.0.0.1','--no-proxy-server']});
    let pc, phone;
    try {
        pc = await browser.newPage();
        phone = await browser.newPage({viewport:{width:388,height:825}});
        let connected = true, dropCommit = false, writing = false;
        lines.on('line',async body=>{
            if (!connected) return java.stdin.write('\n');
            assert(!body.includes('Calories'));
            writing = dropCommit && body.length > 650;
            await phone.evaluate(body=>window.owlReceive(1,body),body).catch(()=>java.stdin.write('\n'));
        });
        await phone.exposeFunction('answer',(_,body)=>{
            if (writing) {
                dropCommit = connected = writing = false;
                return java.stdin.write('\n');
            }
            return java.stdin.write(body+'\n');
        });
        await phone.addInitScript(healthTest=>{
            window.OwlAndroid = {reply:window.answer,start(){},stop(){},address:()=> '192.168.1.10'};
            if (healthTest) {
                window.requests = [];
                const date = new Date(Date.now()-86400000).toISOString().slice(0,10);
                const base = {Source:'test',Date:date,Time:'12:00:00',Start:0,End:7200000,Label:null};
                const samples = ['Weight','Meal','Workout','Total'].map((Kind,i)=>({
                    ...base,Id:crypto.randomUUID(),Kind,Value:[82,456,0,500][i]
                }));
                window.OwlHealth = {
                    sync(payload,ask) {
                        window.requests.push(JSON.parse(payload));
                        window.owlHealthResult(JSON.stringify({From:date,Read:['Weight','Meal','Workout'],
                            Samples:samples,Sent:0,Denied:false}));
                    }
                };
            }
        },!!process.env.OWL_HEALTH);
        await pc.addInitScript(()=>{
            if (localStorage.seed) return;
            localStorage.seed='1';
            localStorage.plan=JSON.stringify({Goal:{Age:35,Sex:1,Height:180,Weight:90,Target:80,Activity:1.6,
                Start:'2026-01-01',Finish:'2026-05-26',Strategy:0},
                Entries:[{Date:'2026-01-01',Weight:90,Calories:null,Id:crypto.randomUUID()}],Revisions:[]});
        });
        for (const page of [pc,phone]) {
            page.setDefaultTimeout(13000);
            page.on('console',msg=>{if(msg.type()==='error') console.error(msg.text().slice(0,500))});
            page.on('pageerror',e=>console.error(e));
            await page.goto(origin);
            await click(page,'Sync devices');
        }
        assert.equal(await pc.evaluate(()=>localStorage.plan),undefined);
        async function pair() {
            await click(pc,'Pair Android phone');
            const url = await pc.locator('.pairQr').getAttribute('src');
            const qr = execFileSync('java',['-cp',cp,main],{input:Buffer.from(url.split(',')[1],'base64')}).toString();
            await phone.evaluate(qr=>window.owlScan(qr),qr);
            const code = await phone.locator('.pairCode').textContent();
            await click(phone,'Allow computer');
            assert.equal(await pc.locator('.pairCode').textContent(),code);
            await click(pc,'Codes match · pair');
        }
        await pair();
        await check(pc,'Up to date');
        assert.deepEqual((await state(pc)).plan,(await state(phone)).plan);
        console.log('Migration, QR verification, first copy passed');
        if (process.env.OWL_HEALTH) {
            await click(phone,'Close');
            await click(phone,'Settings');
            await click(phone,'Health Connect');
            for(const label of ['Weight measurements','Meals and calories','Workouts and calories burned','Logged weights','Logged food calories'])
                await phone.getByLabel(label).check();
            await click(phone,'Save and sync');
            await phone.getByText(/3 added/).waitFor();
            await click(phone,'Save and sync');
            await phone.getByText(/0 added/).waitFor();
            const requests = await phone.evaluate(()=>window.requests);
            assert.equal(requests.length,2);
            assert.equal(requests[1].entries.length,1);
            assert(requests[1].options.Workout);
            assert.equal((await state(phone)).plan.Entries.length,4);
            await click(phone,'Close');
            await click(phone,'Sync devices');
            await click(pc,'Sync now');
            await pc.getByText(/Approve sharing Health Connect/).waitFor();
            assert.equal((await state(pc)).plan.Entries.length,1);
            await phone.getByLabel(/Allow sharing this plan/).check();
            await click(pc,'Sync now');
            await check(pc,'Up to date');
            assert.equal((await state(pc)).plan.Entries.length,4);
            assert.deepEqual((await state(pc)).plan,(await state(phone)).plan);
            console.log('Health import, duplicate prevention, export filtering and sharing consent passed');
            return;
        }
        connected = false;
        async function log(page,label) {
            await click(page,'Close');
            await click(page,'Log meal');
            await page.getByLabel('Note').fill(label);
            await page.getByLabel('Food (kcal)').fill('270');
            await click(page,'Save entry');
            await click(page,'Sync devices');
        }
        await log(pc,'Breakfast');
        await log(phone,'Snack');
        await pc.reload();
        await click(pc,'Sync devices');
        connected = true;
        await check(pc,'Up to date');
        const merged = (await state(pc)).plan;
        assert.equal(merged.Entries.length,3);
        assert.deepEqual(merged,(await state(phone)).plan);
        console.log('Offline edits on both devices, restart and reconnect passed');
        await pc.getByText('Connection options').click();
        const tabReady = pc.waitForEvent('popup');
        await click(pc,'Connect in local tab');
        const tab = await tabReady;
        await tab.waitForSelector('h1');
        await pc.bringToFront();
        await click(phone,'Close');
        await click(phone,'Log activity');
        await phone.getByLabel('Note').fill('Evening walk');
        await phone.getByLabel('Calories burned').fill('500');
        await phone.getByLabel('Duration (min)').fill('120');
        await click(phone,'Save entry');
        await click(phone,'Sync devices');
        await click(pc,'Sync now');
        await pc.locator('button.entry').filter({hasText:'Evening walk'}).waitFor();
        await check(pc,'Up to date');
        assert.equal((await state(pc)).plan.Entries.length,4);
        await click(pc,'Close');
        await pc.locator('button.entry').filter({hasText:'Evening walk'}).click();
        assert.equal(await pc.getByLabel('Calories burned').inputValue(),'500');
        assert.equal(await pc.getByLabel('Duration (min)').inputValue(),'120');
        await click(pc,'Delete entry');
        await click(pc,'Delete');
        await click(pc,'Sync devices');
        await check(pc,'Up to date');
        assert.equal((await state(phone)).plan.Entries.length,3);
        assert.equal((await state(phone)).plan.Deleted.length,1);
        if (engine === 'chromium') {
            connected = false;
            for (const page of [pc,phone]) {
                await click(page,'Close');
                await page.locator('button.entry').filter({hasText:'Breakfast'}).click();
                await page.getByLabel('Food (kcal)').fill(page === pc ? '350' : '500');
                await click(page,'Save entry');
                await click(page,'Sync devices');
            }
            connected = true;
            await click(pc,'Sync now');
            await pc.locator('.syncPanel select').selectOption('phone');
            await click(pc,'Apply to both devices');
            await check(pc,'Up to date');
            assert.equal((await state(pc)).plan.Entries.find(e=>e.Label==='Breakfast').Calories,500);
            assert.deepEqual((await state(pc)).plan,(await state(phone)).plan);
            console.log('Concurrent edit confirmation passed');
        }
        await click(pc,'Forget device');
        await click(pc,'Forget device');
        if (!tab.isClosed()) await tab.waitForEvent('close',{timeout:2500}).catch(()=>{});
        assert(tab.isClosed());
        assert.equal((await state(pc)).paired,false);
        console.log('Local tab, deletion and disconnect passed');
        if (engine !== 'chromium') return;
        await click(phone,'Forget device');
        await click(phone,'Forget device');
        await log(pc,'Computer only');
        await log(phone,'Phone only');
        await pair();
        await pc.getByLabel('Plan choice').selectOption('combine-computer');
        await check(pc,'Apply to both devices');
        dropCommit = true;
        await click(pc,'Apply to both devices');
        await phone.locator('button.entry').filter({hasText:'Computer only'}).waitFor();
        assert.equal(connected,false);
        assert.equal((await state(pc)).plan.Entries.length,4);
        assert.equal((await state(phone)).plan.Entries.length,5);
        await pc.reload();
        await click(pc,'Sync devices');
        connected=true;
        await check(pc,'Up to date');
        assert.deepEqual((await state(pc)).plan,(await state(phone)).plan);
        assert.equal(JSON.parse((await state(phone)).backup).Entries.length,4);
        assert.equal(JSON.parse((await state(pc)).backup).Entries.length,4);
        await click(pc,'Recover previous plan');
        await click(pc,'Restore plan');
        await check(pc,'Backup restored. Pair devices again when ready.');
        assert.equal((await state(pc)).plan.Entries.length,4);
        assert.equal((await state(pc)).paired,false);
        console.log('Two existing plans, lost acknowledgment, recovery passed');
        await pc.evaluate(()=>navigator.serviceWorker.ready.then(()=>true));
        await pc.context().setOffline(true);
        await pc.reload();
        await click(pc,'Sync devices');
        assert.equal((await state(pc)).plan.Entries.length,4);
        console.log('Offline PWA reload passed');
        const download = pc.waitForEvent('download');
        await click(pc,'Export backup');
        const file = await (await download).path();
        const backup = JSON.parse(fs.readFileSync(file,'utf8'));
        assert.equal(backup.Entries.length,4);
        assert.equal(backup.peer,undefined);
        const picker = pc.waitForEvent('filechooser');
        await click(pc,'Import backup');
        await (await picker).setFiles({name:'saved.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(backup))});
        await click(pc,'Restore plan');
        await check(pc,'Backup restored. Pair devices again when ready.');
        assert.deepEqual((await state(pc)).plan.Entries,backup.Entries);
        console.log('Offline file export and restore passed');
    } catch (e) {
        for (const p of [pc,phone]) if (p) console.error((await p.locator('body').innerText()).slice(-900));
        throw e;
    } finally {
        java.kill();
        await browser.close();
        site.close();
        fs.rmSync(temp,{recursive:true,force:true});
    }
}
run().catch(e=>{console.error(e);process.exit(1)});
