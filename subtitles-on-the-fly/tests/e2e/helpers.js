const { chromium } = require('playwright-core');

const URL = 'http://127.0.0.1:8097';

/** Presses play on a movie's page and waits for the picture. */
async function startPlayback(page) {
    await page.locator('.btnPlay:visible, .btnReplay:visible, button[title="Play"]:visible, button[title="Riproduci"]:visible').first().click();
    await page.waitForFunction(() => document.querySelector('video.htmlvideoplayer')?.currentTime > 1);
}

/** Logs in to the dev pod and starts a movie. Uses the installed Chrome, which has the H.264 codec. */
async function playMovie(title, locale) {
    const browser = await chromium.launch({ channel: 'chrome', args: [ '--autoplay-policy=no-user-gesture-required' ] });
    const page = await (await browser.newContext({ locale, viewport: { width: 1280, height: 720 } })).newPage();
    page.setDefaultTimeout(8000);
    const errors = [];
    page.on('console', m => m.text().includes('[SubtitlesOnTheFly]') && errors.push(m.text()));
    page.on('pageerror', e => errors.push(String(e)));
    try {
        await page.goto(URL + '/web/');
        await page.waitForFunction(() => window.ApiClient);
        const id = await page.evaluate(async name => {
            const login = await window.ApiClient.authenticateUserByName('dev', 'dev');
            const items = await window.ApiClient.getItems(login.User.Id, { Recursive: true, IncludeItemTypes: 'Movie' });
            return items.Items.find(i => i.Name.startsWith(name)).Id;
        }, title);
        await page.goto(`${URL}/web/#/details?id=${id}`);
        await page.reload();
        await startPlayback(page);
        return { browser, page, errors, id };
    } catch (error) {
        await screenshot(page, 'failure-start').catch(() => {});
        await browser.close();
        throw error;
    }
}

/** Runs the test steps; on failure keeps a screenshot (in $SHOT_DIR) and the client errors. */
async function withMovie(title, locale, steps) {
    const context = await playMovie(title, locale);
    try {
        await steps(context);
    } catch (error) {
        console.error('Client errors:', context.errors);
        await screenshot(context.page, 'failure-' + title.replace(' ', '-'));
        throw error;
    } finally {
        await context.browser.close();
    }
}

async function screenshot(page, name) {
    if (process.env.SHOT_DIR) {
        await page.screenshot({ path: `${process.env.SHOT_DIR}/${name}.png` });
    }
}

/** Moves the mouse so the player controls show up, then opens the panel. */
async function openPanel(page) {
    await page.mouse.move(400, 300);
    await page.mouse.move(420, 320);
    await page.locator('.btnSotf').click();
    await page.locator('.sotf-results button').first().waitFor();
}

/** Seconds between the cue on screen ("perché second N") and the video position. */
function getDrift(page) {
    return page.evaluate(() => {
        const cue = /second (\d+)/.exec(document.querySelector('.sotf-overlay').textContent);
        return cue && document.querySelector('video.htmlvideoplayer').currentTime - Number(cue[1]);
    });
}

module.exports = { withMovie, startPlayback, screenshot, openPanel, getDrift };
