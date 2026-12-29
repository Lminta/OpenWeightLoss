// Preferences belong to this installation and plan, never to a portable backup.
const native = window.OwlHealth;
let pending, timer;
export function scheduleHealth(app) {
    if (!native) return;
    clearTimeout(timer);
    timer = setTimeout(() => {
        if (!document.hidden) app.invokeMethodAsync('RefreshHealth');
    },1200);
}
export const health = {
    available:() => !!native,
    load:id => localStorage.getItem('health.'+id) || '',
    save:(id,json) => localStorage.setItem('health.'+id,json),
    manage:() => native.manage(),
    exchange:(request,ask) => new Promise((resolve,reject) => {
        if (pending) return reject(Error('Health Connect is busy.'));
        pending = true;
        window.owlHealthResult = data => {
            pending = false;
            resolve(data);
        };
        try { native.sync(request,ask); }
        catch (error) { pending = false; reject(error); }
    })
};
