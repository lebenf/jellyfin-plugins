// Adds a "find subtitles" button and panel to Jellyfin's web video player.
(function () {
    'use strict';

    const core = window.SubtitlesOnTheFlyCore;
    const LANGUAGE_KEY = 'subtitlesOnTheFly.language';
    // The script URL gives us the server address, base URL included.
    const base = new URL('..', document.currentScript.src).href;
    const version = new URL(document.currentScript.src).search;

    let strings = null;
    let stringsLanguage = null;
    let panel = null;
    let playing = null; // { id, itemId, fileName }
    let subtitle = null; // { cues, offset, itemId, timer, overlay, shown }
    let searchNumber = 0;
    let nativeMenuOpened = false;

    const uiLanguage = () => document.documentElement.lang || navigator.language || 'en';
    const t = (key, values) => core.translate(strings, stringsLanguage, key, values);

    function element(tag, properties, ...children) {
        const node = Object.assign(document.createElement(tag), properties);
        node.append(...children);
        return node;
    }

    async function loadStrings() {
        const language = uiLanguage();
        if (stringsLanguage !== language) {
            const response = await fetch(base + 'Strings/' + encodeURIComponent(language));
            strings = await response.json();
            stringsLanguage = language;
        }
    }

    // ---- What is playing -------------------------------------------------

    // The web client does not expose its player, but the server knows what this device plays.
    async function getNowPlaying() {
        const api = window.ApiClient;
        const sessions = await api.getJSON(api.getUrl('Sessions', { deviceId: api.deviceId() }));
        const session = sessions.find(s => s.NowPlayingItem && s.UserId === api.getCurrentUserId());
        if (!session) {
            return null;
        }
        const itemId = session.NowPlayingItem.Id;
        const sourceId = (session.PlayState && session.PlayState.MediaSourceId) || itemId;
        const item = await api.getItem(api.getCurrentUserId(), itemId);
        const source = (item.MediaSources || []).find(s => s.Id === sourceId);
        return {
            itemId,
            // Each version of a movie is an item of its own: attach the subtitle to the one playing.
            id: source && /^[0-9a-f-]{32,36}$/i.test(sourceId) ? sourceId : itemId,
            fileName: (source && (source.Path || source.Name)) || item.Path || item.Name || ''
        };
    }

    async function canManageSubtitles() {
        const user = await window.ApiClient.getCurrentUser();
        return user.Policy.IsAdministrator || user.Policy.EnableSubtitleManagement;
    }

    // ---- Showing the subtitle ---------------------------------------------

    function renderCues() {
        const video = document.querySelector('video.htmlvideoplayer');
        if (!video || !subtitle) {
            return;
        }
        const cues = core.activeCues(subtitle.cues, video.currentTime - subtitle.offset);
        const key = cues.map(c => c.start + c.text).join('|');
        if (key === subtitle.shown) {
            return;
        }
        subtitle.shown = key;
        subtitle.overlay.replaceChildren(...cues.map(cue => element('div', {}, ...core.parseMarkup(cue.text).map(run => {
            const span = element('span', { textContent: run.text });
            span.style.fontStyle = run.italic ? 'italic' : '';
            span.style.fontWeight = run.bold ? 'bold' : '';
            return span;
        }))));
    }

    function showSubtitle(cues, itemId) {
        hideSubtitle();
        const overlay = element('div', { className: 'sotf-overlay' });
        document.body.append(overlay);
        document.body.classList.add('sotf-on');
        subtitle = { cues, itemId, overlay, offset: 0, shown: '', timer: setInterval(renderCues, 100) };
        renderCues();
        updateActive();
    }

    function hideSubtitle() {
        if (subtitle) {
            clearInterval(subtitle.timer);
            subtitle.overlay.remove();
            subtitle = null;
        }
        document.body.classList.remove('sotf-on');
        updateActive();
    }

    function shiftSubtitle(seconds) {
        subtitle.offset = seconds === 0 ? 0 : Math.round((subtitle.offset + seconds) * 10) / 10;
        renderCues();
        updateActive();
    }

    // ---- Panel ---------------------------------------------------------------

    function setStatus(key, values, isError) {
        if (panel) {
            panel.status.textContent = key ? t(key, values) : '';
            panel.status.classList.toggle('sotf-error', Boolean(isError));
        }
    }

    function updateActive() {
        if (!panel) {
            return;
        }
        panel.active.hidden = !subtitle;
        if (subtitle) {
            panel.offset.textContent = subtitle.offset.toLocaleString(stringsLanguage, {
                minimumFractionDigits: 1,
                signDisplay: 'exceptZero'
            }) + ' s';
        } else {
            panel.results.querySelectorAll('button').forEach(b => b.setAttribute('aria-pressed', 'false'));
        }
    }

    async function getLanguages() {
        const cultures = await window.ApiClient.getCultures();
        const names = new Intl.DisplayNames([ stringsLanguage ], { type: 'language' });
        return cultures
            .filter(c => c.ThreeLetterISOLanguageName)
            .map(c => {
                let name = c.DisplayName;
                try {
                    name = names.of(c.TwoLetterISOLanguageName || c.ThreeLetterISOLanguageName) || name;
                } catch {
                    // Not a tag the browser knows: keep the server's name.
                }
                return { code: c.ThreeLetterISOLanguageName, twoLetter: c.TwoLetterISOLanguageName, name };
            })
            .sort((a, b) => a.name.localeCompare(b.name, stringsLanguage));
    }

    async function getDefaultLanguage(languages) {
        const user = await window.ApiClient.getCurrentUser();
        const ui = languages.find(l => l.twoLetter === stringsLanguage.split('-')[0]);
        return [
            localStorage.getItem(LANGUAGE_KEY),
            user.Configuration && user.Configuration.SubtitleLanguagePreference,
            ui && ui.code
        ].find(code => code && languages.some(l => l.code === code)) || 'eng';
    }

    function describeResult(result) {
        return [
            result.IsHashMatch && t('result.hashMatch'),
            result.Forced && t('result.forced'),
            result.HearingImpaired && t('result.hearingImpaired'),
            (result.AiTranslated || result.MachineTranslated) && t('result.machineTranslated'),
            typeof result.DownloadCount === 'number' && t('result.downloads', { count: result.DownloadCount }),
            result.ProviderName
        ].filter(Boolean).join(' · ');
    }

    async function search() {
        const current = ++searchNumber;
        const language = panel.language.value;
        localStorage.setItem(LANGUAGE_KEY, language);
        panel.results.replaceChildren();
        setStatus('search.running');
        try {
            playing = await getNowPlaying();
            if (!playing) {
                if (current === searchNumber) {
                    setStatus('error.noVideo', null, true);
                }
                return;
            }
            const api = window.ApiClient;
            const found = await api.getJSON(api.getUrl(`Items/${playing.id}/RemoteSearch/Subtitles/${language}`));
            if (current !== searchNumber || !panel) {
                return; // A newer search, or the panel was closed.
            }
            const ranked = core.rankResults(found, playing.fileName);
            setStatus(ranked.length ? 'search.results' : 'search.empty', { count: ranked.length });
            panel.results.replaceChildren(...ranked.map(result => {
                const button = element('button', { type: 'button' },
                    element('span', { className: 'sotf-name', textContent: result.Name }),
                    element('span', { className: 'sotf-details', textContent: describeResult(result) }));
                button.setAttribute('aria-pressed', 'false');
                button.addEventListener('click', () => download(result, button));
                return element('li', {}, button);
            }));
        } catch (error) {
            console.error('[SubtitlesOnTheFly] search failed', error);
            if (current === searchNumber) {
                setStatus('error.searchFailed', null, true);
            }
        }
    }

    async function getErrorCode(error) {
        try {
            const code = (await error.json()).Code;
            return strings['error.' + code] ? code : 'downloadFailed';
        } catch {
            return 'downloadFailed';
        }
    }

    async function download(result, button) {
        const target = playing;
        const buttons = [ ...panel.results.querySelectorAll('button') ];
        buttons.forEach(b => { b.disabled = true; });
        setStatus('download.running');
        try {
            const api = window.ApiClient;
            const response = await api.ajax({
                type: 'POST',
                url: api.getUrl(`SubtitlesOnTheFly/Items/${target.id}/Download`),
                data: JSON.stringify({ SubtitleId: result.Id }),
                contentType: 'application/json',
                dataType: 'json'
            });
            if (!document.querySelector('video.htmlvideoplayer') || playing !== target) {
                return; // Playback ended or moved on while downloading.
            }
            const cues = core.parseSubtitle(response.Text, response.Format);
            if (!cues) {
                setStatus('error.unsupportedFormat', null, true);
                return;
            }
            showSubtitle(cues, target.itemId);
            buttons.forEach(b => b.setAttribute('aria-pressed', String(b === button)));
            setStatus(response.Saved ? 'download.shown' : 'download.notSaved');
        } catch (error) {
            console.error('[SubtitlesOnTheFly] download failed', error);
            setStatus('error.' + await getErrorCode(error), null, true);
        } finally {
            buttons.forEach(b => { b.disabled = false; });
        }
    }

    function createSyncButton(seconds) {
        const amount = Math.abs(seconds);
        const button = element('button', {
            type: 'button',
            textContent: (seconds < 0 ? '−' : '+') + amount.toLocaleString(stringsLanguage),
            title: t(seconds < 0 ? 'sync.earlier' : 'sync.later', { seconds: amount })
        });
        button.addEventListener('click', () => shiftSubtitle(seconds));
        return button;
    }

    function createPanel(languages, selected) {
        const close = element('button', { type: 'button', textContent: '✕', title: t('panel.close') });
        close.setAttribute('aria-label', t('panel.close'));
        close.addEventListener('click', closePanel);

        const language = element('select', { className: 'sotf-language' },
            ...languages.map(l => element('option', { value: l.code, textContent: l.name })));
        language.value = selected;
        const form = element('form', { className: 'sotf-form' },
            element('label', {}, t('search.language'), language),
            element('button', { type: 'submit', className: 'sotf-submit', textContent: t('search.submit') }));
        form.addEventListener('submit', event => {
            event.preventDefault();
            search();
        });

        const status = element('p', { className: 'sotf-status' });
        status.setAttribute('role', 'status');
        const results = element('ul', { className: 'sotf-results' });

        const offset = element('button', { type: 'button', className: 'sotf-offset', title: t('sync.reset') });
        offset.addEventListener('click', () => shiftSubtitle(0));
        const off = element('button', { type: 'button', className: 'sotf-off', textContent: t('active.turnOff') });
        off.addEventListener('click', () => {
            hideSubtitle();
            setStatus(null);
        });
        const active = element('div', { className: 'sotf-active' },
            element('div', { className: 'sotf-sync' },
                element('span', { textContent: t('sync.label') }),
                createSyncButton(-1), createSyncButton(-0.1), offset, createSyncButton(0.1), createSyncButton(1),
                off),
            element('p', { className: 'sotf-hint', textContent: t('sync.hint') }));

        const root = element('div', { className: 'sotf-panel' },
            element('div', { className: 'sotf-header' }, element('h2', { textContent: t('panel.title') }), close),
            form, status, results, active);
        root.setAttribute('role', 'dialog');
        root.setAttribute('aria-label', t('panel.title'));
        // Keep the player's shortcuts (space, arrows, wheel volume) out of the panel.
        root.addEventListener('keydown', event => {
            if (event.key === 'Escape') {
                closePanel();
            }
            event.stopPropagation();
        });
        root.addEventListener('wheel', event => event.stopPropagation());
        return { root, language, status, results, active, offset };
    }

    async function openPanel() {
        await loadStrings();
        const languages = await getLanguages();
        const selected = await getDefaultLanguage(languages);
        if (panel || !document.querySelector('video.htmlvideoplayer')) {
            return;
        }
        panel = createPanel(languages, selected);
        document.body.append(panel.root);
        updateActive();
        panel.language.focus();
        search();
    }

    function closePanel() {
        searchNumber++;
        if (panel) {
            panel.root.remove();
            panel = null;
        }
    }

    // ---- Hooks into the player -------------------------------------------

    // Jellyfin keeps hidden copies of past views around, so only look inside the one being shown.
    async function addButton(view) {
        const nativeButton = view.querySelector('.videoOsdBottom .btnSubtitles');
        if (!nativeButton || !window.ApiClient || view.querySelector('.btnSotf')) {
            return;
        }
        await loadStrings();
        if (!await canManageSubtitles() || !nativeButton.isConnected || view.querySelector('.btnSotf')) {
            return;
        }
        const icon = element('span', { className: 'xlargePaperIconButton material-icons manage_search' });
        icon.setAttribute('aria-hidden', 'true');
        const button = element('button', {
            type: 'button',
            className: 'btnSotf autoSize paper-icon-button-light',
            title: t('button.title')
        }, icon);
        button.setAttribute('aria-label', t('button.title'));
        button.addEventListener('click', () => {
            if (panel) {
                closePanel();
            } else {
                openPanel().catch(error => console.error('[SubtitlesOnTheFly]', error));
            }
        });
        nativeButton.after(button);
    }

    function reset() {
        closePanel();
        hideSubtitle();
        playing = null;
    }

    // The next episode starts in the same page: drop the subtitle of the previous one.
    async function checkItemChanged() {
        if (!subtitle && !panel) {
            return;
        }
        const now = await getNowPlaying().catch(() => null);
        const previous = subtitle ? subtitle.itemId : playing && playing.itemId;
        if (now && previous && now.itemId !== previous) {
            reset();
        }
    }

    document.addEventListener('viewshow', event => {
        addButton(event.target).catch(error => console.error('[SubtitlesOnTheFly]', error));
    });
    document.addEventListener('viewbeforehide', event => {
        if (event.target.querySelector && event.target.querySelector('.videoOsdBottom')) {
            reset();
        }
    });
    // Media events do not bubble, but they can be captured. The server learns about the new item a bit later.
    document.addEventListener('loadedmetadata', () => {
        setTimeout(checkItemChanged, 2000);
        setTimeout(checkItemChanged, 8000);
    }, true);
    // Choosing a track in Jellyfin's own subtitle menu replaces ours.
    document.addEventListener('click', event => {
        if (event.target.closest('.btnSubtitles')) {
            nativeMenuOpened = true;
        } else if (event.target.closest('.actionSheetMenuItem')) {
            if (nativeMenuOpened) {
                hideSubtitle();
            }
            nativeMenuOpened = false;
        } else {
            nativeMenuOpened = false;
        }
    }, true);

    document.head.append(element('link', { rel: 'stylesheet', href: base + 'Web/client.css' + version }));
}());
