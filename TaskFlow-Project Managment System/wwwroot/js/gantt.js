(() => {
    const chart = document.getElementById('gantt-chart');
    if (!chart) return;

    const feedback = document.getElementById('gantt-feedback');
    const controls = document.getElementById('gantt-controls');
    const scale = document.getElementById('gantt-scale');
    const stylesheet = document.getElementById('gantt-library-styles');
    const svgNamespace = 'http://www.w3.org/2000/svg';
    const dayLength = 86_400_000;
    const deadlines = new Map(Array.from(document.querySelectorAll('#timeline-tasks tr[data-deadline]:not([data-deadline=""])'), row => {
        const day = row.dataset.deadline;
        return [`task-${row.dataset.taskId}`, {
            link: row.querySelector('th a'),
            day: new Date(`${day}T12:00:00`),
            calendarDay: Date.parse(`${day}T00:00:00Z`) / dayLength
        }];
    }));

    function showFallback(message) {
        controls.hidden = true;
        chart.hidden = true;
        feedback.textContent = message;
        feedback.hidden = false;
    }

    // Use calendar days for chart positions even when local elapsed hours change at DST.
    function calendarDay(date) {
        const utc = new Date(0);
        utc.setUTCFullYear(date.getFullYear(), date.getMonth(), date.getDate());
        return utc.getTime() / dayLength;
    }

    function renderDeadlines() {
        // Frappe provides the date grid and row geometry. The task rows supply point markers at the recorded due dates.
        const gridDays = this.dates.map(calendarDay);
        const columnWidth = this.config.column_width;
        let column = 0;

        for (const wrapper of chart.querySelectorAll('.bar-wrapper')) {
            const deadline = deadlines.get(wrapper.dataset.id);
            const bar = wrapper.querySelector('.bar-group .bar');
            while (column + 1 < gridDays.length - 1 && gridDays[column + 1] <= deadline.calendarDay) column += 1;
            const fraction = (deadline.calendarDay - gridDays[column] + 0.5) /
                (gridDays[column + 1] - gridDays[column]);
            const x = (column + fraction) * columnWidth;
            const y = Number(bar.getAttribute('y')) + Number(bar.getAttribute('height')) / 2;

            const link = document.createElementNS(svgNamespace, 'a');
            const name = deadline.link.textContent.trim();
            const due = deadline.link.closest('tr').querySelector('time').textContent;
            link.setAttribute('class', 'deadline-link');
            link.setAttribute('href', deadline.link.href);
            link.setAttribute('aria-label', `${name}, due ${due}`);

            const title = document.createElementNS(svgNamespace, 'title');
            title.textContent = `${name} · ${due}`;

            const dot = document.createElementNS(svgNamespace, 'circle');
            dot.setAttribute('class', 'deadline-dot');
            dot.setAttribute('cx', x);
            dot.setAttribute('cy', y);
            dot.setAttribute('r', 5);

            const label = document.createElementNS(svgNamespace, 'text');
            label.setAttribute('class', 'deadline-label');
            label.setAttribute('x', x + 12);
            label.setAttribute('y', y);
            label.textContent = name.length > 42 ? `${name.slice(0, 42)}…` : name;

            link.append(title, dot, label);
            wrapper.append(link);
        }
    }

    if (!deadlines.size || typeof window.Gantt !== 'function' || !stylesheet?.sheet) {
        showFallback('The deadline chart could not load. All task deadlines are listed below.');
        return;
    }

    // Keep the number of rendered date columns bounded for projects with extreme date ranges.
    const plotDates = Array.from(deadlines.values());
    const range = plotDates[plotDates.length - 1].calendarDay - plotDates[0].calendarDay;
    const daysPerColumn = { Day: 1, Week: 7, Month: 28 };
    for (const option of scale.options) {
        option.disabled = range / daysPerColumn[option.value] > 730;
    }
    if (scale.options[scale.selectedIndex].disabled) scale.value = 'Month';
    if (scale.options[scale.selectedIndex].disabled) {
        showFallback('These deadlines span too many years for the chart. All task deadlines are listed below.');
        return;
    }

    feedback.textContent = 'Loading the deadline timeline…';
    chart.hidden = false;
    try {
        // Both library coordinates use the same deadline. No planned task interval is stored or displayed.
        const gantt = new window.Gantt(chart, Array.from(deadlines, ([id, { day }]) => ({
            id,
            name: '',
            start: day,
            end: day
        })), {
            readonly: true,
            popup: false,
            view_mode: scale.value,
            today_button: false,
            scroll_to: 'start',
            infinite_padding: false,
            container_height: Math.min(420, 86 + deadlines.size * 36),
            bar_height: 24,
            padding: 12,
            upper_header_height: 26,
            lower_header_height: 30,
            on_view_change: renderDeadlines
        });

        const scrollArea = chart.querySelector('.gantt-container');
        scrollArea.tabIndex = 0;
        scrollArea.setAttribute('aria-label', 'Scroll deadline chart');
        controls.hidden = false;
        feedback.hidden = true;
        scale.addEventListener('change', () => {
            try {
                gantt.change_view_mode(scale.value);
            } catch {
                showFallback('The deadline chart could not change scale. All task deadlines are listed below.');
            }
        });
    } catch {
        showFallback('The deadline chart could not initialize. All task deadlines are listed below.');
    }
})();
