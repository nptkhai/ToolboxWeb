// The bar between two columns (Views/Shared/_Splitter.cshtml, .tbx-splitter in components.css): drag
// it, move it with the arrow keys, double-click it for the usual width. The first column's width goes
// to a CSS variable of the container, whose grid reads it; nothing happens while the bar is hidden
// (narrow windows). The container is watched, so its columns follow a window that changes size.
//
// Toolbox.splitPane({
//   container,          // the grid: first column, bar, second column
//   variable,           // '--jt-side'
//   min, share, start,  // least px, most of the container (0–1), usual width (px, or a share up to 1)
//   key,                // where this browser keeps the width: 'toolbox.split.<screen>'; or, for a
//   width, onSave(px)   // screen that keeps it with its other settings: the width kept (0 for the
// });                   // usual one), and what to do once the person settled on one (0 after a double click)
(function (window) {
    'use strict';

    const STEP = 24;

    function read(key) {
        try {
            return Number(window.localStorage.getItem(key)) || 0;
        } catch (error) {
            return 0;
        }
    }

    function store(key, width) {
        try {
            if (width) window.localStorage.setItem(key, String(width));
            else window.localStorage.removeItem(key);
        } catch (error) {
            // Private window or full storage: the width lasts as long as the page.
        }
    }

    window.Toolbox = window.Toolbox || {};
    window.Toolbox.splitPane = function ({ container, variable, min = 240, share = 0.6, start = 0.4, key = '', width = 0, onSave }) {
        const handle = container.querySelector(':scope > .tbx-splitter');
        const side = handle.previousElementSibling;
        let kept = key ? read(key) : Number(width) || 0;

        function apply(wanted) {
            const whole = container.clientWidth;
            // Hidden, or a screen in the background: there is nothing to measure yet.
            if (!whole) return 0;
            const most = Math.max(min, Math.round(whole * share));
            const usual = start <= 1 ? whole * start : start;
            const value = Math.min(most, Math.max(min, Math.round(wanted || usual)));
            container.style.setProperty(variable, value + 'px');
            handle.setAttribute('aria-valuemin', String(min));
            handle.setAttribute('aria-valuemax', String(most));
            handle.setAttribute('aria-valuenow', String(value));
            return value;
        }

        function settle(wanted) {
            const value = apply(wanted);
            kept = wanted ? value : 0;
            if (key) store(key, kept);
            onSave?.(kept);
        }

        const measured = () => side.getBoundingClientRect().width;
        const dragging = () => handle.classList.contains('is-dragging');

        handle.addEventListener('pointerdown', (event) => {
            if (event.button !== 0) return;
            event.preventDefault();
            handle.focus();
            const from = event.clientX;
            const before = measured();
            let value = 0;
            handle.setPointerCapture(event.pointerId);
            handle.classList.add('is-dragging');
            const move = (e) => {
                if (e.clientX !== from || value) value = apply(before + e.clientX - from);
            };
            const up = () => {
                handle.removeEventListener('pointermove', move);
                handle.removeEventListener('pointerup', up);
                handle.removeEventListener('pointercancel', up);
                handle.classList.remove('is-dragging');
                if (value) settle(value);
            };
            handle.addEventListener('pointermove', move);
            handle.addEventListener('pointerup', up);
            handle.addEventListener('pointercancel', up);
        });
        handle.addEventListener('dblclick', () => settle(0));
        handle.addEventListener('keydown', (event) => {
            if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
            event.preventDefault();
            settle(measured() + (event.key === 'ArrowRight' ? STEP : -STEP));
        });

        apply(kept);
        if (window.ResizeObserver) {
            // The rows of a dragged column wrap anew and change the height: that is no reason to go back.
            new ResizeObserver(() => { if (!dragging()) apply(kept); }).observe(container);
        }
    };
})(window);
