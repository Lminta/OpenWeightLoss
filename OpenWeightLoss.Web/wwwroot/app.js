import { ChartWindow, bindNavigation } from './chart-navigation.js';

const apk = location.hostname === 'appassets.androidplatform.net';
if (!apk && 'serviceWorker' in navigator) navigator.serviceWorker.register('service-worker.js');
let plot, viewport, handlers;
const root = document.documentElement;
const styles = getComputedStyle(root);
const color = name => styles.getPropertyValue('--' + name).trim();
const themeBar = document.querySelector('meta[name="theme-color"]');
themeBar.content = color('theme-bar');

// Recolor the live chart without resetting zoom, dates or legend selections.
function styleChart(chart) {
    for (const series of chart.data.datasets) {
        series.borderColor = color(series.field);
        if (!series.fill) series.backgroundColor = series.borderColor;
        else {
            const fill = color('weight');
            const gradient = chart.ctx.createLinearGradient(0,0,0,chart.height);
            gradient.addColorStop(0,fill + '3d');
            gradient.addColorStop(1,fill + '02');
            series.backgroundColor = gradient;
            series.pointBackgroundColor = color('surface');
        }
    }
}

const dayMs = 86400000;
const dateOptions = { month:'short', day:'numeric', timeZone:'UTC' };
const dateFormat = new Intl.DateTimeFormat('en-US', dateOptions);
const fullDate = new Intl.DateTimeFormat('en-US', { ...dateOptions, year:'numeric' });

function disposeChart() {
    handlers?.abort();
    plot?.destroy();
    plot = null;
}

// Keep both ends and the middle date readable, including after a phone rotates.
function spaceDateTicks(scale) {
    const span = scale.ticks.length - 1;
    const width = scale.chart.width;
    const intervals = Math.min(span, width < 440 || span > 365 ? 2 : width < 600 ? 4 : 6);
    if (intervals > 0 && intervals < span)
        scale.ticks = Array.from({length:intervals + 1}, (_, i) => scale.ticks[Math.round(i * span / intervals)]);
}

// Shade the future without extending measured series beyond their last sample.
function drawForecast({ctx, chartArea:area, scales:{x}}, todayIndex) {
    if (todayIndex >= x.max) return;
    const split = Math.max(area.left, x.getPixelForValue(todayIndex));
    ctx.save();
    ctx.fillStyle = color('scheduled') + '10';
    ctx.fillRect(split, area.top, area.right - split, area.height);
    if (todayIndex >= x.min) {
        ctx.strokeStyle = color('forecast-edge');
        ctx.setLineDash([3,3]);
        ctx.beginPath();
        ctx.moveTo(split, area.top);
        ctx.lineTo(split, area.bottom);
        ctx.stroke();
    }
    if (area.right - split > 70) {
        ctx.fillStyle = color('forecast-label');
        ctx.font = '500 11px Inter, sans-serif';
        ctx.textAlign = 'right';
        ctx.fillText('Forecast', area.right - 7, area.top - 6);
    }
    ctx.restore();
}
const localDate = () => {
    const now = new Date();
    return new Date(+now - now.getTimezoneOffset() * 60000).toISOString().slice(0,10);
};
const opened = localDate();
document.addEventListener('visibilitychange', () => {
    if (!document.hidden && opened !== localDate() && !document.querySelector('dialog')) location.reload();
});
window.openweightloss = {
    init: () => [opened, apk ? 'apk' : 'web', localStorage.server || '', localStorage.plan || '', localStorage.synced || '', root.dataset.theme, root.dataset.palette],
    theme(value, palette) {
        root.dataset.theme = value;
        root.dataset.palette = palette;
        localStorage.theme = value;
        localStorage.palette = palette;
        themeBar.content = color('theme-bar');
        plot?.update();
    },
    server: value => localStorage.server = value,
    signed: value => localStorage.synced = value ? 'yes' : 'no',
    save: json => localStorage.plan = json,
    dialog: show => {
        const modal = document.getElementById('modal');
        if (show && modal && !modal.open) modal.showModal();
        if (plot && !document.getElementById('progress')) disposeChart();
    },
    chart(days, food, revised, today, finish, initialFinish, pause) {
        disposeChart();
        const start = Date.parse(days[0].date);
        const todayIndex = (Date.parse(today) - start) / dayMs;
        const last = days.length - 1;
        if (!viewport || viewport.today !== todayIndex || viewport.last !== last)
            viewport = new ChartWindow(todayIndex, last);
        const view = viewport;
        const canvas = document.getElementById('progress');
        const panel = canvas.closest('.plot');
        canvas.classList.remove('dragging');
        const ctx = canvas.getContext('2d');
        const line = (label, field, props = {}) => ({
            label, field, data:[], pointRadius:0, pointHoverRadius:4, tension:.27, borderWidth:2, ...props
        });
        const datasets = food ? [
            line('Eaten','calories',{type:'bar', borderRadius:4,borderWidth:0, maxBarThickness:34,order:2}),
            ...(pause ? [] : [line('Recommended','budget',{borderDash:[6,4]})]),
            line('Extra activity','activity',{type:'bar',borderRadius:4,borderWidth:0,maxBarThickness:24})
        ] : [
            line('Weight','weight',{fill:true, borderWidth:2.7,pointBorderWidth:1.8}),
            line('7-day average','average',{borderDash:[8,4],borderWidth:2.4}),
            line('Weekly plan','scheduled',{end:finish,tension:0}),
            ...(revised ? [line('Original','original',{end:initialFinish,tension:0,borderDash:[5,4]})] : []),
            line('Estimated weight','theoretical',{hidden:true,borderDash:[2,4]})
        ];

        const date = index => start + index * dayMs;
        const milestone = (index, series) => index % 7 === 0 || days[index]?.date === series.end;
        const label = panel.querySelector('#chart-dates');
        const presets = panel.querySelectorAll('[data-range]');
        const buttons = Object.fromEntries(Array.from(panel.querySelectorAll('[data-nav]'), b => [b.dataset.nav, b]));
        const data = { labels:[], datasets };
        function populate() {
            const format = view.span > 365 ? fullDate : dateFormat;
            const indices = Array.from({length:view.span + 1}, (_, i) => view.start + i);
            data.labels = indices.map(i => i === todayIndex ? 'Today' : format.format(date(i)));
            label.textContent = format.format(date(view.start)) + ' – ' + format.format(date(view.end));
            for (const series of datasets) {
                series.data = indices.map(i => {
                    const day = days[i];
                    if (!day || (series.end && day.date > series.end)) return null;
                    return day[series.field];
                });
                if (series.field === 'weight') series.pointRadius = view.span < 40 ? 3 : 1.8;
                // Connect every planned day, but only call out weekly milestones.
                if (series.end) series.pointRadius = indices.map(i => view.span < 100 && milestone(i,series) ? 2.5 : 0);
            }
            for (const b of presets) {
                const selected = b.dataset.range === view.preset;
                b.classList.toggle('selected',selected);
                b.setAttribute('aria-pressed',selected);
            }
            buttons.back.disabled = view.start <= view.leftLimit;
            buttons.forward.disabled = view.start >= view.rightLimit;
            buttons.in.disabled = view.span <= 2;
            buttons.out.disabled = !view.canZoomOut;
        }
        populate();
        Chart.defaults.font.family='Inter, sans-serif';
        plot = new Chart(ctx, {
            type:'line', data,
            plugins:[{id:'theme',beforeUpdate:styleChart},
                     {id:'forecast',beforeDraw:c=>drawForecast(c,todayIndex-view.start)}],
            options:{
                responsive:true, maintainAspectRatio:false,animation:false,layout:{padding:{top:16}},
                interaction:{mode:'index',intersect:false},
                plugins:{legend:{display:false}, tooltip:{padding:12,cornerRadius:10,
                    filter:c=>!canvas.classList.contains('dragging') && (!c.dataset.end || milestone(view.start+c.dataIndex,c.dataset)),
                    callbacks:{
                        title:items=>items.length ? fullDate.format(date(view.start+items[0].dataIndex)) : '',
                        label:c=>' '+c.dataset.label+'  '+c.parsed.y.toFixed(food?0:1)+(food?' kcal':' kg')
                    }}},
                scales:{
                    x:{grid:{display:false},border:{display:false},afterBuildTicks:spaceDateTicks,
                        ticks:{color:()=>color('muted'),font:{size:11},maxRotation:0,autoSkip:false,padding:10}},
                    y:{beginAtZero:food,grace:food?0:'5%',border:{display:false,dash:[4,4]},
                        grid:{color:()=>color('line'),drawTicks:false},
                        ticks:{padding:10,maxTicksLimit:6,color:()=>color('muted'),font:{size:11},callback:v=>Number(v.toFixed(2))+(food?'':' kg')}}
                }
            }
        });
        handlers = new AbortController();
        bindNavigation(plot,view,()=>{
            populate();
            plot.setActiveElements([]);
            plot.tooltip.setActiveElements([], {x:0,y:0});
            plot.update('none');
        },handlers.signal);
        const legend = document.getElementById('legend');
        const note = document.getElementById('estimate-note');
        note.hidden = true;
        legend.replaceChildren();
        datasets.forEach((dataset,i)=>{
            const button=document.createElement('button');
            button.style.setProperty('--series','var(--'+dataset.field+')');
            if (dataset.field === 'theoretical') button.setAttribute('aria-describedby',note.id);
            button.className=dataset.borderDash?'dashed':'';
            button.textContent=dataset.label;
            button.setAttribute('aria-pressed',!dataset.hidden);
            button.onclick=()=>{
                const visible=plot.isDatasetVisible(i);
                plot.setDatasetVisibility(i,!visible);
                button.setAttribute('aria-pressed',!visible);
                if (dataset.field === 'theoretical') note.hidden = visible;
                plot.update();
            };
            legend.append(button);
        });
    }
};
