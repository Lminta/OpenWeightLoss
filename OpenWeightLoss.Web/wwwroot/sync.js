import { scheduleHealth } from './health.js';
import qrcode from './vendor/qrcode.js';
import {identity,derive,packet,random,Challenges} from './pairing.js';
import {LocalLink,endpoint} from './lan.js';
import {PlanStore} from './plan-store.js';

const native = window.OwlAndroid;
const store = new PlanStore();
const waiting = 'Waiting for device', current = 'Up to date', review = 'Review conflicts';
let app, draft, link, timer, running = false, status = 'Sync devices', detail = '', address = '';
let lastContact = 0;
let challenges = new Challenges();
const state = () => store.state;
const version = json => json ? JSON.parse(json).Version : '';
const peer = () => state().peer || draft;
const invoke = (name,...data) => app.invokeMethodAsync(name,...data);
const disconnected = {shareHealth:false,peer:null,base:'',pending:null,last:0,ack:'',remoteId:''};

function notify(next = status, reason = detail) {
    status = next;
    detail = reason;
    return invoke('SyncStatus',{
        status,detail,shareHealth:!!state().shareHealth,paired:!!state().peer,backup:!!state().backup,
        last:state().last ? new Date(state().last).toLocaleString() : '',
        qr:draft?.qr || '', code:draft?.code || '', origin:draft?.origin || '',
        address:native ? native.address() : address
    });
}
function reset() {
    clearTimeout(timer);
    link?.close();
    link = draft = null;
    challenges = new Challenges();
    native?.stop();
}
async function forget() {
    await store.update(disconnected);
    reset();
    address = '';
    await notify('Sync devices','');
}
function listen() {
    native.start(peer().alias,peer().origin);
}
function expiry() {
    timer = setTimeout(() => {
        if (!draft) return;
        reset();
        notify('Sync devices','Pairing expired. Please start again.');
    },180000);
}
async function generate() {
    if (state().peer) return;
    reset();
    const self = await identity();
    const alias = 'owl-'+random(8);
    const qr = qrcode(0,'M');
    qr.addData(JSON.stringify({owl:1,alias,pub:self.pub,origin:location.origin,expires:Date.now()+180000}));
    qr.make();
    draft = {alias,self,qr:qr.createDataURL(5,20)};
    expiry();
    await notify(waiting,'');
}
async function scanned(text) {
    if (!native || state().peer) return;
    reset();
    const {owl,alias,pub,origin,expires} = JSON.parse(text);
    if (owl !== 1 || !/^owl-[0-9a-f]{16}$/.test(alias) || !Number.isFinite(expires) ||
        expires < Date.now() || expires > Date.now()+240000 ||
        !/^(https:\/\/[a-z0-9.-]+|http:\/\/(localhost|127\.0\.0\.1))(:\d+)?$/.test(origin))
        throw Error('Invalid or expired OpenWeightLoss code. Check both device clocks.');
    const self = await identity();
    draft = {alias,origin,pub:self.pub,...await derive(self,pub,alias)};
    expiry();
    listen();
    await notify(waiting,'');
}
async function approve() {
    if (!draft?.key || state().peer) throw Error('Start pairing again.');
    const {key,alias,origin,pub,code} = draft;
    await store.update({peer:{key,alias,origin,pub,address},base:'',remoteId:''});
    draft = null;
    clearTimeout(timer);
    if (native) listen();
    await notify(waiting,native ? 'Confirm '+code+' on the computer.' : '');
    if (!native) await syncNow();
}

function transport() {
    const url = endpoint(peer().alias,address);
    if (link?.url !== url) { link?.close(); link = new LocalLink(url); }
    return link;
}
async function request(peer, payload) {
    const channel = transport();
    const {nonce,pub} = JSON.parse(await channel.send());
    if (pub !== peer.pub) throw Error('Different phone.');
    const id = random(32);
    const data = await packet(peer.key,nonce,id,'request',payload);
    const reply = await channel.send(JSON.stringify({nonce,id,data}));
    return packet(peer.key,nonce,id,'response',reply,true);
}

// Called only by the bundled Android shell. Each write compares the version
// seen on the previous read and commits the acknowledgment with the plan.
async function receive(body) {
    const s = state();
    if (!native || !peer()) throw Error('Unpaired.');
    if (!body) return JSON.stringify({nonce:challenges.issue(),pub:peer().pub});
    if (!s.peer) throw Error('Confirm the pairing first.');
    const {nonce,id,data} = JSON.parse(body);
    challenges.consume(nonce);
    const msg = await packet(s.peer.key,nonce,id,'request',data,true);
    if (s !== state() || (s.remoteId && s.remoteId !== msg.device)) throw Error('Device changed.');
    if (!s.shareHealth && s.plan && JSON.parse(s.plan).Entries.some(e => e.HealthKind)) {
        await notify(waiting,'Allow sharing Health Connect entries below to sync this plan.');
        return packet(s.peer.key,nonce,id,'response',{blocked:true});
    }
    let result;
    lastContact = Date.now();
    if (msg.op === 'read') {
        result = {device:s.device,version:version(s.plan),ack:s.ack || ''};
        if (msg.known !== result.version) result.plan = s.plan;
        if (msg.clean && msg.known === result.version && msg.known === result.ack) {
            if (status !== current || detail) await notify(current,'');
        } else if (status !== waiting || !detail.startsWith('Review')) {
            await notify(waiting,'Review changes on the computer.');
        }
    } else if (msg.op === 'commit' && msg.expected === version(s.plan) &&
               await invoke('AllowIncoming',msg.plan)) {
        await store.update({plan:msg.plan,ack:version(msg.plan),last:Date.now(),remoteId:msg.device,
            backup:msg.backup && s.plan ? s.plan : s.backup},s);
        await invoke('Received',msg.plan);
        scheduleHealth(app);
        await notify(current,'');
        result = {ok:true};
    } else result = {ok:false};
    return packet(s.peer.key,nonce,id,'response',result);
}

async function synchronize() {
    const s = state();
    if (!s.peer) {
        if (draft && !draft.code) {
            const pairing = draft;
            const {pub} = JSON.parse(await transport().send());
            const info = await derive(pairing.self,pub,pairing.alias);
            if (draft === pairing) {
                Object.assign(pairing,info,{pub});
                await notify(waiting,'');
            }
        }
        return;
    }
    // A different tab may have forgotten this peer. Stop before sending any packet.
    if ((await store.read())?.rev !== s.rev) {
        if (s !== state()) return;
        link?.close();
        await notify(waiting,'Plan changed in another tab. Reload to continue.');
        return;
    }
    const clean = !s.pending && s.plan === s.base;
    const remote = await request(s.peer,{op:'read',device:s.device,known:version(s.base),clean});
    if (remote.blocked) return notify(waiting,'Approve sharing Health Connect entries on your phone to sync this plan.');
    if (state() !== s || (s.remoteId && remote.device !== s.remoteId)) return;
    if (!await invoke('CanMerge')) return;
    if (clean && remote.version === version(s.base) && remote.ack === remote.version) {
        if (status !== current || detail) await notify(current,'');
        return;
    }
    const other = remote.plan ?? s.base;
    let base = s.base;
    // A lost response can leave the phone one commit ahead. If the browser
    // edited meanwhile, compare those edits to its pre-commit snapshot.
    const acknowledged = s.pending && remote.ack === version(s.pending.plan);
    if (acknowledged) base = s.pending.before;
    let merged;
    if (acknowledged && s.plan === base) {
        // Do not overwrite the phone's pre-merge backup by committing twice.
        await store.update({plan:other,base:s.pending.plan,pending:null,last:Date.now(),remoteId:remote.device,
            backup:s.pending.backup ? s.plan : s.backup},s);
        await invoke('Received',other);
        await notify(other === s.pending.plan ? current : waiting,'');
        return;
    }
    else merged = await invoke('Propose',base || '',s.plan,other);
    if (state() !== s || !await invoke('CanMerge')) return;
    if (!merged) { await notify(review,'Review the changes on the computer.'); return; }
    const backup = !!s.plan && !!other && (!base || status === review || !!s.pending?.backup);
    await notify('Syncing','');
    await store.update({pending:{plan:merged,before:s.plan,backup}},s);
    const saved = state();
    if (saved.peer !== s.peer) return;
    const reply = await request(s.peer,{op:'commit',device:s.device,expected:remote.version,plan:merged,backup});
    if (!reply.ok) {
        await notify(waiting,'Finish editing on the phone. Changes will be checked again automatically.');
        return;
    }
    if (state() !== saved || !await invoke('CanMerge')) return;
    await store.update({plan:merged,base:merged,pending:null,last:Date.now(),remoteId:remote.device,
        backup:backup ? s.plan : s.backup},saved);
    await invoke('Received',merged);
    await notify(current,'');
}

async function syncNow() {
    if (running || !peer()) return;
    if (native) { listen(); return notify(waiting,'Keep both apps open. The computer checks every few seconds.'); }
    running = true;
    try { await synchronize(); }
    catch (e) {
        if (!peer()) return;
        const message = e.name === 'QuotaExceededError' ? 'Local storage is full. Export a backup before freeing space.' :
            e.message?.includes('Reload') ? 'Plan changed. Reload before syncing.' :
            e.name === 'OperationError' ? 'Could not authenticate this device. Check your pairing.' :
            'Keep both apps open on the same Wi-Fi. If needed, enter the phone address and use Connect.';
        await notify(waiting,message);
    } finally { running = false; }
}
async function connect(ip, useTab) {
    endpoint(peer().alias,ip.trim());
    address = ip.trim();
    const channel = transport();
    const opening = useTab ? channel.connect() : null;
    if (opening) await opening;
    else channel.close();
    if (link !== channel) return;
    if (state().peer) await store.update({peer:{...state().peer,address}});
    await syncNow();
}
async function restore(json) {
    const s = state();
    await store.update({...disconnected,plan:json,backup:s.plan || s.backup},s);
    reset();
    address = "";
    await notify('Sync devices','');
}
async function start(reference) {
    app = reference;
    await store.open();
    if (!state().rev) {
        const plan = localStorage.plan ? await invoke('ValidateBackup',localStorage.plan) : '';
        await store.update({...disconnected,plan});
    }
    localStorage.removeItem('plan');
    localStorage.removeItem('synced');
    localStorage.removeItem('server');
    address = state().peer?.address || '';
    if (native) {
        document.addEventListener('visibilitychange',()=>scheduleHealth(app));
        scheduleHealth(app);
        window.owlReceive = (id,body) => receive(body).then(
            value => native.reply(id,value), () => native.reply(id,''));
        window.owlScan = text => scanned(text).catch(()=>notify(status,'Invalid or expired QR code. Please try again.'));
        window.owlError = message => notify(status,message);
        window.owlAddress = () => notify();
        window.owlImport = text => invoke('PreviewRestore',text);
        if (state().peer) listen();
    }
    await notify(state().peer ? waiting : 'Sync devices','');
    if (!native) {
        const poll = () => {
            if (!document.hidden && peer() && status !== review) syncNow();
        };
        setInterval(poll,4000);
        document.addEventListener('visibilitychange',poll);
        setTimeout(poll,1000);
    } else setInterval(() => {
        if (status === current && Date.now()-lastContact > 16000) notify(waiting,'');
    },5000);
    return state().plan;
}
export const sync = {
    start,generate,approve,forget,syncNow,connect,restore,
    async shareHealth(allowed) {
        await store.update({shareHealth:allowed});
        await notify(waiting,'');
    },
    async save(plan,expected,fromHealth = false) {
        if (version(state().plan) !== expected) throw Error('Plan changed. Reload before saving.');
        await store.update({plan});
        if (!fromHealth) scheduleHealth(app);
        if (state().peer) {
            await notify(waiting,'');
            if (!native) setTimeout(syncNow,250);
        }
    },
    scan:() => native.scan(),
    recover:() => invoke('PreviewRestore',state().backup),
    download() {
        if (!state().plan) throw Error('Create a plan first to export a backup.');
        if (native) return native.saveFile(state().plan);
        const link = document.createElement('a');
        link.download = 'OpenWeightLoss.json';
        link.href = URL.createObjectURL(new Blob([state().plan],{type:'application/json'}));
        link.click();
        setTimeout(()=>URL.revokeObjectURL(link.href),30000);
    },
    choose() {
        if (native) return native.openFile();
        const input = document.createElement('input');
        input.type = 'file';
        input.accept = '.json,application/json';
        input.onchange = async () => {
            const file = input.files[0];
            if (!file) return;
            if (file.size > 4*1024*1024) return notify(status,'Backup exceeds 4 MB.');
            await invoke('PreviewRestore',await file.text());
        };
        input.click();
    }
};
