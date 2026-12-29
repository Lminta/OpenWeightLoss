// Only opaque packets travel through the optional HTTP tab. Keep all keys in the PWA.
export function endpoint(alias, address) {
    if (!/^owl-[0-9a-f]{16}$/.test(alias)) throw Error('Invalid device name.');
    if (address) {
        const parts = address.split('.');
        if (parts.length !== 4 || parts.some(x => !/^(0|[1-9]\d{0,2})$/.test(x) || +x > 255) ||
            !(parts[0] === '10' || parts[0] === '192' && parts[1] === '168' ||
              parts[0] === '172' && +parts[1] >= 16 && +parts[1] <= 31))
            throw Error('Enter the private IPv4 address shown on your phone.');
    }
    return 'http://' + (address || alias + '.local') + ':42761';
}

export class LocalLink {
    constructor(url) { this.url = url; }
    close() {
        this.port?.postMessage({close:true});
        this.port?.close();
        this.port = this.tab = null;
    }
    async connect() {
        this.close();
        // Detach the opener before navigating. The local page must never control the PWA.
        const tab = window.open('about:blank', '_blank');
        if (!tab) throw Error('Allow pop-ups to open the phone connection.');
        this.tab = tab;
        tab.opener = null;
        tab.location.replace(this.url + '/bridge');
        await new Promise((resolve, reject) => {
            let tries = 0;
            const timer = setInterval(() => {
                if (++tries > 40 || tab.closed || tab !== this.tab) {
                    clearInterval(timer);
                    reject(Error('Cannot reach phone. Check the address and Wi-Fi.'));
                    return;
                }
                const channel = new MessageChannel();
                channel.port1.onmessage = e => {
                    if (e.data !== 'ready' || tab !== this.tab || this.port) return;
                    clearInterval(timer);
                    this.port = channel.port1;
                    resolve();
                };
                tab.postMessage('owl-link', this.url, [channel.port2]);
            }, 250);
        });
    }
    async send(body = '') {
        if (this.port && !this.tab.closed) {
            const id = crypto.randomUUID();
            return new Promise((resolve, reject) => {
                const timer = setTimeout(() => reject(Error('Phone did not respond.')), 10000);
                this.port.onmessage = ({data}) => {
                    if (data?.id !== id) return;
                    clearTimeout(timer);
                    if (typeof data.reply === 'string') resolve(data.reply);
                    else reject(Error('Phone unavailable.'));
                };
                this.port.postMessage({id, body});
            });
        }
        const response = await fetch(this.url + '/exchange', {
            method:'POST', body, credentials:'omit', redirect:'error', referrerPolicy:'no-referrer',
            cache:'no-store', signal:AbortSignal.timeout(10000)
        });
        if (!response.ok) throw Error('Phone unavailable.');
        return response.text();
    }
}
