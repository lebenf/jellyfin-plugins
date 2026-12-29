// Run with: node --test tests/
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const core = require('../src/Web/core.js');

const i18n = path.join(__dirname, '../src/Web/i18n');
const load = name => JSON.parse(fs.readFileSync(path.join(i18n, name), 'utf8'));

test('parses SRT with CRLF, a BOM and unsorted cues', () => {
    const srt = '\uFEFF2\r\n00:01:00,500 --> 00:01:02,000\r\nSecond\r\nline\r\n\r\n1\r\n00:00:01,000 --> 00:00:02,000\r\nFirst\r\n';
    assert.deepEqual(core.parseSubtitle(srt, 'srt'), [
        { start: 1, end: 2, text: 'First' },
        { start: 60.5, end: 62, text: 'Second\nline' }
    ]);
});

test('parses WebVTT without hours and with cue settings', () => {
    const vtt = 'WEBVTT\n\nNOTE hello\n\n00:01.000 --> 00:02.500 align:start\nHi\n';
    assert.deepEqual(core.parseSubtitle(vtt, 'vtt'), [ { start: 1, end: 2.5, text: 'Hi' } ]);
});

test('parses ASS, keeping commas and italics', () => {
    const ass = '[Events]\nFormat: Layer, Start, End, Style, Text\nDialogue: 0,0:00:01.50,0:00:03.00,Default,{\\an8}{\\i1}Hi{\\i0}, you\\Nthere';
    assert.deepEqual(core.parseSubtitle(ass, 'ass'), [ { start: 1.5, end: 3, text: '<i>Hi</i>, you\nthere' } ]);
});

test('rejects unknown formats and empty files', () => {
    assert.equal(core.parseSubtitle('whatever', 'sub'), null);
    assert.equal(core.parseSubtitle('<html>error</html>', 'srt'), null);
});

test('finds active cues, including overlapping ones', () => {
    const cues = [ { start: 1, end: 5, text: 'a' }, { start: 2, end: 3, text: 'b' } ];
    const at = time => core.activeCues(cues, time).map(c => c.text);
    assert.deepEqual([ at(0), at(1), at(2.5), at(3), at(5) ], [ [], [ 'a' ], [ 'a', 'b' ], [ 'a' ], [] ]);
});

test('markup keeps italics and never yields tags', () => {
    assert.deepEqual(core.parseMarkup('<i>a</i><font color="red">b</font><img src=x onerror=y>'), [
        { text: 'a', italic: true, bold: false },
        { text: 'b', italic: false, bold: false }
    ]);
});

test('ranks the same release above more popular ones', () => {
    const names = results => core.rankResults(results, '/films/Movie.2014.720p.BluRay.x264.YIFY.mp4').map(r => r.Name);
    assert.deepEqual(names([
        { Name: 'Movie.2014.1080p.WEB-DL.H264-RARBG', DownloadCount: 500000 },
        { Name: 'Movie.2014.EXTENDED.720p.BluRay.x264.YIFY', DownloadCount: 900 },
        { Name: 'Movie.2014.720p.BRRip.x264.YIFY', DownloadCount: 10 }
    ])[0], 'Movie.2014.720p.BRRip.x264.YIFY');
});

test('ranks hash matches first, and wrong episodes and machine translations last', () => {
    const ranked = core.rankResults([
        { Name: 'Show.S01E03.HDTV.x264-LOL', DownloadCount: 9999 },
        { Name: 'Show.S01E02.HDTV.x264-LOL', DownloadCount: 1, MachineTranslated: true },
        { Name: 'Show 1x02 HDTV LOL', DownloadCount: 1 },
        { Name: 'x', IsHashMatch: true }
    ], 'Show.S01E02.HDTV.x264-LOL.mkv').map(r => r.Name);
    assert.deepEqual(ranked, [ 'x', 'Show 1x02 HDTV LOL', 'Show.S01E02.HDTV.x264-LOL', 'Show.S01E03.HDTV.x264-LOL' ]);
});

test('translates with plurals and falls back to the key', () => {
    const en = load('en.json');
    assert.equal(core.translate(en, 'en', 'result.downloads', { count: 1 }), '1 download');
    assert.equal(core.translate(en, 'en', 'result.downloads', { count: 1200 }), '1,200 downloads');
    assert.equal(core.translate(en, 'en', 'missing.key'), 'missing.key');
});

for (const file of fs.readdirSync(i18n).filter(f => f !== 'en.json')) {
    test(`${file} has no unknown keys and keeps every placeholder`, () => {
        const en = load('en.json');
        const placeholders = text => (text.match(/\{\w+\}/g) || []).sort();
        for (const [ key, value ] of Object.entries(load(file))) {
            // Other languages may need plural forms English lacks (.few, .many).
            const reference = en[key] || en[key.replace(/\.(zero|two|few|many)$/, '.other')];
            assert.ok(reference, `unknown key ${key}`);
            assert.deepEqual(placeholders(value), placeholders(reference), key);
        }
    });
}
