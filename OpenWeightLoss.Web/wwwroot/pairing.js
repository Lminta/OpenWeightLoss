// The QR contains an ephemeral public key. Confirm the fingerprint out of band
// before granting access. Persist only the non-extractable shared CryptoKey.
const utf8 = new TextEncoder();
const curve = {name:'ECDH',namedCurve:'P-256'};
export const random = n => Array.from(crypto.getRandomValues(new Uint8Array(n)),
    b => b.toString(16).padStart(2,'0')).join('');
function encode(bytes) {
    let text = '';
    for (let i = 0; i < bytes.length; i += 32768)
        text += String.fromCharCode(...bytes.subarray(i, i + 32768));
    return btoa(text);
}
function decode(value) {
    const raw = atob(value), bytes = new Uint8Array(raw.length);
    for (let i = 0; i < bytes.length; i++) bytes[i] = raw.charCodeAt(i);
    return bytes;
}
export async function identity() {
    const keys = await crypto.subtle.generateKey(curve,false,['deriveBits']);
    return {privateKey:keys.privateKey, pub:encode(new Uint8Array(await crypto.subtle.exportKey('raw',keys.publicKey)))};
}
export async function derive(self, other, alias) {
    if (typeof other !== 'string' || other.length !== 88) throw Error('Invalid pairing key.');
    const pub = await crypto.subtle.importKey('raw',decode(other),curve,false,[]);
    const secret = await crypto.subtle.deriveBits({name:'ECDH',public:pub},self.privateKey,256);
    const key = await crypto.subtle.importKey('raw',secret,'HKDF',false,['deriveBits','deriveKey']);
    const bits = await crypto.subtle.deriveBits({name:'HKDF',hash:'SHA-256',salt:utf8.encode(alias),
        info:utf8.encode('OpenWeightLoss v1 pairing')},key,32);
    const code = String(new DataView(bits).getUint32(0) % 1000000).padStart(6,'0');
    return {key,code};
}

// A fresh challenge and request nonce identify each exchange. Separate the two
// directions with HKDF. Every packet also has a random 96-bit GCM IV.
export async function packet(key, challenge, request, direction, data, decrypt = false) {
    if (!/^[a-f0-9]{64}$/.test(challenge) || !/^[a-f0-9]{64}$/.test(request)) throw Error('Invalid nonce.');
    const session = await crypto.subtle.deriveKey({name:'HKDF',hash:'SHA-256',
        salt:utf8.encode(challenge+request),info:utf8.encode('OpenWeightLoss v1 '+direction)},
        key,{name:'AES-GCM',length:256},false,['encrypt','decrypt']);
    if (decrypt) {
        const bytes = decode(data);
        const plain = await crypto.subtle.decrypt({name:'AES-GCM',iv:bytes.subarray(0,12)},session,bytes.subarray(12));
        return JSON.parse(new TextDecoder().decode(plain));
    }
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const body = await crypto.subtle.encrypt({name:'AES-GCM',iv},session,utf8.encode(JSON.stringify(data)));
    const bytes = new Uint8Array(12+body.byteLength);
    bytes.set(iv);
    bytes.set(new Uint8Array(body),12);
    return encode(bytes);
}

export class Challenges {
    pending = new Map();
    issue() {
        if (this.pending.size >= 32) this.pending.delete(this.pending.keys().next().value);
        const nonce = random(32);
        this.pending.set(nonce,Date.now()+30000);
        return nonce;
    }
    consume(nonce) {
        const expiry = this.pending.get(nonce);
        this.pending.delete(nonce);
        if (!expiry || expiry < Date.now()) throw Error('Expired or repeated challenge.');
    }
}
