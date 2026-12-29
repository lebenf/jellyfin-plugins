// Direct play, English interface: the whole flow. Needs the dev pod (dev/dev.sh up).
const assert = require('node:assert/strict');
const { test } = require('node:test');
const { withMovie, startPlayback, screenshot, openPanel, getDrift } = require('./helpers.js');

test('find, download, show, sync and turn off', { timeout: 60000 }, () => withMovie('Test Movie', 'en-US', async ({ page, errors, id }) => {
    await openPanel(page);
    const status = page.locator('.sotf-status');
    assert.equal(await status.textContent(), '4 subtitles found, best match first');
    const first = page.locator('.sotf-results button').first();
    assert.match(await first.textContent(), /720p\.BluRay.*1,200 downloads/);

    // Provider failures are reported, not swallowed.
    await page.getByText('Quota.Exceeded.Example').click();
    await page.getByText('Download limit reached').waitFor();
    await page.getByText('Broken.Download.Example').click();
    await page.getByText('Download failed').waitFor();
    errors.length = 0; // Those two are logged on purpose.

    await first.click();
    await page.getByText('Subtitle on.', { exact: true }).waitFor();
    await page.waitForTimeout(500);
    assert.match(await page.locator('.sotf-overlay').textContent(), /^perché second \d+$/);
    let drift = await getDrift(page);
    assert.ok(drift >= 0 && drift < 1.2, `drift ${drift}`);
    await screenshot(page, 'direct');

    // +1 s twice: cues appear two seconds later.
    await page.getByRole('button', { name: '+1', exact: true }).click();
    await page.getByRole('button', { name: '+1', exact: true }).click();
    await page.waitForTimeout(300);
    drift = await getDrift(page);
    assert.ok(drift >= 2 && drift < 3.2, `drift after sync ${drift}`);

    // Typing in the panel must not trigger player shortcuts.
    await page.keyboard.press('Space');
    assert.equal(await page.evaluate(() => document.querySelector('video.htmlvideoplayer').paused), false);

    // The media folder is read-only: the server must still have kept the file.
    await page.waitForFunction(async itemId => {
        const item = await window.ApiClient.getItem(window.ApiClient.getCurrentUserId(), itemId);
        return item.MediaStreams.some(s => s.Type === 'Subtitle' && s.IsExternal && s.Path.startsWith('/config/'));
    }, id, { polling: 500 });

    await page.getByRole('button', { name: 'Turn off' }).click();
    assert.equal(await page.locator('.sotf-overlay').count(), 0);

    await page.locator('.sotf-language').selectOption('deu');
    await page.getByRole('button', { name: 'Search', exact: true }).click();
    await page.getByText('No subtitles found in this language.').waitFor();

    await page.keyboard.press('Escape');
    assert.equal(await page.locator('.sotf-panel').count(), 0);

    // Leaving the player leaves nothing behind.
    await page.goBack();
    await page.locator('.btnSotf').waitFor({ state: 'hidden' });
    assert.equal(await page.locator('.sotf-panel, .sotf-overlay').count(), 0);

    // Jellyfin caches the player view: the button must be there the second time too.
    await page.evaluate(() => localStorage.setItem('subtitlesOnTheFly.language', 'eng'));
    await startPlayback(page);
    await openPanel(page);
    assert.deepEqual(errors, []);
}));
