// The whole flow on the dashboard page. Needs the dev pod (dev/dev.sh up).
const assert = require('node:assert/strict');
const { test } = require('node:test');
const { chromium } = require('playwright-core');

const URL = 'http://127.0.0.1:8097';

test('review, merge, rescan, undo and automatic merge', { timeout: 100000 }, async () => {
    const browser = await chromium.launch({ channel: 'chrome' });
    const page = await (await browser.newContext({ locale: 'en-US', viewport: { width: 1280, height: 1000 } })).newPage();
    page.setDefaultTimeout(10000);
    const errors = [];
    page.on('console', m => m.text().includes('[VersionGrouper]') && errors.push(m.text()));
    page.on('pageerror', e => errors.push(String(e)));
    const shot = name => process.env.SHOT_DIR && page.screenshot({ path: `${process.env.SHOT_DIR}/vg-${name}.png` });

    // What a user sees when browsing: number of entries and of versions for a title.
    const browse = (type, name) => page.evaluate(async query => {
        const api = window.ApiClient;
        const found = await api.getItems(api.getCurrentUserId(), {
            Recursive: true, IncludeItemTypes: query.type, Fields: 'MediaSources'
        });
        const items = found.Items.filter(i => i.Name === query.name);
        return { entries: items.length, versions: items[0]?.MediaSources?.length };
    }, { type, name });
    const post = (path, body) => page.evaluate(({ path, body }) => window.ApiClient.ajax({
        type: 'POST', url: window.ApiClient.getUrl(path), data: JSON.stringify(body || {}), contentType: 'application/json'
    }), { path, body });
    const overview = () => page.evaluate(() => window.ApiClient.getJSON(window.ApiClient.getUrl('VersionGrouper')));
    const scan = async () => {
        await post('Library/Refresh');
        await page.waitForTimeout(1000);
        await page.waitForFunction(async () => {
            const tasks = await window.ApiClient.getScheduledTasks();
            return tasks.find(task => task.Key === 'RefreshLibrary').State === 'Idle';
        }, null, { polling: 500, timeout: 30000 });
    };
    const reset = async () => {
        await post('VersionGrouper/Settings', { AutoMerge: false });
        for (const merge of (await overview()).Merges) {
            await post('VersionGrouper/Undo/' + merge.Id);
        }
        for (const group of (await overview()).Ignored) {
            await post('VersionGrouper/Ignore', { Key: group.Key, Ignored: false });
        }
    };
    const section = name => page.locator('.vg-' + name);
    const open = name => section(name).locator('summary').click();

    try {
        await page.goto(URL + '/web/');
        await page.waitForFunction(() => window.ApiClient);
        await page.evaluate(() => window.ApiClient.authenticateUserByName('dev', 'dev'));
        await reset();
        await scan();
        assert.deepEqual(await browse('Movie', 'Fargo'), { entries: 2, versions: 1 });

        await page.goto(URL + '/web/#/configurationpage?name=VersionGrouper');
        await page.reload();
        await section('safe').getByText('Safe to merge (2)').waitFor();
        assert.match(await section('review').textContent(), /To review \(1\).*Serpico.*parts of one video/);
        await open('safe');
        await shot('review');

        // Looking changes nothing; merging hides the copy even though it is on another disk.
        assert.equal((await browse('Movie', 'Fargo')).entries, 2);
        await page.getByRole('button', { name: 'Merge all 2 groups' }).click();
        await page.getByText('2 groups merged').waitFor();
        assert.deepEqual(await browse('Movie', 'Fargo'), { entries: 1, versions: 2 });
        assert.deepEqual(await browse('Episode', 'Pilot'), { entries: 1, versions: 2 });
        assert.equal((await browse('Movie', 'Serpico')).entries, 2);

        await scan();
        assert.deepEqual(await browse('Movie', 'Fargo'), { entries: 1, versions: 2 }, 'a scan must keep the merge');
        assert.deepEqual(await browse('Episode', 'Pilot'), { entries: 1, versions: 2 }, 'a scan must keep the merge');

        // Undo one merge: the other stays, and the undone one is not proposed again.
        await open('merged');
        await shot('merged');
        await section('merged').locator('.vg-group', { hasText: 'Fargo' }).getByRole('button', { name: 'Undo' }).click();
        await page.getByText('Split again: Fargo (1996)').waitFor();
        assert.deepEqual(await browse('Movie', 'Fargo'), { entries: 2, versions: 1 });
        assert.equal((await browse('Episode', 'Pilot')).entries, 1);
        await section('ignored').getByText('Ignored (1)').waitFor();

        // Automatic merging skips ignored groups, then works once the group is allowed again.
        await page.getByLabel('Merge safe groups automatically').check();
        await page.waitForFunction(async () => (await window.ApiClient.getJSON(window.ApiClient.getUrl('VersionGrouper'))).AutoMerge);
        await scan();
        assert.equal((await browse('Movie', 'Fargo')).entries, 2);
        await open('ignored');
        await page.getByRole('button', { name: 'Stop ignoring' }).click();
        await section('safe').getByText('Safe to merge (1)').waitFor();
        await scan();
        assert.deepEqual(await browse('Movie', 'Fargo'), { entries: 1, versions: 2 });
        assert.equal((await browse('Movie', 'Serpico')).entries, 2, 'doubtful groups are never merged automatically');

        await reset();
        assert.deepEqual(await browse('Movie', 'Fargo'), { entries: 2, versions: 1 });
        assert.deepEqual(errors, []);
    } catch (error) {
        await shot('failure');
        console.error('Client errors:', errors);
        throw error;
    } finally {
        await browser.close();
    }
});
