// Shared chart layer on Apache ECharts (vendor/echarts, Apache-2.0). Every chart in the app goes
// through here so it reads its colors from tokens.css, follows the light/dark theme, and resizes
// with its box. Load after echarts.min.js.
(function (window, document) {
    'use strict';

    const root = document.documentElement;
    const charts = new Set();

    // Base tokens are plain colors ECharts can read; derived tokens use color-mix(), so they are
    // resolved through a probe element into rgb().
    function color(name) {
        const probe = document.createElement('span');
        probe.style.color = 'var(' + name + ')';
        probe.style.display = 'none';
        document.body.appendChild(probe);
        const value = getComputedStyle(probe).color;
        probe.remove();
        return value;
    }

    function tokens() {
        return {
            text: color('--text'),
            muted: color('--muted'),
            line: color('--line'),
            surface: color('--surface'),
            surface2: color('--surface-2'),
            accent: color('--accent'),
            accentStrong: color('--accent-strong'),
            accentTint: color('--accent-tint'),
            successTint: color('--success-tint'),
            accentBrand: color('--accent-brand'),
            success: color('--success'),
            warning: color('--warning'),
            danger: color('--danger'),
            // Single quotes: ECharts writes the font into an SVG style attribute without escaping,
            // and a double-quoted name ("Segoe UI") would break the exported image.
            font: getComputedStyle(document.body).fontFamily.replace(/"/g, "'"),
            fontSize: 12
        };
    }

    // Defaults every chart shares: no animation flourish, token text, a calm grid.
    function base(t) {
        return {
            animationDuration: 300,
            textStyle: { color: t.text, fontFamily: t.font, fontSize: t.fontSize },
            grid: { left: 8, right: 8, top: 16, bottom: 4, containLabel: true },
            tooltip: {
                backgroundColor: t.surface,
                borderColor: t.line,
                textStyle: { color: t.text, fontFamily: t.font, fontSize: 13 },
                extraCssText: 'box-shadow: var(--shadow-popup); border-radius: 6px;'
            },
            aria: { enabled: true }
        };
    }

    /**
     * Draws a chart in el. build(tokens) returns the ECharts option; it runs again when the theme
     * changes, so colors never go stale. Returns { update(build), dispose() }.
     */
    function create(el, build) {
        if (!window.echarts || !el) {
            return null;
        }

        const instance = window.echarts.init(el, null, { renderer: 'svg' });
        const entry = { instance, build };
        const draw = function () {
            const t = tokens();
            const defaults = base(t);
            const option = entry.build(t);
            // A chart that sets its own tooltip words keeps the token colors of the box.
            const tooltip = option.tooltip ? { tooltip: Object.assign({}, defaults.tooltip, option.tooltip) } : {};
            instance.setOption(Object.assign(defaults, option, tooltip), true);
        };

        const resizer = typeof ResizeObserver === 'function'
            ? new ResizeObserver(function () { instance.resize(); })
            : null;
        resizer?.observe(el);

        entry.draw = draw;
        charts.add(entry);
        draw();

        return {
            /** The ECharts instance, for events (click on a node) and export. */
            instance: instance,
            update: function (nextBuild) {
                entry.build = nextBuild || entry.build;
                draw();
            },
            dispose: function () {
                resizer?.disconnect();
                charts.delete(entry);
                instance.dispose();
            }
        };
    }

    function redrawAll() {
        charts.forEach(function (entry) { entry.draw(); });
    }

    new MutationObserver(redrawAll).observe(root, { attributes: true, attributeFilter: ['data-theme'] });
    window.matchMedia?.('(prefers-color-scheme: dark)').addEventListener?.('change', redrawAll);

    /**
     * The chart as a PNG data URL (charts draw as SVG, so it is painted onto a canvas). The
     * background is the page surface; text uses a system font when the web font cannot load
     * inside the image. Resolves to null when the browser cannot paint it.
     */
    function toPng(chart, options) {
        const scale = options?.pixelRatio || 2;
        const el = chart?.instance?.getDom();
        if (!el) return Promise.resolve(null);
        const svg = chart.instance.getDataURL({ type: 'svg' });
        const width = el.clientWidth;
        const height = el.clientHeight;
        return new Promise(function (resolve) {
            const image = new Image();
            image.onload = function () {
                const canvas = document.createElement('canvas');
                canvas.width = Math.round(width * scale);
                canvas.height = Math.round(height * scale);
                const context = canvas.getContext('2d');
                context.fillStyle = color('--surface');
                context.fillRect(0, 0, canvas.width, canvas.height);
                context.drawImage(image, 0, 0, canvas.width, canvas.height);
                try {
                    resolve(canvas.toDataURL('image/png'));
                } catch (error) {
                    resolve(null);
                }
            };
            image.onerror = function () { resolve(null); };
            image.src = svg;
        });
    }

    window.ToolboxCharts = { create, tokens, toPng };
})(window, document);
