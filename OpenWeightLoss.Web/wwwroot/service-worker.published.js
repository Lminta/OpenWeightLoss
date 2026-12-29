importScripts('./service-worker-assets.js');
const prefix = 'openweightloss-shell-';
const cacheKey = prefix + self.assetsManifest.version;
const files = self.assetsManifest.assets.filter(asset =>
    /\.(js|css|html|wasm|dat|webmanifest|woff2|svg|png|json)$/.test(asset.url)
    && !asset.url.startsWith('service-worker'));
self.addEventListener('install', event => event.waitUntil(
    caches.open(cacheKey).then(cache => cache.addAll(files.map(asset =>
        new Request(asset.url, {integrity: asset.hash, cache:'reload'}))))));
self.addEventListener('activate', event => event.waitUntil(
    caches.keys().then(keys => Promise.all(keys.filter(key => key.startsWith(prefix) && key !== cacheKey)
        .map(key => caches.delete(key))))));
self.addEventListener('fetch', event => {
    const url = new URL(event.request.url);
    if (url.origin !== location.origin || url.pathname.startsWith('/api/') || event.request.method !== 'GET') return;
    event.respondWith(caches.open(cacheKey).then(async cache =>
        await cache.match(event.request.mode === 'navigate' ? 'index.html' : event.request) || fetch(event.request)));
});
