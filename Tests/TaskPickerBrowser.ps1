param([string]$Chrome = "$env:ProgramFiles/Google/Chrome/Application/chrome.exe")
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot '../TaskFlow-Project Managment System'
$template = [regex]::Match((Get-Content "$app/Views/Task/Form.cshtml" -Raw), '(?s)<template id="task-picker-template">.*?</template>').Value
$picker = Get-Content "$app/wwwroot/js/task-picker.js" -Raw
$css = (Get-Content "$app/wwwroot/css/design-tokens.css" -Raw) + (Get-Content "$app/wwwroot/css/task-picker.css" -Raw)
$fixture = @'
<form><label for="members">Assignees</label><select multiple id="members" name="AssigneeIds" data-task-picker="members">
<option value="11" selected>Sam Lee</option><option value="12">Ann Fox</option></select>
<label for="labels">Labels</label><select multiple id="labels" name="LabelIds" data-task-picker="labels">
<option value="1" selected data-color="#000022">Review</option><option value="2" data-color="#ffffdd">Ready</option>
<option value="3" data-color="invalid">Legacy</option></select></form><button id="outside">Outside</button>
'@
$checks = @'
try {
    function assert(ok, message) { if (!ok) throw new Error(message); }
    const form = document.querySelector('form');
    function values(name) { return new FormData(form).getAll(name).join(','); }
    for (const root of document.querySelectorAll('.task-picker')) {
        const member = root.previousElementSibling.id === 'members';
        const field = member ? 'AssigneeIds' : 'LabelIds';
        const opener = root.querySelector('.task-picker-open');
        const panel = root.querySelector('.task-picker-panel');
        const search = panel.querySelector('input');
        const rows = [...panel.querySelectorAll('label')];
        assert(root.querySelector('.task-picker-remove'), 'Missing initial selection');
        if (member) assert(root.querySelector('.task-picker-avatar').textContent === 'SL', 'Initials');
        else {
            const colors = rows.map(row => getComputedStyle(row.querySelector('span')));
            assert(colors[0].color === 'rgb(255, 255, 255)' && colors[1].color === 'rgb(0, 0, 0)', 'Label contrast');
            assert(colors[2].backgroundColor === 'rgb(100, 116, 139)', 'Label fallback');
        }
        opener.click();
        assert(document.activeElement === search, 'Search focus');
        search.value = 'no match'; search.dispatchEvent(new Event('input'));
        assert(rows.every(row => row.hidden) && panel.textContent.includes('No matching'), 'Empty search');
        search.value = member ? 'fox' : 'ready'; search.dispatchEvent(new Event('input'));
        search.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
        assert(document.activeElement === rows[1].firstChild, 'Keyboard navigation');
        document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
        assert(values(field) === (member ? '11,12' : '1,2'), 'Multiple submitted values');
        document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
        assert(panel.hidden && document.activeElement === opener, 'Escape and focus');
        root.querySelector('.task-picker-remove').click();
        assert(values(field) === (member ? '12' : '2'), 'Removal');
        opener.click();
        document.querySelector('#outside').dispatchEvent(new Event('pointerdown', { bubbles: true }));
        assert(panel.hidden, 'Outside dismissal');
        for (const theme of ['light','dark']) {
            document.documentElement.dataset.theme = theme;
            const expected = theme === 'dark' ? 'rgb(28, 28, 31)' : 'rgb(255, 255, 255)';
            assert(getComputedStyle(panel).backgroundColor === expected, 'Theme surface');
        }
    }
    document.title = 'Picker tests passed';
} catch (error) { document.title = 'Failure - ' + error.message; }
'@
$temp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("taskflow-picker-" + [guid]::NewGuid()))
try {
    $file = Join-Path $temp.FullName 'picker.html'
    [IO.File]::WriteAllText($file, "<!doctype html><meta charset='utf-8'><style>$css</style>$fixture$template<script>$picker</script><script>$checks</script>")
    $result = & $Chrome --headless --disable-gpu --disable-background-networking --no-first-run "--user-data-dir=$($temp.FullName)/profile" --window-size=390,844 --dump-dom ([uri]::new($file).AbsoluteUri) 2>$null | Out-String
    if ($result -notmatch '<title>Picker tests passed</title>') { throw ("Picker checks failed. " + [regex]::Match($result, '<title>[^<]*').Value) }
    'Picker tests passed'
} finally {
    $resolved = Get-Item -LiteralPath $temp.FullName
    if ($resolved.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and $resolved.Name -match '^taskflow-picker-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $resolved.FullName -Recurse -Force
    }
}
