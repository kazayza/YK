// لوحة القيادة التنفيذية — ApexCharts محليًا (wwwroot/js/apexcharts.min.js).
// وحدة JS مستوردة من Blazor: renderExecutiveDashboard / disposeExecutiveDashboard.
// ألوان النظام (yk-theme-gold.css): فحمي/ذهبي + دلالات النظام.
const NAVY = '#0A0F1E', GOLD = '#D4AF37', GREEN = '#059669', RED = '#dc2626', SLATE = '#94a3b8';
const charts = new Map();

const fmt = v => Math.round(Number(v) || 0).toLocaleString('en-US');
const fmtK = v => {
    const n = Number(v) || 0, a = Math.abs(n);
    if (a >= 1000000) return (n / 1000000).toFixed(a >= 10000000 ? 0 : 1).replace(/\.0$/, '') + 'M';
    if (a >= 1000) return Math.round(n / 1000) + 'K';
    return fmt(n);
};

function base() {
    return {
        chart: { fontFamily: 'Tajawal, sans-serif', toolbar: { show: false }, animations: { enabled: true, speed: 500 } },
        dataLabels: { enabled: false },
        grid: { borderColor: '#f0ead9', strokeDashArray: 4 },
        tooltip: { style: { fontFamily: 'Tajawal, sans-serif' } }
    };
}

function render(id, options) {
    const el = document.getElementById(id);
    if (!el || typeof ApexCharts === 'undefined') return;
    const old = charts.get(id);
    if (old) { try { old.destroy(); } catch { /* عنصر أزيل */ } }
    el.innerHTML = '';
    const chart = new ApexCharts(el, options);
    charts.set(id, chart);
    chart.render();
}

function spark(id, data, color) {
    if (!Array.isArray(data) || data.length === 0) return;
    render(id, {
        chart: { type: 'area', height: 44, sparkline: { enabled: true }, fontFamily: 'Tajawal, sans-serif', animations: { enabled: false } },
        series: [{ data }],
        stroke: { curve: 'smooth', width: 2.2, colors: [color] },
        fill: { type: 'gradient', gradient: { shadeIntensity: 1, opacityFrom: .32, opacityTo: .02, stops: [0, 100] } },
        colors: [color],
        tooltip: { enabled: false }
    });
}

function donut(id, series, labels, colors, totalLabel, totalValue, percent) {
    // شرائح صفرية تربك نسب الدونات؛ تُحذف مع إبقاء محاذاة الاسم واللون، والقيم أرقام صريحة.
    const rows = (series || []).map((v, i) => ({ v: Number(v) || 0, label: labels[i], color: colors[i] }))
        .filter(r => r.v > 0);
    const sum = rows.reduce((a, r) => a + r.v, 0);
    render(id, {
        ...base(),
        chart: { ...base().chart, type: 'donut', height: 320 },
        series: rows.map(r => r.v), labels: rows.map(r => r.label), colors: rows.map(r => r.color),
        dataLabels: {
            enabled: sum > 0,
            formatter: (val, opts) => {
                const v = rows[opts.seriesIndex]?.v || 0;
                return sum > 0 ? (v / sum * 100).toFixed(1) + '%' : '';
            },
            style: { fontSize: '12px', fontWeight: 800 },
            dropShadow: { enabled: false }
        },
        plotOptions: {
            pie: {
                donut: {
                    size: '68%',
                    labels: {
                        show: true,
                        name: { fontSize: '13px', fontWeight: 700, color: SLATE },
                        value: {
                            fontSize: '24px', fontWeight: 900, color: NAVY,
                            formatter: v => percent ? fmtK(v) : fmt(v)
                        },
                        total: {
                            show: true, label: totalLabel, fontSize: '13px', fontWeight: 700, color: SLATE,
                            formatter: () => percent ? fmtK(totalValue) : fmt(totalValue)
                        }
                    }
                }
            }
        },
        stroke: { width: 3, colors: ['#fff'] },
        legend: {
            position: 'bottom', fontSize: '12.5px', fontWeight: 600,
            labels: { colors: '#475569' }, markers: { width: 10, height: 10, radius: 3 },
            itemMargin: { horizontal: 8, vertical: 3 },
            formatter: (name, opts) => {
                const v = rows[opts.seriesIndex]?.v || 0;
                return sum > 0 ? name + ' — ' + fmt(v) + ' (' + (v / sum * 100).toFixed(1) + '%)' : name;
            }
        },
        tooltip: {
            y: {
                formatter: v => percent && totalValue > 0
                    ? fmt(v) + ' ج.م (' + (v / totalValue * 100).toFixed(1) + '%)'
                    : fmt(v) + ' ج.م'
            }
        }
    });
}

function hbar(id, items, color) {
    if (!Array.isArray(items) || items.length === 0) return;
    render(id, {
        ...base(),
        chart: { ...base().chart, type: 'bar', height: 262 },
        series: [{ name: 'صافي القيمة', data: items.map(x => x.value) }],
        colors: [color],
        plotOptions: { bar: { horizontal: true, barHeight: '56%', borderRadius: 6, dataLabels: { position: 'top' } } },
        dataLabels: {
            enabled: true, formatter: v => fmt(v), offsetX: -6,
            style: { fontSize: '12px', fontWeight: 800, colors: [NAVY] }
        },
        xaxis: {
            categories: items.map(x => x.name),
            labels: { formatter: v => fmtK(v), style: { colors: SLATE, fontSize: '11px' } },
            axisBorder: { show: false }, axisTicks: { show: false }
        },
        yaxis: { labels: { style: { colors: '#475569', fontSize: '12.5px', fontWeight: 700 } } },
        grid: { ...base().grid, xaxis: { lines: { show: true } }, yaxis: { lines: { show: false } } },
        tooltip: { y: { formatter: v => fmt(v) + ' ج.م' } }
    });
}

export function renderExecutiveDashboard(data) {
    if (!data) return;
    if (typeof ApexCharts !== 'undefined')
        window.Apex = { fontFamily: 'Tajawal, sans-serif' };

    (data.kpis || []).forEach(k => {
        if (!k.locked) spark('exec-spark-' + k.key, k.spark, k.color);
    });

    const comboSeries = [];
    if (data.canPurchases) comboSeries.push({ name: 'المشتريات', type: 'column', data: data.monthlyPurchases || [] });
    if (data.canSales) comboSeries.push({ name: 'المبيعات', type: 'line', data: data.monthlySales || [] });
    if (comboSeries.length > 0) {
        render('exec-combo', {
            ...base(),
            chart: { ...base().chart, type: 'line', height: 320 },
            series: comboSeries,
            colors: comboSeries.map(s => s.type === 'column' ? GOLD : NAVY),
            stroke: { curve: 'smooth', width: comboSeries.map(s => s.type === 'column' ? 0 : 3.5) },
            markers: { size: 4, colors: [NAVY], strokeColors: '#fff', strokeWidth: 2 },
            plotOptions: { bar: { columnWidth: '52%', borderRadius: 5 } },
            fill: { opacity: comboSeries.map(s => s.type === 'column' ? .92 : 1) },
            xaxis: {
                categories: data.monthLabels || [],
                labels: { style: { colors: SLATE, fontSize: '12px', fontWeight: 600 } },
                axisBorder: { show: false }, axisTicks: { show: false }
            },
            yaxis: { labels: { formatter: v => fmtK(v), style: { colors: SLATE, fontSize: '11.5px' } } },
            legend: { show: false },
            tooltip: { y: { formatter: v => fmt(v) + ' ج.م' } }
        });
    }

    if (data.canSupplierAging) {
        const aging = data.supplierAging || {};
        donut('exec-aging', aging.buckets || [0, 0, 0, 0, 0],
            ['غير مستحق', 'متأخر 1–30 يومًا', '31–60 يومًا', '61–90 يومًا', 'أكثر من 90 يومًا'],
            [GREEN, '#d97706', RED, '#991b1b', '#94a3b8'],
            'إجمالي الموردين', aging.total || 0, false);
    }

    if (data.canCash) {
        render('exec-cashflow', {
            ...base(),
            chart: { ...base().chart, type: 'area', height: 288 },
            series: [
                { name: 'مقبوضات', data: data.cashReceipts || [] },
                { name: 'مدفوعات', data: data.cashPayments || [] }
            ],
            colors: [GREEN, RED],
            stroke: { curve: 'smooth', width: 2.6 },
            fill: { type: 'gradient', gradient: { shadeIntensity: 1, opacityFrom: .30, opacityTo: .02, stops: [0, 100] } },
            xaxis: {
                categories: data.cashflowLabels || [],
                labels: { style: { colors: SLATE, fontSize: '11.5px', fontWeight: 600 } },
                axisBorder: { show: false }, axisTicks: { show: false }
            },
            yaxis: { labels: { formatter: v => fmtK(v), style: { colors: SLATE, fontSize: '11.5px' } } },
            legend: { show: false },
            tooltip: { y: { formatter: v => fmt(v) + ' ج.م' } }
        });
    }

    const target = data.salesTarget || {};
    if (data.canSales && target.monthlyTarget > 0) {
        render('exec-goal', {
            ...base(),
            chart: { ...base().chart, type: 'radialBar', height: 252 },
            series: [target.gaugePercent || 0],
            labels: ['من الهدف'],
            colors: [GOLD],
            plotOptions: {
                radialBar: {
                    startAngle: -110, endAngle: 110,
                    hollow: { size: '64%' },
                    track: { background: '#f0ead9', strokeWidth: '100%' },
                    dataLabels: {
                        name: { fontSize: '13px', fontWeight: 700, color: SLATE, offsetY: 26 },
                        value: {
                            fontSize: '40px', fontWeight: 900, color: NAVY, offsetY: -16,
                            formatter: () => (target.percent || 0).toFixed(1) + '%'
                        }
                    }
                }
            },
            stroke: { lineCap: 'round' }
        });
    }

    if (data.canSalesItem) hbar('exec-topitems', data.topItems || [], NAVY);
    if (data.canSales) hbar('exec-topcust', data.topCustomers || [], GOLD);

    if (data.canPurchaseItem && Array.isArray(data.purchaseMix) && data.purchaseMix.length > 0) {
        const total = data.purchaseMix.reduce((sum, x) => sum + (x.value || 0), 0);
        donut('exec-mix', data.purchaseMix.map(x => x.value), data.purchaseMix.map(x => x.name),
            [GOLD, '#121A2E', '#9C7C2E', '#E8C86A', '#0284c7', '#94a3b8'],
            'المشتريات', total, true);
    }
}

export function disposeExecutiveDashboard() {
    charts.forEach(chart => { try { chart.destroy(); } catch { /* عنصر أزيل */ } });
    charts.clear();
}
