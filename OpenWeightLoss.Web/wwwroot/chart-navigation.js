// Index 0 is the first day of the plan. The window can extend beyond the data
// so today stays in the middle even on the first and last days of a plan.
const radius = { '1W': 3, '1M': 14, '3M': 45 };

export class ChartWindow {
    constructor(today, last) {
        this.today = today;
        this.last = last;
        this.select('1M');
    }

    get end() { return this.start + this.span; }
    get leftLimit() { return Math.min(0, this.today - Math.floor(this.span / 2)); }
    get rightLimit() { return Math.max(this.last - this.span, this.today - Math.floor(this.span / 2)); }
    get canZoomOut() { return this.span < this.last; }

    select(name) {
        if (name === 'All') {
            this.start = 0;
            this.span = this.last;
        } else {
            this.span = 2 * radius[name];
            this.center();
        }
        this.preset = name;
    }

    center() { this.move(this.today - Math.floor(this.span / 2)); }

    move(start) {
        this.start = Math.max(this.leftLimit, Math.min(this.rightLimit, Math.round(start)));
        if (this.preset === 'All' && this.start !== 0) this.preset = null;
    }

    // Keep the date under the mouse or pinch midpoint fixed as the scale changes.
    zoom(span, anchor, fraction) {
        const next = Math.max(Math.min(2, this.last), Math.round(span));
        if (next > this.span && next >= this.last) {
            if (this.canZoomOut) this.select('All');
            return;
        }
        if (this.span !== next) this.preset = null;
        this.span = next;
        this.move(anchor - fraction * next);
    }
}

export function bindNavigation(chart, view, render, signal) {
    const canvas = chart.canvas;
    const panel = canvas.closest('.plot');
    const pointers = new Map();
    let gesture, frame;

    function refresh() {
        if (!frame) frame = requestAnimationFrame(() => {
            frame = null;
            render();
        });
    }
    signal.addEventListener('abort', () => cancelAnimationFrame(frame));

    function change(action) {
        const step = Math.max(1, Math.round(view.span / 2));
        switch (action) {
            case 'back': view.move(view.start - step); break;
            case 'forward': view.move(view.start + step); break;
            case 'today': view.center(); break;
            case 'in': view.zoom(view.span / 1.5, view.start + view.span / 2, .5); break;
            case 'out': view.zoom(view.span * 1.5, view.start + view.span / 2, .5); break;
            default: view.select(action);
        }
        refresh();
    }
    for (const b of panel.querySelectorAll('[data-range], [data-nav]'))
        b.addEventListener('click', () => change(b.dataset.range || b.dataset.nav), {signal});

    const keys = {ArrowLeft:'back', ArrowRight:'forward', '+':'in', '=':'in', '-':'out', Home:'today'};
    canvas.addEventListener('keydown', event => {
        if (!Object.hasOwn(keys, event.key)) return;
        event.preventDefault();
        change(keys[event.key]);
    }, {signal});

    function fraction(x) {
        const left = canvas.getBoundingClientRect().left + chart.chartArea.left;
        return Math.max(0, Math.min(1, (x - left) / chart.chartArea.width));
    }

    canvas.addEventListener('wheel', event => {
        if (event.deltaY === 0) return;
        const inward = event.deltaY < 0;
        if ((inward && view.span <= 2) || (!inward && !view.canZoomOut)) {
            if (event.ctrlKey) event.preventDefault();
            return;
        }
        event.preventDefault();
        const f = fraction(event.clientX);
        const step = Math.max(1, view.span * Math.min(.3, Math.abs(event.deltaY) * .003));
        view.zoom(view.span + (inward ? -step : step), view.start + f * view.span, f);
        refresh();
    }, {signal, passive:false});

    function position() {
        const [a, b = a] = pointers.values();
        return { x: (a.x + b.x) / 2, distance: Math.hypot(a.x - b.x, a.y - b.y) };
    }
    function startGesture() {
        if (!pointers.size) {
            canvas.classList.remove('dragging');
            return;
        }
        const {x, distance} = position();
        gesture = {x, distance, start:view.start, span:view.span,
            width:chart.chartArea.width, anchor:view.start + fraction(x) * view.span};
    }
    canvas.addEventListener('pointerdown', e => {
        if (e.button !== 0 || pointers.size >= 2) return;
        canvas.setPointerCapture(e.pointerId);
        pointers.set(e.pointerId, e);
        startGesture();
    }, {signal});
    canvas.addEventListener('pointermove', e => {
        if (!pointers.has(e.pointerId)) return;
        pointers.set(e.pointerId, e);
        const {x, distance} = position();
        if (pointers.size === 1 && Math.abs(x - gesture.x) < 3 && !canvas.classList.contains('dragging')) return;
        canvas.classList.add('dragging');
        if (pointers.size === 2) {
            const factor = Math.max(8, gesture.distance) / Math.max(8, distance);
            view.zoom(gesture.span * factor, gesture.anchor, fraction(x));
        } else {
            view.move(gesture.start + (gesture.x - x) * gesture.span / gesture.width);
        }
        refresh();
    }, {signal});
    function release(e) {
        if (pointers.delete(e.pointerId)) startGesture();
    }
    for (const type of ['pointerup','pointercancel','lostpointercapture'])
        canvas.addEventListener(type, release, {signal});
}
