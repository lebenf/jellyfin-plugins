// Dashboard page: review the proposed groups, merge or ignore them, undo past merges.
const api = window.ApiClient;
let strings = {};
let language = 'en';

function t(key, values = {}) {
    let template = strings[key];
    if (typeof values.count === 'number') {
        const form = new Intl.PluralRules(language).select(values.count);
        template = strings[`${key}.${form}`] || strings[`${key}.other`] || template;
    }
    return (template || key).replace(/\{(\w+)\}/g, (all, name) => (
        values[name] === undefined ? all : values[name].toLocaleString(language)
    ));
}

function element(tag, properties = {}, ...children) {
    const node = Object.assign(document.createElement(tag), properties);
    node.append(...children);
    return node;
}

function post(path, body = {}) {
    return api.ajax({
        type: 'POST',
        url: api.getUrl('VersionGrouper/' + path),
        data: JSON.stringify(body),
        contentType: 'application/json'
    });
}

function describeTitle(item) {
    if (item.Episode != null) {
        const pad = number => String(number).padStart(2, '0');
        return `${item.Title} S${pad(item.Season)}E${pad(item.Episode)}`;
    }
    return item.Year ? `${item.Title} (${item.Year})` : item.Title;
}

export default function (view) {
    const content = view.querySelector('.vg-content');
    // Sections stay open or closed when the page is redrawn after an action.
    const open = { review: true };

    function button(label, action, primary) {
        const node = element('button', {
            type: 'button',
            className: 'raised emby-button' + (primary ? ' button-submit' : ''),
            textContent: label
        });
        node.addEventListener('click', () => run(action));
        return node;
    }

    async function run(action) {
        content.querySelectorAll('button, input').forEach(control => { control.disabled = true; });
        let message = '';
        try {
            message = await action() || '';
        } catch (error) {
            console.error('[VersionGrouper]', error);
            message = t(error.status === 409 ? 'error.changed' : 'error.failed');
        }
        await refresh(message);
    }

    function fileDetails(file) {
        return [
            file.Height && `${file.Height}p`,
            file.Minutes != null && t('file.minutes', { count: file.Minutes }),
            ...file.Warnings.map(w => t('warning.' + w))
        ].filter(Boolean).join(' · ');
    }

    function groupCard(group, ignored) {
        const boxes = group.Files.map(file => element('input', {
            type: 'checkbox',
            value: file.Id,
            // Files that look out of place start unselected.
            checked: !file.Warnings.length
        }));
        const files = element('ul', { className: 'vg-files' }, ...group.Files.map((file, i) => {
            const text = element('span', {},
                element('span', { textContent: file.Path }),
                element('br'),
                element('span', { className: 'vg-details', textContent: fileDetails(file) }));
            return element('li', {}, ignored ? text : element('label', {}, boxes[i], text));
        }));
        const card = element('div', { className: 'vg-group' }, element('h3', { textContent: describeTitle(group) }));
        for (const warning of group.Warnings) {
            card.append(element('p', { className: 'vg-warning', textContent: t('warning.' + warning) }));
        }
        card.append(files);
        if (ignored) {
            card.append(button(t('action.restore'), () => post('Ignore', { Key: group.Key, Ignored: false })));
            return card;
        }
        const merge = button(t('action.merge'), async () => {
            await post('Merge', { Key: group.Key, Ids: boxes.filter(b => b.checked).map(b => b.value) });
            return t('status.merged', { title: describeTitle(group) });
        }, true);
        const update = () => { merge.disabled = boxes.filter(b => b.checked).length < 2; };
        boxes.forEach(box => box.addEventListener('change', update));
        update();
        card.append(merge, button(t('action.ignore'), () => post('Ignore', { Key: group.Key, Ignored: true })));
        return card;
    }

    function mergeCard(merge) {
        const date = new Date(merge.Date).toLocaleString(language);
        return element('div', { className: 'vg-group' },
            element('h3', { textContent: describeTitle(merge) }),
            element('p', {
                className: 'vg-details',
                textContent: t(merge.Automatic ? 'merged.automatic' : 'merged.manual', { date })
            }),
            element('ul', { className: 'vg-files' }, ...merge.Paths.map(path => element('li', { textContent: path }))),
            button(t('action.undo'), async () => {
                await post('Undo/' + merge.Id);
                return t('status.undone', { title: describeTitle(merge) });
            }));
    }

    function section(name, items, card, ...intro) {
        const details = element('details', { className: 'vg-' + name, open: Boolean(open[name]) },
            element('summary', { textContent: t('section.' + name, { count: items.length }) }),
            ...intro,
            ...(items.length ? items.map(card) : [ element('p', { textContent: t('section.empty') }) ]));
        details.addEventListener('toggle', () => { open[name] = details.open; });
        return details;
    }

    async function refresh(message) {
        const overview = await api.getJSON(api.getUrl('VersionGrouper'));
        const safe = overview.Groups.filter(g => !g.Warnings.length);
        const review = overview.Groups.filter(g => g.Warnings.length);

        const auto = element('input', { type: 'checkbox', checked: overview.AutoMerge });
        auto.addEventListener('change', () => {
            const enabled = auto.checked;
            run(() => post('Settings', { AutoMerge: enabled }));
        });
        const status = element('p', { className: 'vg-status', textContent: message || '' });
        status.setAttribute('role', 'status');

        content.replaceChildren(
            element('h1', { textContent: 'Version Grouper' }),
            element('p', { textContent: t('page.intro') }),
            element('label', {}, auto, ' ', t('settings.auto')),
            status,
            section('safe', safe, g => groupCard(g, false),
                ...(safe.length ? [ element('p', {}, button(t('action.mergeSafe', { count: safe.length }), async () => {
                    const count = await api.ajax({
                        type: 'POST',
                        url: api.getUrl('VersionGrouper/MergeSafe'),
                        dataType: 'json'
                    });
                    return t('status.mergedSafe', { count });
                }, true)) ] : [])),
            section('review', review, g => groupCard(g, false)),
            section('merged', overview.Merges, mergeCard),
            section('ignored', overview.Ignored, g => groupCard(g, true)));
    }

    view.addEventListener('viewshow', async () => {
        language = document.documentElement.lang || navigator.language || 'en';
        try {
            strings = await api.getJSON(api.getUrl('VersionGrouper/Strings/' + encodeURIComponent(language)));
            await refresh();
        } catch (error) {
            console.error('[VersionGrouper]', error);
            content.textContent = t('error.failed');
        }
    });
}
