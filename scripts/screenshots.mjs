// Captures the README screenshots from running instances with demo data: in English into docs/screenshots/ and, with
// a Finnish instance, the same views in Finnish into docs/screenshots/fi/ (same file names). The demo data is written
// in the language that QuotationCalculator__DemoDataLanguage sets, so the two languages come from separate instances
// with empty databases; start them at the same time, as the demo dates are relative to the day.
//   npm install --no-save playwright-core [pdfjs-dist]
//   QuotationCalculator__SeedDemoData=true dotnet run --project src/QuotationCalculator.Web --launch-profile http
//   (and a second instance with QuotationCalculator__DemoDataLanguage=fi, its own DataDirectory and another port)
//   node scripts/screenshots.mjs [English base URL] [Finnish base URL]
// dashboard-fi.png and quote-editor-fi.png, the README's Finnish images, come from the Finnish instance too.
// Uses the locally installed Microsoft Edge (set BROWSER_CHANNEL=chrome for Google Chrome). With pdfjs-dist installed,
// the first page of the sample quotation PDF is also saved as pdf.png in both languages (110 dpi).
import { chromium } from 'playwright-core';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';

const [base = 'http://localhost:5221', fiBase] = process.argv.slice(2);
const out = new URL('../docs/screenshots/', import.meta.url);
await mkdir(new URL('fi/', out), { recursive: true });

// Date and file inputs follow the browser's own language, so each language gets its own browser. On Linux Chrome takes it from LANGUAGE.
const launch = (locale) => chromium.launch({ channel: process.env.BROWSER_CHANNEL ?? 'msedge', args: [`--lang=${locale}`], env: { ...process.env, LANGUAGE: locale.replace('-', '_') } });
const browsers = { en: await launch('en-GB'), fi: await launch('fi-FI') };
const browser = browsers.en;
const problems = [];

async function session(language, url = base) {
  const context = await browsers[language].newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, locale: language === 'fi' ? 'fi-FI' : 'en-GB' });
  const page = await context.newPage();
  page.on('console', (m) => { if (m.type() === 'error' || m.type() === 'warning') problems.push(`[${language}] console ${m.type()}: ${m.text()}`); });
  page.on('pageerror', (e) => problems.push(`[${language}] page error: ${e.message}`));
  await page.goto(`${url}/culture/${language}?returnUrl=/login`);
  await page.fill('#email', 'admin@example.com');
  await page.fill('#password', 'admin-demo-2026');
  await Promise.all([page.waitForURL((u) => !u.pathname.startsWith('/login')), page.click('button[type=submit]')]);
  return { context, page, base: url };
}

async function ready(page) {
  await page.waitForSelector('#sidebar', { state: 'attached' });
  await page.waitForFunction(() => !document.querySelector('[role=status]')?.textContent?.match(/Loading|Ladataan/));
  await page.waitForTimeout(600);
}

const file = (name) => new URL(name, out).pathname.replace(/^\/([A-Za-z]:)/, '$1');

async function shot({ page, base }, path, name, options = {}) {
  await page.goto(`${base}${path}`);
  await ready(page);
  if (options.before) await options.before(page);
  await page.screenshot({ path: file(name), fullPage: options.fullPage ?? false });
  console.log('saved', name);
}

// The first page of a PDF as an image, rendered with pdf.js (pdfjs-dist) in the browser. Skipped without pdfjs-dist.
let pdfjs;
try {
  pdfjs = dirname(createRequire(import.meta.url).resolve('pdfjs-dist/build/pdf.min.mjs'));
} catch {
  console.log('pdfjs-dist not installed: pdf.png not updated');
}
async function pdfImage(bytes, name) {
  if (!pdfjs) return;
  const context = await browser.newContext({ deviceScaleFactor: 1 });
  const page = await context.newPage();
  await page.route('http://pdf.invalid/**', (route) => {
    const path = new URL(route.request().url()).pathname;
    if (path === '/') return route.fulfill({ contentType: 'text/html', body: '<!doctype html><body style="margin:0"><canvas id="page"></canvas>' });
    if (path === '/quotation.pdf') return route.fulfill({ contentType: 'application/pdf', body: bytes });
    return route.fulfill({ contentType: 'text/javascript', path: join(pdfjs, path.slice(1)) });
  });
  await page.goto('http://pdf.invalid/');
  await page.evaluate(async () => {
    const lib = await import('/pdf.min.mjs');
    lib.GlobalWorkerOptions.workerSrc = '/pdf.worker.min.mjs';
    const doc = await lib.getDocument({ url: new URL('/quotation.pdf', location.href).href }).promise;
    const first = await doc.getPage(1);
    const viewport = first.getViewport({ scale: 110 / 72 });
    const canvas = document.getElementById('page');
    canvas.width = Math.ceil(viewport.width);
    canvas.height = Math.ceil(viewport.height);
    await first.render({ canvas, canvasContext: canvas.getContext('2d'), viewport }).promise;
  });
  await page.locator('#page').screenshot({ path: file(name) });
  await context.close();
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
async function uploadLogo(s) {
  await s.page.goto(`${s.base}/settings`);
  await ready(s.page);
  await s.page.setInputFiles('#s-logo', { name: 'logo.png', mimeType: 'image/png', buffer: logo });
  await s.page.waitForSelector('img.logo-preview');
}
await uploadLogo(en);

// The example of docs/unit-cost-file.md; in Finnish with Finnish names.
const costNames = {
  'Workshop: current': 'Verstas: nykyinen', 'Installation hour': 'Asennustunti', 'Workshop hour': 'Verstastunti', 'Packing a 40\\" parcel – small': 'Pienen paketin pakkaus',
  "Fitter's salary": 'Asentajan palkka', 'Employer contributions': 'Työnantajan sivukulut', 'Van leasing': 'Pakettiauton leasing', 'Business insurance': 'Yritysvakuutus',
  'Workshop rent': 'Verstaan vuokra', 'Packaging supplies': 'Pakkaustarvikkeet', 'Card payment fees': 'Korttimaksujen kulut', '"pcs"': '"kpl"',
};
async function costFile(language) {
  let text = await readFile(new URL('../docs/unit-costs-v1.json', import.meta.url), 'utf8');
  if (language === 'fi') for (const [en, fi] of Object.entries(costNames)) text = text.replaceAll(en, fi);
  return Buffer.from(text);
}

// The example of docs/quotation-draft-file.md; in Finnish with Finnish texts.
const draftTexts = {
  'Website with online orders': 'Verkkosivut ja verkkotilaukset', 'Green Valley Bakery': 'Leipomo Vihreä laakso',
  'A new website with online orders for the bakery.': 'Leipomolle uudet verkkosivut, joilla voi myös tilata.',
  "The orders go to the bakery's own email.": 'Tilaukset tulevat leipomon omaan sähköpostiin.',
  'Design and building of the website': 'Verkkosivujen suunnittelu ja toteutus', 'Logo on the front page': 'Logo etusivulle',
  'Training for the staff': 'Henkilöstön koulutus', '"pcs"': '"kpl"',
};
async function draftFile(language) {
  let text = await readFile(new URL('../docs/quotation-draft-v1.json', import.meta.url), 'utf8');
  if (language === 'fi') for (const [en, fi] of Object.entries(draftTexts)) text = text.replaceAll(en, fi);
  return Buffer.from(text);
}

// The same views in both languages; Finnish ones go to fi/ with the same names.
const mainQuote = { en: 'Meeting room renovation', fi: 'Neuvotteluhuoneen remontti' };
async function views(s, language) {
  const dir = language === 'fi' ? 'fi/' : '';
  await shot(s, '/', `${dir}dashboard.png`);
  await shot(s, '/quotes', `${dir}quotes.png`);
  const quote = await s.page.locator('tr', { hasText: mainQuote[language] }).locator('a').getAttribute('href');
  await shot(s, `/${quote}`, `${dir}quote-editor.png`, { fullPage: true });
  await shot(s, `/${quote}`, `${dir}scenarios.png`, {
    before: async (p) => { await p.evaluate(() => { document.getElementById('scenario-heading').scrollIntoView({ block: 'start' }); window.scrollBy(0, -80); }); },
  });
  await shot(s, '/customers', `${dir}customers.png`);
  await shot(s, '/settings', `${dir}settings.png`, { fullPage: true });

  // The preview of a cost import in a draft. Nothing is imported.
  await s.page.goto(`${s.base}/quotes?status=Draft`);
  await ready(s.page);
  const draft = await s.page.locator('tbody a[href^="quotes/"]').first().getAttribute('href');
  await s.page.goto(`${s.base}/${draft}`);
  await ready(s.page);
  await s.page.getByRole('button', { name: language === 'fi' ? 'Tuo kustannuksia' : 'Import costs' }).click();
  await s.page.setInputFiles('#costs-file', { name: 'unit-costs.json', mimeType: 'application/json', buffer: await costFile(language) });
  await s.page.waitForSelector('.cost-item');
  // Tall enough for the whole preview: the bar at the top would cover a part of a picture that scrolls.
  await s.page.setViewportSize({ width: 1440, height: 2400 });
  await s.page.locator('.cost-import').screenshot({ path: file(`${dir}cost-import.png`) });
  await s.page.setViewportSize({ width: 1440, height: 900 });
  console.log('saved', `${dir}cost-import.png`);

  // The preview of a draft file from AI Workflow Toolkit. No quotation is made.
  await shot(s, '/quotes/from-file', `${dir}quotation-draft.png`, {
    fullPage: true,
    before: async (p) => {
      await p.setInputFiles('#draft-file', { name: 'quotation-draft.json', mimeType: 'application/json', buffer: await draftFile(language) });
      await p.waitForSelector('.draft-preview .line-item');
    },
  });

  // PDF of the same quotation, in the quotation's own language.
  const pdf = await s.page.request.get(`${s.base}/${quote}/pdf`);
  if (!pdf.ok()) problems.push(`[${language}] PDF request failed: ${pdf.status()}`);
  if (language === 'en') {
    await writeFile(new URL('../docs/sample-quotation.pdf', import.meta.url), await pdf.body());
    console.log('saved docs/sample-quotation.pdf');
  }
  await pdfImage(await pdf.body(), `${dir}pdf.png`);

  const mobile = await browsers[language].newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, storageState: await s.context.storageState() });
  await shot({ page: await mobile.newPage(), base: s.base }, `/${quote}`, `${dir}mobile-editor.png`);
}

await views(en, 'en');

if (fiBase) {
  const fi = await session('fi', fiBase);
  await uploadLogo(fi);
  await views(fi, 'fi');
  // The README's Finnish images.
  await shot(fi, '/', 'dashboard-fi.png');
  const fiQuote = await fi.page.locator('ul.quote-list a', { hasText: mainQuote.fi }).first().getAttribute('href');
  await shot(fi, `/${fiQuote}`, 'quote-editor-fi.png');
}

for (const b of Object.values(browsers)) await b.close();
if (problems.length) {
  console.error('Problems found:\n' + problems.join('\n'));
  process.exitCode = 1;
}
