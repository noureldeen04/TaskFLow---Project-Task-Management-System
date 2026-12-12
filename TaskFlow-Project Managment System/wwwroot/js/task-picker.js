(() => {
    const template = document.getElementById('task-picker-template');

    function labelInk(color) {
        const [r, g, b] = [1, 3, 5].map(start => {
            const channel = parseInt(color.slice(start, start + 2), 16) / 255;
            return channel <= .04045 ? channel / 12.92 : ((channel + .055) / 1.055) ** 2.4;
        });
        return .2126 * r + .7152 * g + .0722 * b > .1791288 ? '#000' : '#fff';
    }

    function enhance(select) {
        const members = select.dataset.taskPicker === 'members';
        const picker = template.content.firstElementChild.cloneNode(true);
        const opener = picker.querySelector('.task-picker-open');
        const panel = picker.querySelector('.task-picker-panel');
        const search = panel.querySelector('input');
        const choices = panel.querySelector('.task-picker-options');
        const selected = picker.querySelector('.task-picker-selected');
        const status = panel.querySelector('[role=status]');
        const caption = select.labels[0];
        const noun = members ? 'members' : 'labels';
        const entries = [];
        opener.id = select.id + '-open';
        panel.id = select.id + '-panel';
        opener.setAttribute('aria-controls', panel.id);
        search.placeholder = 'Search ' + noun;
        search.setAttribute('aria-label', search.placeholder);
        choices.setAttribute('role', 'group');
        choices.setAttribute('aria-label', caption.textContent.trim());

        function chip(option) {
            const pill = document.createElement('span');
            pill.className = 'task-picker-chip';
            if (members) {
                const avatar = document.createElement('span');
                avatar.className = 'task-picker-avatar';
                avatar.setAttribute('aria-hidden', 'true');
                const words = option.text.trim().split(/\s+/);
                avatar.textContent = [words[0], ...(words.length > 1 ? [words.at(-1)] : [])]
                    .map(word => Array.from(word)[0]).join('').toLocaleUpperCase();
                pill.append(avatar);
            } else {
                const color = /^#[\da-f]{6}$/i.test(option.dataset.color) ? option.dataset.color : '#64748b';
                pill.style.backgroundColor = color;
                pill.style.color = labelInk(color);
            }
            pill.append(document.createTextNode(option.text));
            return pill;
        }

        function refresh() {
            selected.replaceChildren();
            for (const { option, check } of entries) {
                check.checked = option.selected;
                if (!option.selected) continue;
                const remove = document.createElement('button');
                remove.type = 'button';
                remove.className = 'task-picker-remove';
                remove.setAttribute('aria-label', 'Remove ' + option.text);
                const pill = chip(option);
                pill.append(' ×');
                remove.append(pill);
                remove.addEventListener('click', () => {
                    option.selected = false;
                    select.dispatchEvent(new Event('change', { bubbles: true }));
                    opener.focus();
                });
                selected.append(remove);
            }
            opener.firstElementChild.textContent = (selected.childElementCount ? 'Change ' : 'Select ') + noun;
        }

        function filter() {
            const term = search.value.trim().toLocaleLowerCase();
            for (const { row, option } of entries) row.hidden = !option.text.toLocaleLowerCase().includes(term);
            status.textContent = entries.some(entry => !entry.row.hidden) ? '' :
                (term ? 'No matching ' + noun + '.' : 'No ' + noun + ' available.');
        }

        function close() {
            panel.hidden = true;
            opener.setAttribute('aria-expanded', 'false');
        }

        function open() {
            panel.hidden = false;
            opener.setAttribute('aria-expanded', 'true');
            search.value = '';
            filter();
            search.focus();
        }

        for (const option of select.options) {
            const row = document.createElement('label');
            const check = document.createElement('input');
            check.type = 'checkbox';
            row.append(check, chip(option));
            choices.append(row);
            entries.push({ option, row, check });
            check.addEventListener('change', () => {
                option.selected = check.checked;
                select.dispatchEvent(new Event('change', { bubbles: true }));
            });
        }

        search.addEventListener('input', filter);
        opener.addEventListener('click', () => panel.hidden ? open() : close());
        picker.addEventListener('keydown', event => {
            if (event.key === 'Escape' && !panel.hidden) {
                event.preventDefault();
                close();
                opener.focus();
            } else if (['ArrowDown', 'ArrowUp'].includes(event.key)) {
                event.preventDefault();
                if (panel.hidden) open();
                const visible = entries.filter(entry => !entry.row.hidden).map(entry => entry.check);
                const index = visible.indexOf(document.activeElement);
                const next = event.key === 'ArrowDown' ? index + 1 : (index <= 0 ? visible.length - 1 : index - 1);
                visible[next % visible.length]?.focus();
            } else if (event.key === 'Enter' && panel.contains(event.target)) {
                event.preventDefault();
                if (event.target.type === 'checkbox') event.target.click();
            }
        });
        document.addEventListener('pointerdown', event => {
            if (!picker.contains(event.target)) close();
        });
        picker.addEventListener('focusout', event => {
            if (!picker.contains(event.relatedTarget)) close();
        });
        select.addEventListener('change', refresh);
        select.form.addEventListener('reset', () => requestAnimationFrame(refresh));
        window.addEventListener('pageshow', refresh);
        refresh();
        select.after(picker);
        caption.htmlFor = opener.id;
        select.hidden = true;
    }

    document.querySelectorAll('select[data-task-picker]').forEach(enhance);
})();
