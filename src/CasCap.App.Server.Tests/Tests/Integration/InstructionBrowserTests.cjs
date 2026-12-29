const assert = require('node:assert/strict');
const { chromium } = require('playwright-core');

async function review(page, origin) {
    page.setDefaultTimeout(15000);
    await page.route('**/*', route => new URL(route.request().url()).origin === origin
        ? route.continue() : route.abort());
    const link = name => page.getByRole('link', { name, exact: true });
    const button = name => page.getByRole('button', { name, exact: true });
    async function tabTo(target) {
        await target.waitFor();
        for (let i = 0; i < 100; i++) {
            if (await target.evaluate(element => element === document.activeElement))
                return;
            await page.keyboard.press('Tab');
        }
        assert.fail(`Unreachable by Tab: ${target}`);
    }
    async function activate(target) {
        await tabTo(target);
        await page.keyboard.press('Enter');
    }

    await page.goto(`${origin}/apps/app-a/agents/assistant?version=v2`);
    await page.getByText('Token estimate: 4 (cl100k_base)', { exact: false }).waitFor();
    await activate(link('v1'));
    const hasBorder = element => parseFloat(getComputedStyle(element).borderTopWidth) > 0;
    assert.ok(await link('Compare v1 with v2').evaluate(hasBorder));
    await activate(link('Compare v1 with v2'));
    assert.ok(await link('Swap sides').evaluate(hasBorder));
    const original = page.getByRole('combobox', { name: 'Original version' });
    const revised = page.getByRole('combobox', { name: 'Revised version' });
    await page.locator('td.removed').first().waitFor();
    assert.deepEqual([await original.inputValue(), await revised.inputValue()], ['v1', 'v2']);
    await original.selectOption('v2');
    await page.getByText('No changes.', { exact: true }).waitFor();
    await revised.selectOption('v1');
    await page.locator('td.removed').filter({ hasText: 'New rule' }).waitFor();
    assert.match(page.url(), /left=v2&right=v1$/);
    await activate(link('Swap sides'));
    await link('Original: v1').waitFor();
    await activate(link('Swap sides'));
    await link('Original: v2').waitFor();
    await page.reload();
    await link('Revised: v1').waitFor();
    const labels = await page.locator('.versions a').evaluateAll(links => links.map(element => {
        const { left, right } = element.getBoundingClientRect();
        return { left, right, text: element.textContent };
    }));
    assert.deepEqual(labels.map(label => label.text), ['Original: v2', 'Revised: v1']);
    assert.ok(labels[0].left >= 0 && labels[0].right <= labels[1].left && labels[1].right <= 360);
    await page.locator('td.removed').first().waitFor();
    assert.match(await page.locator('td.removed').first().innerText(), /−/);
    assert.match(await page.locator('td.added').first().innerText(), /\+/);
    await activate(link('Original: v2'));
    await activate(button('Markdown Preview'));
    await page.locator('.instruction-preview').getByText('New rule').waitFor();
    await activate(button('Source'));
    await activate(link('New version from v2'));
    const editor = page.getByRole('textbox', { name: 'Instructions', exact: true });
    await editor.waitFor();
    await page.reload();
    await editor.waitFor({ timeout: 45000 });
    assert.equal(await page.getByText(/accessible input label could not be initialized/).count(), 0);
    await button('Add argument').waitFor();
    await button('Resolved Preview').waitFor();
    await tabTo(editor);
    await page.keyboard.press('ControlOrMeta+A');
    await page.keyboard.insertText('Draft text');
    await activate(button('Markdown Preview'));
    await page.locator('.instruction-preview').getByText('Draft text').waitFor();
    await activate(button('Source'));
    assert.equal(await editor.inputValue(), 'Draft text');
}

(async () => {
    const browser = await chromium.launch();
    try {
        const page = await browser.newPage({ viewport: { width: 360, height: 800 } });
        const failures = [];
        page.on('pageerror', error => failures.push(error.message));
        page.on('response', response => {
            if (response.status() >= 500)
                failures.push(`${response.status()} ${new URL(response.url()).pathname}`);
        });
        await review(page, process.argv[2]);
        assert.deepEqual(failures, []);
    } finally {
        await browser.close();
    }
})().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
