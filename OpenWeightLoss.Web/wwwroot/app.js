const apk = location.hostname === 'appassets.androidplatform.net';
if (!apk && 'serviceWorker' in navigator) navigator.serviceWorker.register('service-worker.js');
let plot;
const localDate = () => {
    const now = new Date();
    return new Date(+now - now.getTimezoneOffset() * 60000).toISOString().slice(0,10);
};
const opened = localDate();
document.addEventListener('visibilitychange', () => {
    if (!document.hidden && opened !== localDate() && !document.querySelector('dialog')) location.reload();
});
window.openweightloss = {
    init: () => [opened, apk ? 'apk' : 'web', localStorage.server || '', localStorage.plan || '', localStorage.synced || ''],
    server: value => localStorage.server = value,
    signed: value => localStorage.synced = value ? 'yes' : 'no',
    save: json => localStorage.plan = json,
    dialog: show => {
        const modal = document.getElementById('modal');
        if (show && modal && !modal.open) modal.showModal();
        if (!document.getElementById('progress')) plot?.destroy();
    },
    chart(days, food, revised, details, start, finish, initialFinish, pause) {
        plot?.destroy();
        const canvas = document.getElementById('progress');
        const ctx = canvas.getContext('2d');
        const gradient = ctx.createLinearGradient(0,0,0,canvas.parentNode.clientHeight);
        gradient.addColorStop(0,'#21b9933d');
        gradient.addColorStop(1,'#21b99302');
        const line = (label, field, color, props = {}) => ({
            label, data: days.map(d => d[field]), borderColor:color, backgroundColor: color,
            pointRadius:0, pointHoverRadius:4, tension:.27, borderWidth:2, ...props
        });
        const milestones = (field, end) => days.map(d => {
            const n = (Date.parse(d.date) - Date.parse(start)) / 86400000;
            return d.date <= end && (n % 7 === 0 || d.date === end) ? d[field] : null;
        });
        const datasets = food ? [
            line('Eaten','calories','#ed9649',{type:'bar', borderRadius:4,borderWidth:0, maxBarThickness:34,order:2}),
            ...(pause ? [] : [line('Recommended','budget','#078669',{borderDash:[6,4]})]),
            line('Extra activity','activity','#8e7ad7',{type:'bar',borderRadius:4,borderWidth:0,maxBarThickness:24})
        ] : [
            line('Weight','weight','#08866a',{fill:true, backgroundColor:gradient, borderWidth:2.7,
                pointRadius:days.length <= 40 ? 3 : 1.5, pointBackgroundColor:'#fff',pointBorderWidth:1.8}),
            line('7-day average','average','#8874d7',{borderDash:[6,5],borderWidth:2.2}),
            line('Weekly plan','scheduled','#5074b9',{hidden:!details,borderDash:[4,4],spanGaps:true,pointRadius:days.length<15?3:0,
                data:milestones('scheduled', finish)}),
            ...(revised ? [line('Original','original','#88949f',{borderDash:[2,4],hidden:!details,spanGaps:true,pointRadius:days.length<15?3:0,
                data:milestones('original', initialFinish)})] : []),
            line('Estimated','theoretical','#d37c31',{hidden:true,borderDash:[3,4]})
        ];
        const labels = days.map(d => new Date(d.date+'T12:00:00').toLocaleDateString('en-US',
            {month:'short',day:'numeric',year:days.length>365?'2-digit':undefined}));
        Chart.defaults.font.family='Inter, sans-serif';
        plot = new Chart(ctx, {
            type:'line', data:{labels,datasets},
            options:{
                responsive:true, maintainAspectRatio:false,animation:false,
                interaction:{mode:'index',intersect:false},
                plugins:{legend:{display:false}, tooltip:{padding:12,cornerRadius:10,
                    callbacks:{label:c=>' '+c.dataset.label+'  '+c.parsed.y.toFixed(food?0:1)+(food?' kcal':' kg')}}},
                scales:{
                    x:{grid:{display:false},border:{display:false},ticks:{color:'#73817e',font:{size:11},
                        maxRotation:0,autoSkip:true,maxTicksLimit:innerWidth<560?4:7,padding:10}},
                    y:{beginAtZero:food,grace:food?0:'5%',border:{display:false,dash:[4,4]},
                        grid:{color:'#e3eae7',drawTicks:false},
                        ticks:{padding:10,maxTicksLimit:6,color:'#73817e',font:{size:11},callback:v=>Number(v.toFixed(2))+(food?'':' kg')}}
                }
            }
        });
        const legend = document.getElementById('legend');
        legend.replaceChildren();
        datasets.forEach((dataset,i)=>{
            const button=document.createElement('button');
            button.style.setProperty('--series',dataset.borderColor);
            button.className=dataset.borderDash?'dashed':'';
            button.textContent=dataset.label;
            button.setAttribute('aria-pressed',!dataset.hidden);
            button.onclick=()=>{
                const visible=plot.isDatasetVisible(i);
                plot.setDatasetVisibility(i,!visible);
                button.setAttribute('aria-pressed',!visible);
                plot.update();
            };
            legend.append(button);
        });
    }
};
