// A single atomic record keeps a snapshot, its common ancestor and interrupted
// commit journal together. A stale browser tab must never overwrite a newer one.
export class PlanStore {
    async open() {
        this.db = await new Promise((resolve,reject) => {
            const req = indexedDB.open('OpenWeightLoss',1);
            req.onupgradeneeded = () => req.result.createObjectStore('local');
            req.onsuccess = () => resolve(req.result);
            req.onerror = () => reject(req.error);
        });
        this.state = await this.read() || {device:crypto.randomUUID(),plan:'',rev:0};
    }
    read() {
        const req = this.db.transaction('local').objectStore('local').get('state');
        return new Promise((resolve,reject) => {
            req.onsuccess = () => resolve(req.result);
            req.onerror = () => reject(req.error);
        });
    }
    update(changes, expected = this.state) {
        return new Promise((resolve,reject) => {
            const tx = this.db.transaction('local','readwrite');
            const store = tx.objectStore('local');
            const read = store.get('state');
            const next = {...expected,...changes,rev:expected.rev+1};
            read.onsuccess = () => {
                if ((read.result?.rev ?? 0) !== expected.rev) { tx.abort(); return; }
                store.put(next,'state');
            };
            tx.oncomplete = () => { this.state = next; resolve(); };
            tx.onabort = () => reject(tx.error || Error('Plan changed. Reload to see the latest data.'));
        });
    }
}
