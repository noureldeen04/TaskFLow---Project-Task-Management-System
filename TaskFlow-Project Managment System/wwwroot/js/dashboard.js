(() => {
    const dashboard = document.querySelector("[data-dashboard]");
    if (!dashboard) return;

    const widgets = Array.from(dashboard.querySelectorAll("[data-widget]"));
    const toggles = Array.from(dashboard.querySelectorAll("[data-widget-toggle]"));
    const preferencesKey = dashboard.dataset.preferencesKey;
    const charts = new Map();
    const chartOptions = {
        responsive: true,
        maintainAspectRatio: false,
        animation: false,
        plugins: { legend: { display: false } }
    };

    function readPreferences() {
        try {
            const saved = JSON.parse(localStorage.getItem(preferencesKey));
            return new Set(Array.isArray(saved) ? saved : []);
        } catch {
            return new Set();
        }
    }

    function savePreferences(hiddenWidgets) {
        try {
            if (hiddenWidgets.size) localStorage.setItem(preferencesKey, JSON.stringify([...hiddenWidgets]));
            else localStorage.removeItem(preferencesKey);
            return true;
        } catch {
            return false;
        }
    }

    function background(element) {
        return getComputedStyle(element).backgroundColor;
    }

    function statusChart(widget) {
        const rows = Array.from(widget.querySelectorAll("[data-status-row]"));
        const surface = getComputedStyle(widget).getPropertyValue("--tf-surface").trim();

        return {
            type: "doughnut",
            data: {
                labels: rows.map(row => row.dataset.label),
                datasets: [{
                    data: rows.map(row => Number(row.dataset.count)),
                    backgroundColor: rows.map(row => background(row.querySelector(".dashboard-swatch"))),
                    borderColor: surface,
                    borderWidth: 2
                }]
            },
            options: { ...chartOptions, cutout: "73%" }
        };
    }

    function workloadChart(widget) {
        const limit = 10;
        const rows = Array.from(widget.querySelectorAll("[data-workload-row]"));
        const chartRows = rows.slice(0, limit);
        const style = getComputedStyle(widget);
        const text = style.getPropertyValue("--tf-text-muted").trim();
        const border = style.getPropertyValue("--tf-border").trim();
        widget.querySelector("[data-workload-limit]").hidden = rows.length <= limit;

        return {
            type: "bar",
            data: {
                labels: chartRows.map(row => row.dataset.label),
                datasets: [
                    {
                        label: "Open",
                        data: chartRows.map(row => Number(row.dataset.open)),
                        backgroundColor: background(widget.querySelector('[data-assignment="open"]'))
                    },
                    {
                        label: "Completed",
                        data: chartRows.map(row => Number(row.dataset.completed)),
                        backgroundColor: background(widget.querySelector('[data-assignment="completed"]'))
                    }
                ]
            },
            options: {
                ...chartOptions,
                indexAxis: "y",
                interaction: { mode: "index", axis: "y", intersect: false },
                scales: {
                    x: { stacked: true, beginAtZero: true, ticks: { color: text, precision: 0 }, grid: { color: border } },
                    y: {
                        stacked: true,
                        grid: { display: false },
                        ticks: {
                            autoSkip: false,
                            color: text,
                            callback(value) {
                                const label = this.getLabelForValue(value);
                                return label.length > 18 ? `${label.slice(0, 17)}…` : label;
                            }
                        }
                    }
                }
            }
        };
    }

    function destroyChart(widget) {
        charts.get(widget)?.destroy();
        charts.delete(widget);
    }

    function renderChart(widget) {
        const canvas = widget.querySelector("canvas");
        if (!canvas || widget.hidden || charts.has(widget)) return;

        const container = widget.querySelector("[data-chart-container]");
        const error = widget.querySelector("[data-chart-error]");
        try {
            if (typeof window.Chart !== "function" || !canvas.getContext("2d")) {
                container.hidden = true;
                error.hidden = false;
                return;
            }

            container.hidden = false;
            const config = canvas.hasAttribute("data-status-chart") ? statusChart(widget) : workloadChart(widget);
            charts.set(widget, new window.Chart(canvas, config));
            error.hidden = true;
        } catch (exception) {
            window.Chart?.getChart?.(canvas)?.destroy();
            container.hidden = true;
            error.hidden = false;
            console.warn("TaskFlow could not display a dashboard chart.", exception);
        }
    }

    const hiddenWidgets = readPreferences();
    function applyPreferences() {
        for (const toggle of toggles) toggle.checked = !hiddenWidgets.has(toggle.dataset.widgetToggle);

        for (const widget of widgets) {
            widget.hidden = hiddenWidgets.has(widget.id);
            if (widget.hidden) destroyChart(widget);
            else renderChart(widget);
        }

        dashboard.querySelector("[data-all-widgets-hidden]").hidden = widgets.some(widget => !widget.hidden);
    }

    const settings = dashboard.querySelector("[data-widget-settings]");
    const settingsStatus = dashboard.querySelector("[data-settings-status]");
    settings.addEventListener("change", event => {
        const toggle = event.target;
        if (!toggle.matches("[data-widget-toggle]")) return;

        if (toggle.checked) hiddenWidgets.delete(toggle.dataset.widgetToggle);
        else hiddenWidgets.add(toggle.dataset.widgetToggle);
        applyPreferences();
        settingsStatus.textContent = savePreferences(hiddenWidgets)
            ? "Widget preferences saved." : "Widget preferences apply to this page only.";
    });
    dashboard.querySelector("[data-reset-widgets]").addEventListener("click", () => {
        hiddenWidgets.clear();
        applyPreferences();
        settingsStatus.textContent = savePreferences(hiddenWidgets)
            ? "Default widgets restored." : "Default widgets restored for this page.";
    });

    applyPreferences();
    if (charts.has(dashboard.querySelector("#team-workload"))) {
        dashboard.querySelector("[data-workload-details]").open = false;
    }
    settings.hidden = false;

    new MutationObserver(() => {
        for (const widget of widgets) destroyChart(widget);
        for (const widget of widgets) renderChart(widget);
    }).observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });

    window.addEventListener("pagehide", () => {
        for (const widget of widgets) destroyChart(widget);
    });
    window.addEventListener("pageshow", event => {
        // A restored page may have been rendered before the selected workspace changed.
        if (event.persisted) window.location.reload();
    });
})();
