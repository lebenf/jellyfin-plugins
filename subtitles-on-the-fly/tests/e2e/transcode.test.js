// Transcoded AVI that already has a subtitle, Italian interface. Needs the dev pod (dev/dev.sh up).
const assert = require('node:assert/strict');
const { test } = require('node:test');
const { withMovie, screenshot, openPanel, getDrift } = require('./helpers.js');

test('stays in sync after seeking, and yields to the native subtitle menu', { timeout: 60000 }, () => withMovie('Old Movie', 'it-IT', async ({ page, errors }) => {
    await openPanel(page);
    assert.equal(await page.locator('.btnSotf').getAttribute('title'), 'Cerca sottotitoli');
    assert.equal(await page.locator('.sotf-language').evaluate(s => s.selectedOptions[0].textContent), 'italiano');
    await page.getByText('720p.BluRay.x264.YIFY').click();
    await page.getByText('Sottotitolo attivo.', { exact: true }).waitFor();

    await page.evaluate(() => { document.querySelector('video.htmlvideoplayer').currentTime = 80; });
    await page.waitForFunction(() => /second 8\d/.test(document.querySelector('.sotf-overlay')?.textContent));
    const drift = await getDrift(page);
    assert.ok(drift >= 0 && drift < 1.2, `drift ${drift}`);
    // Jellyfin was already showing the file's own subtitle: ours must replace it, not overlap.
    // Chrome does not report ::cue styles, so compare pixels on a paused frame.
    await page.waitForTimeout(1500);
    await screenshot(page, 'transcode');
    const capture = change => page.evaluate(change)
        .then(() => page.waitForTimeout(300))
        .then(() => page.screenshot({ clip: { x: 300, y: 560, width: 470, height: 120 } }));
    const withOurs = await capture(() => {
        document.querySelector('video.htmlvideoplayer').pause();
        document.querySelector('.sotf-overlay').style.visibility = 'hidden';
    });
    const nativeVisible = await capture(() => document.body.classList.remove('sotf-on'));
    const nativeOff = await capture(() => {
        for (const track of document.querySelector('video.htmlvideoplayer').textTracks) {
            track.mode = 'disabled';
        }
    });
    assert.ok(!nativeVisible.equals(nativeOff), 'the native subtitle should be on in this test');
    assert.ok(withOurs.equals(nativeOff), 'the native subtitle is visible under ours');

    // Picking a track in Jellyfin's own menu turns ours off.
    await page.keyboard.press('Escape');
    await page.mouse.move(500, 300);
    await page.mouse.move(520, 320);
    await page.locator('.videoOsdBottom .btnSubtitles').click();
    await page.locator('.actionSheetMenuItem', { hasText: 'SUBRIP' }).first().click();
    await page.waitForFunction(() => !document.querySelector('.sotf-overlay') && !document.body.classList.contains('sotf-on'));
    assert.deepEqual(errors, []);
}));
