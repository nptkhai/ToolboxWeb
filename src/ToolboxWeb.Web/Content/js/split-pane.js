// The bar between two columns (.tbx-splitter in components.css): drag it, move it with the arrow
// keys, double-click it for the usual width. The first column's width goes to a CSS variable of the
// container, whose grid reads it; nothing happens while the bar is hidden (narrow windows).
//
// const pane = Toolbox.splitPane({
//   handle,             // the bar: role="separator", tabindex="0", aria-orientation="vertical", a label
//   container,          // gets the variable
//   side,               // the first column, to measure
//   variable,           // '--jt-side'
//   min, share, start,  // least px, most of the container (0–1), usual width (px, or a share up to 1)
//   width,              // px kept from last time, 0 for the usual width
//   onMove(px),         // while the width changes
//   onSave(px)          // the person settled on a width; 0 after a double click
// });
// pane.refresh() after the container changed its size.
(function (window) {
    'use strict';

    const STEP = 24;

    window.Toolbox = window.Toolbox || {};
    window.Toolbox.splitPane = function ({ handle, container, side, variable, min = 240, share = 0.6, start = 0.4, width = 0, onMove, onSave }) {
        let kept = Number(width) || 0;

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
            onMove?.(value);
            return value;
        }

        function settle(wanted) {
            const value = apply(wanted);
            kept = wanted ? value : 0;
            onSave?.(kept);
        }

        const measured = () => side.getBoundingClientRect().width;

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
        return { refresh: () => apply(kept) };
    };
})(window);
