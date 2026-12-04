// Captures the README screenshots from a running instance with demo data.
//   npm install --no-save playwright-core
//   QuotationCalculator__SeedDemoData=true dotnet run --project src/QuotationCalculator.Web --launch-profile http
//   node scripts/screenshots.mjs [baseUrl]
// Uses the locally installed Microsoft Edge (set BROWSER_CHANNEL=chrome for Google Chrome).
import { chromium } from 'playwright-core';
import { mkdir, writeFile } from 'node:fs/promises';

const base = process.argv[2] ?? 'http://localhost:5221';
const out = new URL('../docs/screenshots/', import.meta.url);
await mkdir(out, { recursive: true });

const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL ?? 'msedge', args: ['--lang=en-GB'] });
const problems = [];

async function session(language) {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: language === 'fi' ? 'fi-FI' : 'en-GB' });
  const page = await context.newPage();
  page.on('console', (m) => { if (m.type() === 'error' || m.type() === 'warning') problems.push(`[${language}] console ${m.type()}: ${m.text()}`); });
  page.on('pageerror', (e) => problems.push(`[${language}] page error: ${e.message}`));
  await page.goto(`${base}/culture/${language}?returnUrl=/login`);
  await page.fill('#email', 'admin@example.com');
  await page.fill('#password', 'admin-demo-2026');
  await Promise.all([page.waitForURL((u) => !u.pathname.startsWith('/login')), page.click('button[type=submit]')]);
  return { context, page };
}

async function ready(page) {
  await page.waitForSelector('#sidebar', { state: 'attached' });
  await page.waitForFunction(() => !document.querySelector('[role=status]')?.textContent?.match(/Loading|Ladataan/));
  await page.waitForTimeout(600);
}

async function shot(page, path, name, options = {}) {
  await page.goto(`${base}${path}`);
  await ready(page);
  if (options.before) await options.before(page);
  await page.screenshot({ path: new URL(name, out).pathname.replace(/^\/([A-Za-z]:)/, '$1'), fullPage: options.fullPage ?? false });
  console.log('saved', name);
}

const en = await session('en');

// Demo logo, rendered from SVG so the repository needs no binary source file.
const logoPage = await en.context.newPage();
await logoPage.setContent(`<div id="logo" style="display:inline-flex;align-items:center;gap:14px;padding:6px;font:700 34px system-ui,sans-serif;color:#1f5f8b">
  <svg width="56" height="56" viewBox="0 0 56 56"><rect width="56" height="56" rx="12" fill="#1f5f8b"/><path d="M17 14v28M17 29l16-15M22 25l13 17" stroke="#fff" stroke-width="5" stroke-linecap="round" fill="none"/></svg>
  <span>Kivijärvi<br><span style="font-weight:400;font-size:22px;color:#4a5563">Interiors</span></span></div>`);
const logo = await logoPage.locator('#logo').screenshot({ omitBackground: true });
await logoPage.close();
await en.page.goto(`${base}/settings`);
await ready(en.page);
await en.page.setInputFiles('#s-logo', { name: 'logo.png', mimeType: 'image/png', buffer: logo });
await en.page.waitForSelector('img.logo-preview');

await shot(en.page, '/', 'dashboard.png');
await shot(en.page, '/quotes', 'quotes.png');
const firstQuote = await en.page.locator('tr', { hasText: 'Meeting room renovation' }).locator('a').getAttribute('href');
await shot(en.page, `/${firstQuote}`, 'quote-editor.png', { fullPage: true });
await shot(en.page, `/${firstQuote}`, 'scenarios.png', {
  before: async (p) => { await p.evaluate(() => { document.getElementById('scenario-heading').scrollIntoView({ block: 'start' }); window.scrollBy(0, -80); }); },
});
await shot(en.page, '/customers', 'customers.png');
await shot(en.page, '/settings', 'settings.png', { fullPage: true });

// PDF of the same quotation.
const pdf = await en.page.request.get(`${base}/${firstQuote}/pdf`);
if (!pdf.ok()) problems.push(`PDF request failed: ${pdf.status()}`);
await writeFile(new URL('../docs/sample-quotation.pdf', import.meta.url), await pdf.body());
console.log('saved docs/sample-quotation.pdf');

const fi = await session('fi');
await shot(fi.page, '/', 'dashboard-fi.png');
const fiQuote = await fi.page.locator('ul.quote-list a', { hasText: 'Myymälän' }).first().getAttribute('href');
await shot(fi.page, `/${fiQuote}`, 'quote-editor-fi.png');

const mobile = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, storageState: await en.context.storageState() });
const mp = await mobile.newPage();
await shot(mp, `/${firstQuote}`, 'mobile-editor.png');

await browser.close();
if (problems.length) {
  console.error('Problems found:\n' + problems.join('\n'));
  process.exitCode = 1;
}
