// Statistics (/statistics.html, Views/Jira/Dashboard.cshtml): the signed-in person's own work.
// Every figure comes from one JSON payload of the last sync: first from the page, then from
// GET /Jira/Dashboard when the period or the scope changes. None of these ask Jira; only the
// "Sync" button does (POST /Jira/SyncDashboard). A button with data-metric opens the list behind
// a figure, which is read at that moment (GET /Jira/DashboardItems). The rules are in
// Services/JiraStatistics.cs: this file only draws.
(function (window, document) {
    "use strict";

    const root = document.querySelector("[data-jd]");
    const jira = window.ToolboxJira;
    if (!root || !jira) {
        return;
    }

    const { escapeHtml, template, grid, dates } = jira;
    const fmt = window.Toolbox?.format;
    const $ = (selector) => root.querySelector(selector);
    const els = {
        form: $("[data-jd-form]"),
        range: $("[data-jd-range]"),
        scope: $("[data-jd-scope]"),
        syncText: $("[data-jd-sync-text]"),
        syncButtons: Array.from(root.querySelectorAll("[data-jd-sync]")),
        syncMore: $("[data-jd-sync-more]"),
        notice: $("[data-jd-notice]"),
        empty: $("[data-jd-empty]"),
        emptyText: $("[data-jd-empty-text]"),
        body: $("[data-jd-body]"),
        kpis: $("[data-jd-kpis]"),
        review: $("[data-jd-review]"),
        todo: $("[data-jd-todo]"),
        chart: $("[data-jd-chart]"),
        chartTitle: $("[data-jd-chart-title]"),
        chartSummary: $("[data-jd-chart-summary]"),
        types: $("[data-jd-types]"),
        estimate: $("[data-jd-estimate]")
    };

    const config = jira.parseJsonScript("jira-dashboard-config", {});
    const text = config.text || {};
    let data = jira.parseJsonScript("jira-dashboard-data", {});
    let chart = null;
    let requestId = 0;
    let syncing = false;
    // Empty until a person picks one: the server then uses the review's category, which it only
    // knows once something was synced.
    let pickedScope = new URLSearchParams(window.location.search).get("scope") || "";

    const locale = fmt?.locale || document.documentElement.lang || "vi-VN";
    const vietnamese = locale.toLowerCase().startsWith("vi");
    const t = (key, ...args) => template(text[key] || "", ...args);
    const number = (value, decimals) => (fmt ? fmt.number(value, decimals ?? 0) : String(value));
    const hours = (value) => jira.displayHours(Math.round((Number(value) || 0) * 100) / 100);
    // One decimal below ten percent, so 1.1% is not shown as 1%.
    const percent = (value) => (value === null || value === undefined ? "—" : `${number(value, value > 0 && value < 10 ? 1 : 0)}%`);
    const points = (value) => number(value, 1);
    const icon = (name, size) => window.Toolbox?.icon?.(name, size || 14) || "";
    const share = (part, whole) => (whole > 0 ? Math.max(0, Math.min(100, (part / whole) * 100)) : 0);

    // ------------------------------------------------------------------ pieces

    /** A figure that opens its list; plain text when there is nothing to list. */
    function figure(content, metric, count, options) {
        const settings = options || {};
        const className = settings.className || "";
        if (!count) {
            return `<span class="${className}">${escapeHtml(content)}</span>`;
        }

        return `<button type="button" class="jd-figure ${className}" data-metric="${escapeHtml(metric)}"`
            + (settings.group ? ` data-group="${escapeHtml(settings.group)}"` : "")
            + (settings.value !== undefined ? ` data-value="${escapeHtml(settings.value)}"` : "")
            + ` data-title="${escapeHtml(settings.title || content)}" title="${escapeHtml(text.ShowList)}">${escapeHtml(content)}</button>`;
    }

    function meter(value, tone, label) {
        return `<div class="jira-meter ${tone ? `is-${tone}` : ""}" role="progressbar" aria-valuemin="0" aria-valuemax="100"
                     aria-valuenow="${Math.round(value)}" aria-label="${escapeHtml(label)}"><span style="width:${value}%"></span></div>`;
    }

    function note(content, tone) {
        return content ? `<span class="jira-kpi-note ${tone ? `is-${tone}` : ""}">${escapeHtml(content)}</span>` : "";
    }

    let helpId = 0;

    /** An (i) button and the "how is this counted" text it opens. */
    function help(content) {
        helpId += 1;
        const id = `jd-help-${helpId}`;
        return {
            button: `<button type="button" class="btn btn-sm tbx-icon-button jira-kpi-info" aria-expanded="false" aria-controls="${id}"
                       title="${escapeHtml(text.HowCounted)}" data-jd-help>${icon("info")}<span class="visually-hidden">${escapeHtml(text.HowCounted)}</span></button>`,
            body: `<p class="jira-kpi-help" id="${id}" hidden>${escapeHtml(content)}</p>`
        };
    }

    function card(label, tag, value, body, helpText) {
        const about = helpText ? help(helpText) : { button: "", body: "" };
        return `<div class="jira-kpi jd-kpi">
            <span class="jira-kpi-label">${escapeHtml(label)}<span class="jd-tag">${escapeHtml(tag)}</span>${about.button}</span>
            ${about.body}
            ${value}
            ${body}
        </div>`;
    }

    /** "Up 12h compared with the period before"; lessIsBetter turns the colours round. */
    function change(current, previous, show, up, down, lessIsBetter) {
        if (previous === null || previous === undefined || current === null || current === undefined) {
            return note(text.NoCompare);
        }

        const gap = Number(current) - Number(previous);
        if (Math.abs(gap) < 0.05) {
            return note(text.Same);
        }

        const tone = lessIsBetter === undefined ? "" : (gap < 0) === lessIsBetter ? "success" : "warning";
        return note(template(gap > 0 ? up : down, show(Math.abs(gap))), tone);
    }

    const scopeName = () => (data.scope === config.allProjects ? text.AllProjects : data.scope);

    // ------------------------------------------------------------------ cards

    function renderCards(f) {
        const { logs, hours: worked, onTime, volume, backlog, quality } = f;
        const late = logs.nextDay + logs.later;
        const short = worked.expected - worked.logged;
        const value = (content, metric, count, options) =>
            figure(content, metric, count, Object.assign({ className: "jira-kpi-value" }, options));

        els.kpis.innerHTML = [
            card(text.Logs, text.AllProjects,
                value(percent(logs.latePercent), "logs", logs.total, { title: text.Logs }),
                logs.total
                    ? meter(share(late, logs.total), late ? "warning" : "success", text.Logs)
                        + `<span class="jira-kpi-detail jd-facts">
                            ${figure(t("Logs.Next", number(logs.nextDay)), "logs", logs.nextDay, { group: "nextDay", title: text.Logs })}
                            ${figure(t("Logs.Later", number(logs.later)), "logs", logs.later, { group: "later", title: text.Logs })}
                            ${figure(t("Logs.Same", number(logs.sameDay)), "logs", logs.sameDay, { group: "sameDay", title: text.Logs })}</span>`
                        + change(logs.latePercent, logs.previousLatePercent, (x) => number(x, 1), text.UpPoints, text.DownPoints, true)
                    : note(text["Logs.None"]),
                text["Logs.Help"]),
            card(text.Hours, text.AllProjects,
                value(hours(worked.logged), "hours", worked.logged, { title: text.Hours }),
                (worked.expected > 0
                    ? meter(share(worked.logged, worked.expected), short > 0.01 ? "warning" : "success", text.Hours)
                        + `<span class="jira-kpi-detail">${escapeHtml(t("Hours.Need", hours(worked.expected)))}</span>`
                        + (short > 0.01 ? note(t("Hours.Short", hours(short)), "warning") : note(text["Hours.Enough"], "success"))
                    : `<span class="jira-kpi-detail">${escapeHtml(text["Hours.NotStarted"])}</span>`)
                + change(worked.logged, worked.previous, hours, text.Up, text.Down)),
            card(text.OnTime, scopeName(),
                value(percent(onTime.percent), "onTime", onTime.total, { title: text.OnTime }),
                onTime.total
                    ? meter(share(onTime.onTime, onTime.total), "accent", text.OnTime)
                        + `<span class="jira-kpi-detail">${escapeHtml(t("OnTime.ByDone", number(onTime.onTime), number(onTime.total)))}</span>`
                        + note(t("OnTime.ByWork", percent(onTime.byWorkPercent)))
                        + change(onTime.percent, onTime.previousPercent, (x) => number(x, 1), text.UpPoints, text.DownPoints, false)
                    : note(text["OnTime.None"]),
                text["OnTime.Help"]),
            card(text.Volume, scopeName(),
                value(t("Volume.Done", number(volume.done)), "done", volume.done, { title: text["List.done"] }),
                `<span class="jira-kpi-detail jd-facts">${figure(t("Volume.Received", number(volume.received)), "received", volume.received, { title: text["List.received"] })}</span>`
                + (volume.previousDone === null || volume.previousDone === undefined
                    ? note(text.NoCompare)
                    : note(t("Volume.Previous", number(volume.previousDone), number(volume.previousReceived))))),
            card(text.Backlog, scopeName(),
                value(number(backlog.open), "open", backlog.open + backlog.waiting, { title: text.Backlog }),
                (backlog.open + backlog.waiting
                    ? `<span class="jira-kpi-detail jd-facts">
                        ${figure(t("Backlog.Overdue", number(backlog.overdue)), "open", backlog.overdue, { group: "overdue", title: text.Backlog, className: backlog.overdue ? "is-danger" : "" })}
                        ${figure(t("Backlog.NoDue", number(backlog.noDue)), "open", backlog.noDue, { group: "openNoDue", title: text.Backlog })}
                        ${backlog.waiting ? figure(t("Backlog.Waiting", number(backlog.waiting)), "open", backlog.waiting, { group: "waiting", title: text.Backlog }) : ""}</span>`
                    : note(text["Backlog.None"], "success"))
                + note(text["Backlog.Now"])),
            card(text.Quality, scopeName(),
                value(number(quality.reopened), "quality", quality.reopened, { group: "reopened", title: text.Quality }),
                `<span class="jira-kpi-detail">${escapeHtml(text["Quality.Reopened"])}</span>
                 <span class="jira-kpi-detail jd-facts">
                    ${figure(t("Quality.Returned", number(quality.returned)), "quality", quality.returned, { group: "returned", title: text.Quality })}
                    ${figure(t("Quality.Rejected", number(quality.rejected)), "quality", quality.rejected, { group: "rejected", title: text.Quality })}</span>`,
                text["Quality.Help"])
        ].join("");
    }

    // ------------------------------------------------------------------ the yearly review and what costs points

    function lossFix(loss, p) {
        if (loss.cause !== "open") {
            return loss.cause === "closedLate"
                ? t("Loss.closedLate.Fix", points(p.onTimeScore), points(p.onTimeScoreIfClosedThen))
                : text[`Loss.${loss.cause}.Fix`];
        }

        return p.openNoDue && p.controlScoreWithDueDates > p.controlScore
            ? t("Loss.open.FixDue", number(p.openNoDue), points(p.controlScoreWithDueDates))
            : t("Loss.open.FixStep", number(p.toNextStep), points(p.nextStepScore));
    }

    function renderReview(p) {
        const about = help(text["Review.Help"]);
        const head = `<header class="jira-panel-head jd-review-head">
                <div>
                    <h2 id="jd-review-title">${escapeHtml(t("Review.Title", p.year))}</h2>
                    <p class="jira-panel-sub">${escapeHtml(scopeName())}</p>
                </div>
                ${about.button}
            </header>${about.body}`;
        if (!p.done && !p.open) {
            els.review.innerHTML = head + `<p class="jd-none">${escapeHtml(text["Review.Empty"])}</p>`;
            return;
        }

        const part = (label, score, max, detail, metric, count) => `<div class="jd-part">
                <span class="jd-part-name">${escapeHtml(label)}</span>
                <span class="jd-part-score">${escapeHtml(t("Review.Points", points(score), points(max)))}</span>
                ${meter(share(score, max), score >= max * 0.7 ? "success" : score >= max * 0.4 ? "accent" : "warning", label)}
                ${figure(detail, metric, count, { className: "jd-part-detail", title: label })}
            </div>`;
        const losses = p.losses.map((loss) => `<li>
                <button type="button" class="jd-row" data-metric="${loss.cause === "open" ? "reviewOpen" : "reviewDone"}"
                        ${loss.cause === "open" ? "" : `data-group="${loss.cause}"`} data-title="${escapeHtml(text[`Loss.${loss.cause}`])}" title="${escapeHtml(text.ShowList)}">
                    <span class="jd-row-lead is-loss">−${escapeHtml(points(loss.points))}</span>
                    <span class="jd-row-main"><span class="jd-row-title">${escapeHtml(text[`Loss.${loss.cause}`])}</span>
                        <span class="jd-row-note">${escapeHtml(lossFix(loss, p))}</span></span>
                    <span class="jd-row-count">${escapeHtml(t("Issues", number(loss.count)))}</span>
                </button></li>`).join("");

        els.review.innerHTML = head
            + `<p class="jd-score"><strong>${escapeHtml(points(p.score))}</strong> / ${escapeHtml(t("Loss.Points", points(config.onTimePoints + config.controlPoints)))}</p>
            <div class="jd-parts">
                ${part(text["Review.OnTime"], p.onTimeScore, config.onTimePoints, t("Review.OnTimeDetail", number(p.onTime), number(p.done)), "reviewDone", p.done)}
                ${part(text["Review.Control"], p.controlScore, config.controlPoints, t("Review.ControlDetail", number(p.openLate), number(p.open)), "reviewOpen", p.open)}
            </div>
            <h3 class="jd-subhead">${escapeHtml(p.losses.length ? text["Loss.Title"] : text["Loss.None"])}</h3>
            <ul class="jd-list">${losses}</ul>`;
    }

    function renderTodo(f) {
        const rows = [
            { count: f.backlog.overdue, label: text["Todo.Overdue"], metric: "open", group: "overdue", tone: "is-danger" },
            { count: f.backlog.noDue, label: text["Todo.NoDue"], metric: "open", group: "openNoDue" },
            { count: f.untypedCount, label: text["Todo.Untyped"], metric: "type", value: "" },
            { count: f.hours.shortDays, label: text["Todo.ShortDays"], metric: "shortDays" },
            { count: f.hours.emptyDays, label: text["Todo.EmptyDays"], metric: "emptyDays", note: text["Todo.EmptyDaysNote"] }
        ].filter((row) => row.count > 0);
        els.todo.innerHTML = rows.length
            ? rows.map((row) => `<li><button type="button" class="jd-row" data-metric="${row.metric}"
                    ${row.group ? `data-group="${row.group}"` : ""} ${row.value !== undefined ? `data-value="${row.value}"` : ""}
                    data-title="${escapeHtml(row.label)}" title="${escapeHtml(text.ShowList)}">
                    <span class="jd-row-lead ${row.tone || ""}">${escapeHtml(number(row.count))}</span>
                    <span class="jd-row-main"><span class="jd-row-title">${escapeHtml(row.label)}</span>
                        ${row.note ? `<span class="jd-row-note">${escapeHtml(row.note)}</span>` : ""}</span>
                    ${icon("chevron-right", 16)}
                </button></li>`).join("")
            : `<li class="jd-none">${escapeHtml(text["Todo.None"])}</li>`;
    }

    // ------------------------------------------------------------------ chart

    const weekdayShort = vietnamese
        ? ["CN", "T2", "T3", "T4", "T5", "T6", "T7"]
        : Array.from({ length: 7 }, (_, i) => new Intl.DateTimeFormat(locale, { weekday: "short" }).format(new Date(2026, 0, 4 + i)));
    const weekdayLong = new Intl.DateTimeFormat(locale, { weekday: "long" });
    const monthShort = new Intl.DateTimeFormat(locale, { month: "short" });
    const monthLong = new Intl.DateTimeFormat(locale, { month: "long", year: "numeric" });
    const PARTS = [
        { field: "sameDay", label: "Chart.Same", color: "success" },
        { field: "nextDay", label: "Chart.Next", color: "accentBrand" },
        { field: "later", label: "Chart.Later", color: "danger" }
    ];
    const total = (bar) => PARTS.reduce((sum, part) => sum + (Number(bar[part.field]) || 0), 0);
    const byMonth = () => data.figures?.barUnit === "month";

    function barDate(bar) {
        return byMonth() ? dates.parseIsoMonth(bar.key) : dates.parseIsoDate(bar.key);
    }

    function barName(bar) {
        const date = barDate(bar);
        return byMonth() ? monthLong.format(date) : `${weekdayLong.format(date)}, ${jira.displayDate(date)}`;
    }

    function barTotal(bar) {
        return Number(bar.target) > 0
            ? t("Chart.Total", barName(bar), hours(total(bar)), hours(bar.target))
            : t("Chart.TotalNoTarget", barName(bar), hours(total(bar)));
    }

    function chartOption(colors) {
        const bars = data.figures?.bars || [];
        const daily = !byMonth();
        const day = Math.max(0, ...bars.map((bar) => (daily ? Number(bar.target) : 0)));
        const peak = Math.max(0, ...bars.map(total));
        const parts = (bar) => PARTS.filter((part) => Number(bar[part.field]) > 0).map((part) => `${text[part.label]}: ${hours(bar[part.field])}`);
        return {
            // Screen readers get the same words as the tooltips.
            aria: { enabled: true, label: { description: [els.chartTitle.textContent].concat(bars.map((bar) => [barTotal(bar)].concat(parts(bar)).join(", "))).join(". ") } },
            // On a phone the legend takes two lines.
            grid: { left: 4, right: 12, top: els.chart.clientWidth < 460 ? 58 : 36, bottom: 4, containLabel: true },
            legend: {
                top: 0,
                left: 0,
                itemWidth: 10,
                itemHeight: 10,
                icon: "roundRect",
                selectedMode: false,
                textStyle: { color: colors.muted }
            },
            tooltip: {
                trigger: "axis",
                // Inside its box: a tooltip past the edge of a phone widens the whole page.
                confine: true,
                axisPointer: { type: "shadow", shadowStyle: { color: colors.surface2, opacity: 0.6 } },
                formatter(params) {
                    const bar = bars[params[0]?.dataIndex];
                    return bar ? [barTotal(bar)].concat(parts(bar)).map(escapeHtml).join("<br>") : "";
                }
            },
            xAxis: {
                type: "category",
                data: bars.map((bar) => {
                    const date = barDate(bar);
                    // A month of bars only has room for the day number.
                    return !daily ? (vietnamese && els.chart.clientWidth < 460 ? `T${date.getMonth() + 1}` : monthShort.format(date))
                        : bars.length > 10 ? String(date.getDate())
                        : `${weekdayShort[date.getDay()]}\n${jira.shortDate(date)}`;
                }),
                axisTick: { show: false },
                axisLine: { lineStyle: { color: colors.line } },
                axisLabel: { color: colors.muted, interval: 0, hideOverlap: true, lineHeight: 16 }
            },
            yAxis: {
                type: "value",
                min: 0,
                // Keep the line of a full day inside the chart even in a light week.
                max: daily ? Math.max(10, Math.ceil((peak + 1) / 2) * 2) : null,
                interval: daily ? 2 : null,
                splitNumber: 4,
                axisLabel: { color: colors.muted, formatter: (value) => `${number(value)}h` },
                splitLine: { lineStyle: { color: colors.line } }
            },
            series: PARTS.map((part, index) => ({
                name: text[part.label],
                type: "bar",
                stack: "hours",
                cursor: "pointer",
                barMaxWidth: 36,
                color: colors[part.color],
                itemStyle: { borderColor: colors.surface, borderWidth: 1 },
                data: bars.map((bar) => Number(bar[part.field]) || 0),
                markLine: index === 0 && day > 0 ? {
                    silent: true,
                    symbol: "none",
                    lineStyle: { color: colors.muted, type: "dashed", width: 1 },
                    label: { color: colors.muted, formatter: t("Chart.Target", hours(day)), position: "insideEndTop" },
                    data: [{ yAxis: day }]
                } : undefined
            }))
        };
    }

    function renderChart(f) {
        const bars = f.bars;
        els.chartTitle.textContent = byMonth() ? text["Chart.Month"] : text["Chart.Day"];
        const past = bars.filter((bar) => Number(bar.target) > 0 && !bar.isFuture);
        const full = past.filter((bar) => total(bar) >= Number(bar.target));
        els.chartSummary.textContent = bars.every((bar) => total(bar) === 0)
            ? text["Chart.Empty"]
            : !byMonth() && past.length ? t("Chart.Summary", number(full.length), number(past.length)) : "";
        if (chart) {
            chart.update(chartOption);
            return;
        }

        chart = window.ToolboxCharts?.create(els.chart, chartOption) || null;
        // Anywhere in a column, not only on its bar: a short bar is hard to hit.
        chart?.instance.getZr().on("click", (event) => {
            const at = [event.offsetX, event.offsetY];
            if (!chart.instance.containPixel("grid", at)) {
                return;
            }

            const bar = data.figures?.bars[chart.instance.convertFromPixel({ seriesIndex: 0 }, at)[0]];
            if (bar && total(bar) > 0) {
                chart.instance.dispatchAction({ type: "hideTip" });
                openList({ metric: "bar", value: bar.key, title: t("List.bar", barName(bar)) });
            }
        });
    }

    // ------------------------------------------------------------------ hours by kind of work, estimates

    function renderTypes(types) {
        const all = types.reduce((sum, type) => sum + type.hours, 0);
        const max = Math.max(0, ...types.map((type) => type.hours));
        els.types.innerHTML = types.length
            ? types.map((type) => {
                const name = type.issue ? text["Types.Issue"] : type.type || text["Types.None"];
                const gap = type.previousHours === null || type.previousHours === undefined ? null : type.hours - type.previousHours;
                const compared = gap === null ? "" : Math.abs(gap) < 0.05 ? text.Same : template(gap > 0 ? text.Up : text.Down, hours(Math.abs(gap)));
                // The bar is in proportion to the hours; its smallest width (CSS) is two pixels.
                return `<li><button type="button" class="jd-type${type.type ? "" : " is-none"}" data-metric="type" data-value="${escapeHtml(type.issue ? config.issueType : type.type)}"
                        data-title="${escapeHtml(name)}" title="${escapeHtml(compared || text.ShowList)}">
                    <span class="jd-type-name">${escapeHtml(name)}</span>
                    <span class="jd-type-bar" aria-hidden="true"><span style="width:${share(type.hours, max)}%"></span></span>
                    <span class="jd-type-hours">${escapeHtml(hours(type.hours))}</span>
                    <span class="jd-type-share">${escapeHtml(percent(share(type.hours, all)))}</span>
                    <span class="jd-type-change">${gap === null || Math.abs(gap) < 0.05 ? "" : `${icon(gap > 0 ? "arrow-up" : "arrow-down", 12)}${escapeHtml(hours(Math.abs(gap)))}`}<span class="visually-hidden">${escapeHtml(compared)}</span></span>
                    <span class="jd-type-count">${escapeHtml(t("Types.Count", number(type.count)))} · ${escapeHtml(t("Types.Average", hours(type.hours / type.count)))}</span>
                </button></li>`;
            }).join("")
            : `<li class="jd-none">${escapeHtml(text["Types.Empty"])}</li>`;
    }

    function renderEstimates(e) {
        if (!e.total) {
            els.estimate.innerHTML = `<p class="jd-none">${escapeHtml(text["Estimate.Empty"])}</p>`;
            return;
        }

        const estimated = e.total - e.none;
        const row = (key, count, detail) => `<li>${count
            ? `<button type="button" class="jd-row" data-metric="estimate" data-group="${key}" data-title="${escapeHtml(text["Group." + key])}" title="${escapeHtml(text.ShowList)}">`
            : `<span class="jd-row">`}
                <span class="jd-row-lead">${escapeHtml(number(count))}</span>
                <span class="jd-row-main"><span class="jd-row-title">${escapeHtml(detail)}</span></span>
                <span class="jd-row-count">${escapeHtml(percent(share(count, key === "none" ? e.total : estimated)))}</span>
            ${count ? "</button>" : "</span>"}</li>`;
        els.estimate.innerHTML = `<ul class="jd-list">
                ${row("equal", e.equal, text["Estimate.Equal"])}
                ${row("under", e.under, t("Estimate.Under", hours(e.underHours)))}
                ${row("over", e.over, t("Estimate.Over", hours(e.overHours)))}
                ${row("none", e.none, text["Estimate.None"])}
            </ul>
            ${estimated && e.equal / estimated >= 0.9 ? `<p class="jd-remark">${icon("info")}<span>${escapeHtml(text["Estimate.Note"])}</span></p>` : ""}
            <p class="jd-median"><span>${escapeHtml(text["Estimate.Median"])}</span><strong>${escapeHtml(t("Estimate.MedianDays", number(e.medianDays, 1)))}</strong></p>`;
    }

    // ------------------------------------------------------------------ the whole page

    function renderScope() {
        // The review's category (or the one with most issues) and every project: two choices are enough.
        const main = (data.scopes || []).includes(config.reviewCategory) ? config.reviewCategory : data.scopes?.[0];
        els.scope.hidden = !main || !data.figures;
        els.scope.innerHTML = [main, config.allProjects].filter(Boolean).map((scope) =>
            `<button type="button" class="tbx-chip" data-jd-pick-scope="${escapeHtml(scope)}" aria-pressed="${scope === data.scope}">${escapeHtml(scope === config.allProjects ? text.AllProjects : scope)}</button>`).join("");
    }

    function renderSyncText() {
        if (syncing) {
            return;
        }

        const fresh = data.syncedAt && Date.now() - new Date(data.syncedAt).getTime() < 60000;
        els.syncText.textContent = !data.syncedAt ? "" : fresh ? text["Sync.Now"] : t("Sync.At", fmt?.relative(data.syncedAt) || "");
        els.syncText.title = data.syncedAt && fmt ? `${fmt.dateTime(data.syncedAt)} · ${t("Issues", number(data.issueCount))}` : "";
    }

    function render() {
        const f = data.figures;
        const missing = (data.missingYears || []).join(", ");
        els.range.textContent = data.filter?.rangeLabel || "";
        els.empty.hidden = Boolean(f);
        els.body.hidden = !f;
        els.emptyText.textContent = t("Sync.Empty", missing);
        els.notice.hidden = !f || !missing;
        els.notice.textContent = t("Sync.MissingYear", missing);
        renderScope();
        renderSyncText();
        if (!f) {
            return;
        }

        helpId = 0;
        renderCards(f);
        renderReview(f.progress);
        renderTodo(f);
        renderChart(f);
        renderTypes(f.types);
        renderEstimates(f.estimates);
    }

    function params(extra) {
        const state = picker.state();
        return new URLSearchParams(Object.assign({ periodType: state.periodType, periodValue: state.periodValue }, pickedScope ? { scope: pickedScope } : {}, extra));
    }

    function show(next) {
        data = next;
        if (data.filter?.periodType) {
            picker.apply(data.filter.periodType, data.filter.periodValue);
        }

        render();
        window.history.replaceState({}, "", `${els.form.getAttribute("action")}?${params()}`);
    }

    async function load() {
        // A later change wins over an earlier answer that arrives late.
        const current = ++requestId;
        root.classList.add("is-loading");
        try {
            const next = await jira.request(`${config.dataUrl}?${params()}`, null, config);
            if (current === requestId) {
                show(next);
            }
        } catch (error) {
            if (current === requestId) {
                window.Toolbox?.notify(error.answered && error.message || text["Load.Failed"], "error");
            }
        } finally {
            if (current === requestId) {
                root.classList.remove("is-loading");
            }
        }
    }

    // ------------------------------------------------------------------ sync

    function setSyncing(on) {
        syncing = on;
        els.syncButtons.concat(els.syncMore).forEach((button) => { button.disabled = on; });
        root.classList.toggle("is-syncing", on);
        if (on) {
            els.syncText.textContent = text["Sync.Running"];
            els.syncText.title = "";
        } else {
            renderSyncText();
        }
    }

    async function sync(full) {
        if (syncing) {
            return;
        }

        const state = picker.state();
        setSyncing(true);
        const timer = window.setInterval(async () => {
            const progress = await jira.request(config.progressUrl, null, config).catch(() => null);
            if (syncing && progress?.total) {
                els.syncText.textContent = t("Sync.Progress", number(progress.done), number(progress.total));
            }
        }, 1000);
        try {
            const next = await jira.request(config.syncUrl, { periodType: state.periodType, periodValue: state.periodValue, scope: pickedScope, full: Boolean(full) }, config);
            const now = picker.state();
            window.Toolbox?.notify(t("Sync.Done", number(next.issueCount)), "success");
            // Another period was picked meanwhile: read that one instead.
            if (now.periodType === state.periodType && now.periodValue === state.periodValue) {
                requestId += 1;
                root.classList.remove("is-loading");
                show(next);
            } else {
                load();
            }
        } catch (error) {
            window.Toolbox?.notify(error.answered && error.message || text["Sync.Failed"], "error");
        } finally {
            window.clearInterval(timer);
            setSyncing(false);
        }
    }

    // ------------------------------------------------------------------ the list behind a figure

    const modalEl = document.getElementById("jd-list-modal");
    // Out of the page frame, whose stacking order would put the backdrop over the dialog. The host
    // keeps the names the shared table styles look for (as on Catalogs).
    const modalHost = document.createElement("div");
    modalHost.className = "content-area tbx-modal-host";
    modalHost.appendChild(modalEl);
    document.body.appendChild(modalHost);
    const listEls = {
        title: document.getElementById("jd-list-title"),
        sub: modalEl.querySelector("[data-jd-list-sub]"),
        chips: modalEl.querySelector("[data-jd-list-chips]"),
        grid: modalEl.querySelector("[data-jd-list-grid]"),
        export: modalEl.querySelector("[data-jd-list-export]")
    };
    let list = null;
    let listTable = null;
    let listId = 0;

    const TONES = {
        onTime: "success", closedLate: "warning", lateWork: "danger", noLog: "danger", noDue: "warning",
        overdue: "danger", openNoDue: "warning", inTime: "success", waiting: "neutral",
        sameDay: "success", nextDay: "accent", later: "danger",
        reopened: "warning", returned: "warning", rejected: "neutral",
        equal: "success", over: "danger", under: "accent", none: "warning"
    };

    const day = (value) => (value ? jira.displayDate(value) : "-");
    const wall = (value) => (value ? `${jira.displayDate(value)} ${String(value).slice(11, 16)}` : "-");
    const reason = (row) => (row.daysLate > 0 && row.group !== "sameDay" ? `${text["Group." + row.group]} · ${t("DaysLate", number(row.daysLate))}` : text["Group." + row.group] || "");

    // Columns by what a row is. text: the cell as a person reads it; raw: the value for Excel.
    function listColumns() {
        const { items, request } = list;
        const col = (key, title, options) => Object.assign({ key, title: text["Column." + title] }, options);
        const reasonColumn = items.groups.length
            ? [col("group", "reason", { width: 215, keep: 2, raw: reason, html: (row) => `<span class="tbx-pill is-${TONES[row.group] || "neutral"}">${escapeHtml(reason(row))}</span>` })]
            : [];
        const issue = [
            col("key", "key", { width: 130, keep: 0, html: (row) => jira.issueLink(row.key, config.browseBaseUrl) }),
            col("summary", "summary", { left: true, grow: 3, min: 280, keep: 1, raw: (row) => row.summary })
        ];
        const hoursColumn = (title) => col("hours", title, { width: title === "hoursPeriod" ? 130 : 95, right: true, keep: 3, html: (row) => (row.hours ? hours(row.hours) : "-"), raw: (row) => row.hours, number: true });
        if (items.kind === "day") {
            return [
                col("day", "day", { html: (row) => day(row.day), raw: (row) => dates.parseIsoDate(row.day), keep: 0 }),
                col("weekday", "weekday", { html: (row) => weekdayLong.format(dates.parseIsoDate(row.day)), raw: (row) => weekdayLong.format(dates.parseIsoDate(row.day)), keep: 0 }),
                hoursColumn("hours"),
                col("missing", "missing", { right: true, keep: 0, html: (row) => hours(row.estimateHours - row.hours), raw: (row) => row.estimateHours - row.hours, number: true })
            ];
        }

        if (items.kind === "log") {
            return issue.concat([
                col("day", "workDay", { width: 120, keep: 4, html: (row) => day(row.day), raw: (row) => dates.parseIsoDate(row.day) }),
                col("writtenAt", "writtenAt", { width: 150, keep: 5, html: (row) => wall(row.writtenAt), raw: (row) => wall(row.writtenAt) }),
                hoursColumn("hours")
            ], reasonColumn);
        }

        return issue.concat([
            col("type", "type", { width: 130, keep: 8, html: (row) => escapeHtml(row.type || "-"), raw: (row) => row.type }),
            col("status", "status", { width: 115, keep: 7, html: (row) => jira.statusPill(row.status, row.statusTone), raw: (row) => row.status }),
            col("due", "due", { width: 110, keep: 4, html: (row) => day(row.due), raw: (row) => dates.parseIsoDate(row.due) }),
            col("lastWork", "lastWork", { width: 135, keep: 6, html: (row) => day(row.lastWork), raw: (row) => dates.parseIsoDate(row.lastWork) }),
            col("done", "done", { width: 120, keep: 5, html: (row) => day(row.done), raw: (row) => dates.parseIsoDate(row.done) }),
            col("estimateHours", "estimate", { width: 110, right: true, keep: 9, html: (row) => (row.estimateHours ? hours(row.estimateHours) : "-"), raw: (row) => row.estimateHours, number: true }),
            hoursColumn(["hours", "type"].includes(request.metric) ? "hoursPeriod" : "hours")
        ], reasonColumn)
            // Only what says something here: open work was never finished, the rows of one kind of work
            // all have that kind, and the estimate matters where it is compared or planned with.
            .filter((column) => column.key !== "done" || items.rows.some((row) => row.done))
            .filter((column) => column.key !== "type" || request.metric !== "type")
            .filter((column) => column.key !== "estimateHours" || ["estimate", "open", "reviewOpen", "hours", "type"].includes(request.metric));
    }

    const listRows = () => list.items.rows.filter((row) => list.group === "all" || row.group === list.group);

    function renderListTable() {
        listTable?.destroy();
        listTable = null;
        listEls.grid.innerHTML = "";
        const rows = listRows();
        listEls.export.disabled = rows.length === 0;
        if (!window.Tabulator) {
            return;
        }

        const narrow = grid.isNarrow();
        const columns = listColumns().map((column) => Object.assign({
            title: column.title,
            field: column.key,
            hozAlign: column.left ? "left" : column.right ? "right" : "center",
            responsive: column.keep,
            sorter: column.number ? "number" : "string",
            formatter: (cell) => (column.html ? column.html(cell.getRow().getData()) : escapeHtml(cell.getValue() || "-"))
        },
        // Tabulator takes an undefined width or minWidth for a number, so only what is set goes along.
        column.width ? { width: column.width } : {},
        column.min ? { minWidth: narrow ? 150 : column.min } : {},
        column.grow ? { widthGrow: column.grow } : {}));
        if (narrow) {
            columns.unshift(grid.collapseColumn());
        }

        listTable = new window.Tabulator(listEls.grid, grid.options({
            data: rows,
            // Rows are drawn as they come into view: a year has hundreds of them.
            ...(rows.length > 12 ? { height: Math.min(560, Math.round(window.innerHeight * 0.6)) } : {}),
            placeholder: text["List.Empty"],
            responsiveLayout: narrow ? "collapse" : "hide",
            responsiveLayoutCollapseStartOpen: false,
            columns
        }));
    }

    function renderListChips() {
        const { items } = list;
        const groups = items.groups.length > 1 ? ["all"].concat(items.groups) : [];
        listEls.chips.innerHTML = groups.map((group) => {
            const count = group === "all" ? items.rows.length : items.rows.filter((row) => row.group === group).length;
            return `<button type="button" class="tbx-chip" data-jd-group="${group}" aria-pressed="${group === list.group}">${escapeHtml(text["Group." + group])} <span class="jira-chip-count">${escapeHtml(number(count))}</span></button>`;
        }).join("");
    }

    function renderListSub() {
        const count = number(listRows().length);
        const words = list.items.kind === "day" ? "List.CountDays" : list.items.kind === "log" ? "List.CountLogs" : "List.Count";
        const { metric } = list.request;
        const when = metric === "open" ? text["Backlog.Now"]
            : metric.startsWith("review") ? t("List.CreatedIn", data.figures.progress.year)
            : metric === "bar" ? "" : data.filter?.rangeLabel;
        listEls.sub.textContent = [t(words, count), when].filter(Boolean).join(" · ");
    }

    async function openList(request) {
        const current = ++listId;
        list = null;
        listTable?.destroy();
        listTable = null;
        listEls.title.textContent = request.title;
        listEls.sub.textContent = "";
        listEls.chips.innerHTML = "";
        listEls.export.disabled = true;
        listEls.grid.innerHTML = '<span class="tbx-skeleton jd-list-skeleton"></span>'.repeat(5);
        listEls.grid.setAttribute("aria-busy", "true");
        // The table measures itself, so it is drawn once the dialog is open.
        const opened = modalEl.classList.contains("show")
            ? Promise.resolve()
            : new Promise((resolve) => modalEl.addEventListener("shown.bs.modal", resolve, { once: true }));
        window.bootstrap.Modal.getOrCreateInstance(modalEl).show();
        try {
            const extra = { metric: request.metric };
            if (request.value !== undefined) {
                extra.value = request.value;
            }

            const [items] = await Promise.all([jira.request(`${config.itemsUrl}?${params(extra)}`, null, config), opened]);
            if (current !== listId) {
                return;
            }

            list = { items, request, group: items.groups.length > 1 && items.groups.includes(request.group) ? request.group : "all" };
            renderListChips();
            renderListSub();
            renderListTable();
        } catch (error) {
            if (current === listId) {
                listEls.grid.innerHTML = `<div class="alert alert-danger jira-dashboard-alert" role="alert">${escapeHtml(error.answered && error.message || text["List.Failed"])}</div>`;
            }
        } finally {
            if (current === listId) {
                listEls.grid.setAttribute("aria-busy", "false");
            }
        }
    }

    listEls.chips.addEventListener("click", (event) => {
        const chip = event.target.closest("[data-jd-group]");
        if (chip && list) {
            list.group = chip.dataset.jdGroup;
            renderListChips();
            renderListSub();
            renderListTable();
            listEls.chips.querySelector('[aria-pressed="true"]')?.focus();
        }
    });

    // ------------------------------------------------------------------ Excel

    let sheetLoader = null;

    function loadSheetJs() {
        sheetLoader = sheetLoader || (window.XLSX ? Promise.resolve(window.XLSX) : new Promise((resolve, reject) => {
            const script = document.createElement("script");
            script.src = config.sheetUrl;
            script.onload = () => resolve(window.XLSX);
            script.onerror = () => {
                sheetLoader = null;
                reject(new Error("SheetJS"));
            };
            document.head.appendChild(script);
        }));
        return sheetLoader;
    }

    listEls.export.addEventListener("click", async () => {
        if (!list) {
            return;
        }

        listEls.export.disabled = true;
        try {
            const XLSX = await loadSheetJs();
            const columns = listColumns();
            // In the order shown; the raw value where a cell shows a formatted one.
            const rows = listTable ? listTable.getData("active") : listRows();
            const sheet = XLSX.utils.aoa_to_sheet(
                [columns.map((column) => column.title)].concat(rows.map((row) => columns.map((column) => (column.raw ? column.raw(row) : row[column.key]) ?? ""))),
                { cellDates: true, dateNF: fmt?.datePattern || "dd/MM/yyyy" });
            sheet["!cols"] = columns.map((column) => ({ wch: column.key === "summary" ? 60 : column.key === "group" ? 30 : 16 }));
            const book = XLSX.utils.book_new();
            XLSX.utils.book_append_sheet(book, sheet, text["Export.Sheet"].slice(0, 31));
            XLSX.writeFile(book, `${text["Export.Sheet"].toLowerCase().replace(/\s+/g, "-")}-${picker.state().periodValue}.xlsx`);
        } catch {
            window.Toolbox?.notify(text["Export.Failed"], "error");
        } finally {
            listEls.export.disabled = false;
        }
    });

    // ------------------------------------------------------------------ wiring

    const picker = jira.periodPicker(els.form.querySelector("[data-jira-period]"), { onChange: () => load() });

    // Enter in a picker box submits the form; the picker already read the new period.
    els.form.addEventListener("submit", (event) => event.preventDefault());

    root.addEventListener("click", (event) => {
        const about = event.target.closest("[data-jd-help]");
        if (about) {
            const body = document.getElementById(about.getAttribute("aria-controls"));
            const open = about.getAttribute("aria-expanded") !== "true";
            about.setAttribute("aria-expanded", String(open));
            body.hidden = !open;
            return;
        }

        const scope = event.target.closest("[data-jd-pick-scope]");
        if (scope) {
            if (scope.dataset.jdPickScope !== data.scope) {
                pickedScope = scope.dataset.jdPickScope;
                load();
            }

            return;
        }

        const button = event.target.closest("[data-jd-sync]");
        if (button) {
            sync(button.dataset.jdSync === "full");
            return;
        }

        const target = event.target.closest("[data-metric]");
        if (target) {
            openList({ metric: target.dataset.metric, value: target.dataset.value, group: target.dataset.group, title: target.dataset.title });
        }
    });

    render();
})(window, document);
