(() => {
    if (!window.Squire || !window.DOMPurify?.isSupported) return;

    const inlineFormats = {
        bold: { tag: 'B', apply: 'bold', remove: 'removeBold' },
        italic: { tag: 'I', apply: 'italic', remove: 'removeItalic' },
        underline: { tag: 'U', apply: 'underline', remove: 'removeUnderline' }
    };

    function sanitizeForEditor(html) {
        const fragment = window.DOMPurify.sanitize(html, {
            RETURN_DOM_FRAGMENT: true,
            ALLOWED_TAGS: ['p', 'div', 'br', 'b', 'strong', 'i', 'em', 'u', 'ol', 'ul', 'li', 'a', 'code', 'span'],
            ALLOWED_ATTR: ['href', 'data-mention-id'],
            ADD_URI_SAFE_ATTR: ['data-mention-id'],
            ALLOW_DATA_ATTR: false,
            ALLOW_ARIA_ATTR: false,
            ALLOWED_URI_REGEXP: /^https?:\/\//i
        });
        for (const mention of fragment.querySelectorAll('span[data-mention-id]')) {
            mention.setAttribute('contenteditable', 'false');
        }
        return fragment;
    }

    function enhance(form) {
        const textarea = form.elements.content;
        const surface = form.querySelector('.discussion-editor');
        const richControl = form.querySelector('[data-discussion-rich]');
        const validation = form.querySelector('[data-discussion-validation]');
        const optionsList = form.querySelector('[data-mention-options]');
        const status = form.querySelector('[data-mention-status]');
        const label = form.querySelector('label[for="' + textarea.id + '"]');
        const linkControls = form.querySelector('[data-discussion-link-controls]');
        const linkInput = linkControls.querySelector('input');

        let editor;
        try {
            editor = new window.Squire(surface, { blockTag: 'P', sanitizeToDOMFragment: sanitizeForEditor });
            editor.setHTML(surface.dataset.editorHtml || '');
        } catch {
            return;
        }

        // The textarea is still the submitted field and remains usable without the editor.
        textarea.required = false;
        textarea.removeAttribute('maxlength');
        textarea.hidden = true;
        richControl.hidden = false;
        label.addEventListener('click', event => {
            event.preventDefault();
            editor.focus();
        });

        let choices = [];
        let selected = -1;
        let request;
        let searchTimer;
        let linkSelection;

        function showError(message) {
            validation.textContent = message;
            validation.hidden = !message;
            if (message) surface.setAttribute('aria-invalid', 'true');
            else surface.removeAttribute('aria-invalid');
        }

        function clearMentions() {
            clearTimeout(searchTimer);
            request?.abort();
            choices = [];
            selected = -1;
            optionsList.replaceChildren();
            optionsList.hidden = true;
            surface.removeAttribute('aria-activedescendant');
            status.textContent = '';
        }

        function mentionAtCaret() {
            const range = editor.getSelection();
            if (!range?.collapsed || range.startContainer.nodeType !== Node.TEXT_NODE) return null;
            const node = range.startContainer;
            if (!surface.contains(node) || node.parentElement.closest('[data-mention-id]')) return null;
            const end = range.startOffset;
            const match = node.textContent.slice(0, end)
                .match(/(?:^|[\s(])@([\p{L}\p{M}\p{N}_ .'’\-]{0,50})$/u);
            if (!match) return null;
            return { node, start: end - match[1].length - 1, end, query: match[1].trim() };
        }

        function selectMention(index) {
            selected = index;
            for (const [optionIndex, option] of Array.from(optionsList.children).entries()) {
                option.setAttribute('aria-selected', String(optionIndex === selected));
            }
            const option = optionsList.children[selected];
            surface.setAttribute('aria-activedescendant', option.id);
            option.scrollIntoView({ block: 'nearest' });
        }

        function insertMention(index) {
            const member = choices[index];
            const target = mentionAtCaret();
            if (!member || !target) return;
            const range = document.createRange();
            range.setStart(target.node, target.start);
            range.setEnd(target.node, target.end);
            const mention = document.createElement('span');
            mention.dataset.mentionId = member.id;
            mention.textContent = '@' + member.name;
            clearMentions();
            editor.setSelection(range);
            editor.insertHTML(mention.outerHTML + '&nbsp;');
            editor.focus();
        }

        async function loadMentions(target) {
            const search = new AbortController();
            request = search;
            const url = new URL(form.dataset.mentionUrl, window.location.href);
            url.searchParams.set('query', target.query);
            status.textContent = 'Looking up workspace members';

            try {
                const response = await fetch(url, {
                    headers: { Accept: 'application/json' },
                    signal: search.signal
                });
                if (!response.ok) throw new Error('Mention lookup failed.');
                const members = await response.json();
                if (search.signal.aborted || document.activeElement !== surface) return;
                const current = mentionAtCaret();
                if (current?.node !== target.node || current.end !== target.end || current.query !== target.query) return;
                choices = members;
                optionsList.hidden = choices.length === 0;
                status.textContent = choices.length
                    ? 'Workspace members available. Use arrow keys and Enter to choose.'
                    : 'No matching workspace members';
                for (const [index, member] of choices.entries()) {
                    const option = document.createElement('li');
                    option.id = optionsList.id + '-' + index;
                    option.textContent = member.name;
                    option.setAttribute('role', 'option');
                    option.addEventListener('pointerdown', event => event.preventDefault());
                    option.addEventListener('click', () => insertMention(index));
                    optionsList.appendChild(option);
                }
                if (choices.length > 0) selectMention(0);
            } catch (error) {
                if (error.name !== 'AbortError') status.textContent = 'Workspace members could not be loaded.';
            }
        }

        function handleInput(event) {
            showError('');
            clearMentions();
            if (event.isComposing) return;
            const target = mentionAtCaret();
            if (target && form.dataset.mentionUrl) {
                searchTimer = setTimeout(() => loadMentions(target), 180);
            }
        }

        surface.addEventListener('input', handleInput);
        surface.addEventListener('compositionend', handleInput);
        surface.addEventListener('focusout', clearMentions);
        surface.addEventListener('click', clearMentions);
        surface.addEventListener('drop', event => event.preventDefault());
        surface.addEventListener('keydown', event => {
            if (event.key === 'Escape') {
                clearMentions();
                return;
            }
            if (choices.length === 0) return;
            if (event.key === 'ArrowLeft' || event.key === 'ArrowRight' || event.key === 'Tab') {
                clearMentions();
                return;
            }
            if (event.key === 'ArrowDown' || event.key === 'ArrowUp' || event.key === 'Enter') {
                event.preventDefault();
                event.stopImmediatePropagation();
                if (event.key === 'Enter') insertMention(selected);
                else selectMention((selected + choices.length + (event.key === 'ArrowDown' ? 1 : -1)) % choices.length);
            }
        }, true);

        function closeLinkControls() {
            linkControls.hidden = true;
            linkInput.setCustomValidity('');
            linkInput.disabled = true;
            editor.focus();
            if (linkSelection) editor.setSelection(linkSelection);
        }

        function applyLink() {
            const value = linkInput.value.trim();
            let url;
            try {
                url = new URL(value);
                if (!['https:', 'http:'].includes(url.protocol)) throw new Error();
            } catch {
                linkInput.setCustomValidity('Enter a full URL starting with https:// or http://.');
                linkInput.reportValidity();
                return;
            }
            closeLinkControls();
            editor.makeLink(url.href);
        }

        linkInput.addEventListener('input', () => linkInput.setCustomValidity(''));
        linkInput.addEventListener('keydown', event => {
            if (event.key === 'Enter') {
                event.preventDefault();
                applyLink();
            }
            if (event.key === 'Escape') {
                event.preventDefault();
                closeLinkControls();
            }
        });
        linkControls.querySelector('[data-apply-link]').addEventListener('click', applyLink);
        linkControls.querySelector('[data-cancel-link]').addEventListener('click', closeLinkControls);

        const toolbar = form.querySelector('.discussion-toolbar');
        const buttons = toolbar.querySelectorAll('[data-format]');
        function formatIsActive(format) {
            const inline = inlineFormats[format];
            return editor.hasFormat(inline ? inline.tag : format.toUpperCase());
        }

        editor.addEventListener('pathChange', () => {
            for (const button of buttons) {
                if (button.hasAttribute('aria-pressed')) {
                    button.setAttribute('aria-pressed', String(formatIsActive(button.dataset.format)));
                }
            }
        });

        for (const button of buttons) {
            button.addEventListener('mousedown', event => event.preventDefault());
            button.addEventListener('click', () => {
                const format = button.dataset.format;
                const inline = inlineFormats[format];
                clearMentions();
                if (inline) {
                    editor[formatIsActive(format) ? inline.remove : inline.apply]();
                } else if (format === 'ul' || format === 'ol') {
                    if (formatIsActive(format)) editor.removeList();
                    else if (format === 'ul') editor.makeUnorderedList();
                    else editor.makeOrderedList();
                } else if (format === 'code') {
                    if (formatIsActive(format)) editor.changeFormat(null, { tag: 'CODE' });
                    else editor.changeFormat({ tag: 'CODE' });
                } else {
                    linkSelection = editor.getSelection()?.cloneRange();
                    linkControls.hidden = false;
                    linkInput.disabled = false;
                    linkInput.value = '';
                    linkInput.setCustomValidity('');
                    linkInput.focus();
                }
            });
        }

        form.addEventListener('submit', event => {
            const html = editor.getHTML();
            const text = surface.textContent.replace(/[\u200B\uFEFF]/g, '').trim();
            const tooLong = text.length > 4000 || html.length > 20000;
            if (!text || tooLong) {
                event.preventDefault();
                showError(tooLong ? 'Shorten this message or remove some formatting.' : 'Enter a message.');
                editor.focus();
                return;
            }
            textarea.value = html;
            form.elements.isRichText.value = 'true';
        });
    }

    for (const form of document.querySelectorAll('[data-discussion-composer]')) {
        const panel = form.closest('details');
        if (!panel || panel.open) enhance(form);
        else {
            function activate() {
                if (!panel.open) return;
                panel.removeEventListener('toggle', activate);
                enhance(form);
            }
            panel.addEventListener('toggle', activate);
        }
    }
})();
