import assert from 'node:assert/strict';
import test from 'node:test';
import {identity,derive,packet,random,Challenges} from '../OpenWeightLoss.Web/wwwroot/pairing.js';
import {endpoint} from '../OpenWeightLoss.Web/wwwroot/lan.js';

test('authenticated exchange rejects wrong peer, direction, altered payload and session',async()=>{
    const pc = await identity(), phone = await identity(), stranger = await identity();
    const a = await derive(pc,phone.pub,'owl-test');
    const b = await derive(phone,pc.pub,'owl-test');
    const c = await derive(stranger,phone.pub,'owl-test');
    assert.equal(a.code,b.code);
    assert.equal(a.key.extractable,false);
    const nonce = random(32), id = random(32), value = {note:'Café · 200 kcal'};
    const encoded = await packet(a.key,nonce,id,'request',value);
    assert.deepEqual(await packet(b.key,nonce,id,'request',encoded,true),value);
    await assert.rejects(packet(c.key,nonce,id,'request',encoded,true));
    await assert.rejects(packet(b.key,nonce,id,'response',encoded,true));
    await assert.rejects(packet(b.key,random(32),id,'request',encoded,true));
    const bytes = Buffer.from(encoded,'base64');
    bytes[18] ^= 1;
    await assert.rejects(packet(b.key,nonce,id,'request',bytes.toString('base64'),true));
});
test('challenges expire and cannot be reused',()=>{
    const c = new Challenges();
    const one = c.issue();
    c.consume(one);
    assert.throws(()=>c.consume(one));
    const two = c.issue();
    c.pending.set(two,Date.now()-1);
    assert.throws(()=>c.consume(two));
});
test('local address overrides cannot target public hosts or arbitrary URLs',()=>{
    const alias = 'owl-'+random(8);
    assert.equal(endpoint(alias,''),'http://'+alias+'.local:42761');
    for (const addr of ['192.168.1.4','10.0.1.5','172.31.254.8']) assert.equal(endpoint(alias,addr),'http://'+addr+':42761');
    for (const addr of ['127.0.0.1','1.1.1.1','example.org','10.1.1.999','10.0.0.1/path','172.32.0.1'])
        assert.throws(()=>endpoint(alias,addr));
});
