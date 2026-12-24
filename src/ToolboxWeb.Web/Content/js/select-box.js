// A server-rendered <select data-select-box> as a Kendo ComboBox (window.ToolboxSelect). Loaded by
// Views/Shared/_KendoScripts.cshtml, right after Kendo; without Kendo the plain select stays.
//
// The <select> stays in the form and keeps its value, so posting, `select.value` and CSS that reads
// `option:checked` work as before, and a pick still fires the select's own "change" event. Two things
// differ for page scripts:
//   ToolboxSelect.set(select, value)   // instead of select.value = value (the box would not follow)
//   ToolboxSelect.data(select).name    // data-* of the picked option (Kendo draws the options again)
//
// The box always holds one of its options: what is typed and fits none goes back to the last pick.
// The Jira screens build their pickers in the browser: they use mover.list / mover.combo (jira-move.js).
(function (window, document) {
    'use strict';

    // Up to this many options, a phone shows the list only, not its keyboard.
    const SHORT_LIST = 10;
    const boxes = new WeakMap();

    function dress(select) {
        const $ = window.jQuery;
        if (!select || boxes.has(select) || select.multiple || !$?.fn?.kendoComboBox) {
            return;
        }

        const items = Array.from(select.options, function (option) {
            return { text: option.text.trim(), value: option.value, data: Object.assign({}, option.dataset) };
        });
        let at = select.selectedIndex;

        // Kendo copies the select's classes onto its own box: Bootstrap's would size it twice.
        select.classList.remove('form-select', 'form-select-sm');
        const box = $(select).kendoComboBox({
            dataTextField: 'text',
            dataValueField: 'value',
            dataSource: items.map(function (item) { return { text: item.text, value: item.value }; }),
            filter: 'contains',
            suggest: true,
            clearButton: false,
            // As wide as its longest option; the height is in vendor-sync.css (.tbx-select-list).
            autoWidth: true,
            height: 'auto',
            index: at,
            change: function () {
                const value = String(this.value() ?? '');
                const text = this.text().trim();
                const next = items.findIndex(function (item) { return item.value === value && item.text === text; });
                const changed = next >= 0 && next !== at;
                if (next >= 0) {
                    at = next;
                }

                show();
                if (changed) {
                    // Kendo only tells jQuery listeners: page scripts and form tracking use the DOM event.
                    select.dispatchEvent(new Event('change', { bubbles: true }));
                }
            }
        }).data('kendoComboBox');
        const input = box.input[0];
        box.popup.element.addClass('tbx-select-list');

        // By position, not by value: an option may have an empty value ("All").
        function show() {
            if (box.dataSource.filter()) {
                box.dataSource.filter(null);
            }

            box.select(at);
            // Kendo leaves the typed text when the pick itself did not move (an empty value, for one).
            if (input.value !== items[at]?.text) {
                box.text(items[at]?.text ?? '');
            }
        }

        // What was typed but not picked goes away with the focus, once Kendo has read it.
        input.addEventListener('blur', function () {
            window.setTimeout(function () {
                if (document.activeElement !== input && input.value !== items[at]?.text) {
                    show();
                }
            }, 0);
        });

        // Escape closes the open list only, not the dialog around it. Kendo closes the list on the
        // text box itself, so whether it was open is read on the way down.
        let wasOpen = false;
        box.wrapper[0].addEventListener('keydown', function () { wasOpen = box.popup.visible(); }, true);
        box.wrapper[0].addEventListener('keydown', function (event) {
            if (event.key === 'Escape' && wasOpen) {
                event.stopPropagation();
            }
        });

        // Kendo names its text box "<name>_input", which would be posted (and show in a GET address).
        input.removeAttribute('name');
        input.spellcheck = false;
        ['aria-describedby', 'aria-label'].forEach(function (name) {
            if (select.hasAttribute(name)) {
                input.setAttribute(name, select.getAttribute(name));
            }
        });
        Array.from(select.labels || []).forEach(function (label) {
            label.addEventListener('click', function () { input.focus(); });
        });
        if (items.length <= SHORT_LIST) {
            input.setAttribute('inputmode', 'none');
        }

        // A click anywhere on the box opens the list, as on a plain select.
        input.addEventListener('click', function () { box.open(); });

        boxes.set(select, {
            set: function (value) {
                const next = items.findIndex(function (item) { return item.value === String(value ?? ''); });
                at = next >= 0 ? next : 0;
                show();
            },
            data: function () { return items[at]?.data || {}; }
        });
    }

    window.ToolboxSelect = {
        /** Dresses every select[data-select-box] inside root (the page itself is done on load). */
        init: function (root) {
            (root || document).querySelectorAll('select[data-select-box]').forEach(dress);
        },

        /** Picks an option from script; like select.value, it fires no event. */
        set: function (select, value) {
            const box = boxes.get(select);
            if (box) {
                box.set(value);
            } else if (select) {
                select.value = value;
            }
        },

        /** The data-* values of the picked option. */
        data: function (select) {
            return boxes.get(select)?.data() || select?.selectedOptions[0]?.dataset || {};
        }
    };

    window.ToolboxSelect.init();
})(window, document);
