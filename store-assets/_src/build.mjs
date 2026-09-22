// Generates every Play Store graphic from HTML via headless Chrome.
//   node store-assets/_src/build.mjs
import { writeFileSync, mkdirSync, readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { doc, T } from './theme.js';
import { caption, panel, accentPanel, verdict, trait, tick, mark, markTight, coinPile,
         deviceShot, heading } from './parts.js';

const __dir = dirname(fileURLToPath(import.meta.url));
const ROOT = join(__dir, '..');
const HTML = join(__dir, 'html');
mkdirSync(HTML, { recursive: true });
mkdirSync(join(ROOT, 'phone'), { recursive: true });
mkdirSync(join(ROOT, 'product-icons'), { recursive: true });
const CHROME = '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';

const PW = 1080, PH = 1920;                       // 9:16, inside Play's size rules
const body = `padding:0 78px;`;

const screen = (cap, content) => doc(PW, PH, `
<div style="position:absolute;inset:0;display:flex;flex-direction:column;justify-content:center;">
  ${cap}
  <div style="margin-top:56px;">${content}</div>
</div>`);

// ---------- the five phone screenshots ----------
//
// Each is a headline over a real captured app screen (see shots/ and the note on deviceShot).
// Order is deliberate and follows the listing's positioning: the free Big Five result first,
// because that is the strongest thing this app offers a stranger, then the test that produces
// it, then what the profile is actually FOR — a decision, an answer written for you, and the
// questions the answer says would change it.

const SHOTS = join(__dir, 'shots');
const shot = (name) =>
  `data:image/png;base64,${readFileSync(join(SHOTS, `${name}.png`)).toString('base64')}`;

const phone = (head, name, opts) => doc(PW, PH, `
<div style="position:absolute;inset:0;padding-top:104px;">${head}</div>
${deviceShot(shot(name), opts)}`);

const p1 = phone(heading(
  'Your Big Five result.', 'Free, and it stays free.',
  'Every trait, every score, permanently. No paywall at the end.'), 'profile', { top: 392 });

const p2 = phone(heading(
  'Fifty questions.', 'About ten minutes.',
  'The real IPIP-50 inventory. Answer quickly — first instinct reads truer.'), 'test', { top: 392 });

const p3 = phone(heading(
  'Then bring it', 'something you are stuck on.',
  'Say it however it sits in your head. It works out the two options.'), 'ask', { top: 392 });

const p4 = phone(heading(
  'Advice that knows', 'who is asking.',
  'The same dilemma, answered for how you decide — not in general.'), 'answer', { top: 392 });

const p5 = phone(heading(
  'It tells you what', 'would change its mind.',
  'Answer what you can and it reconsiders. That revision is free.'), 'followup', { top: 392 });

// ---------- feature graphic ----------
const feature = doc(1024, 500, `
<div style="position:absolute;inset:0;background:radial-gradient(82% 130% at 76% 18%, #12211f 0%, ${T.bg} 60%);"></div>
<div style="position:absolute;inset:0;display:flex;align-items:center;justify-content:space-between;padding:0 68px;">
  <div style="max-width:560px;">
    <div class="eyebrow">CoreChoice</div>
    <div class="serif" style="font-size:66px;line-height:1.06;letter-spacing:-.025em;margin:18px 0 20px;">Decide without<br>deciding alone.</div>
    <div style="color:${T.muted};font-size:20px;line-height:1.55;max-width:470px;">
      Take the real Big Five test, free — every trait, every score, kept. Then get advice shaped by how you actually decide.
    </div>
  </div>
  <div style="opacity:.96;">${mark(190)}</div>
</div>`);

// ---------- store icon ----------
const icon = doc(512, 512, `
<div style="position:absolute;inset:0;background:${T.bg};display:flex;align-items:center;justify-content:center;">
  ${markTight(318)}
</div>`);

// ---------- in-app product icons ----------
// Play Console → Monetise → In-app products. 1024x1024 sits inside Play's 512–1080 window,
// and the tier is carried by the pile alone: these may not show text, promotion or branding.
const productIcon = (analyses) => doc(1024, 1024, `
<div style="position:absolute;inset:0;background:radial-gradient(68% 68% at 50% 44%, #12211f 0%, ${T.bg} 62%);"></div>
<div style="position:absolute;inset:0;display:flex;align-items:center;justify-content:center;">
  ${coinPile(analyses)}
</div>`);

const shots = [
  ['feature', feature, 1024, 500, 'feature-1024x500.png'],
  ['icon', icon, 512, 512, 'icon-512.png'],
  ['p1', p1, PW, PH, 'phone/phone-1-result.png'],
  ['p2', p2, PW, PH, 'phone/phone-2-test.png'],
  ['p3', p3, PW, PH, 'phone/phone-3-ask.png'],
  ['p4', p4, PW, PH, 'phone/phone-4-answer.png'],
  ['p5', p5, PW, PH, 'phone/phone-5-followup.png'],
  ['iap10', productIcon(10), 1024, 1024, 'product-icons/analyses-10.png'],
  ['iap30', productIcon(30), 1024, 1024, 'product-icons/analyses-30.png'],
  ['iap100', productIcon(100), 1024, 1024, 'product-icons/analyses-100.png'],
];

for (const [name, html, w, h, out] of shots) {
  const file = join(HTML, `${name}.html`);
  writeFileSync(file, html);
  const r = spawnSync(CHROME, [
    '--headless', '--disable-gpu', '--hide-scrollbars',
    `--screenshot=${join(ROOT, out)}`,
    `--window-size=${w},${h}`,
    '--virtual-time-budget=4000',
    `file://${file}`,
  ], { encoding: 'utf8' });
  if (r.status !== 0) { console.error(`FAILED ${out}`, r.stderr?.slice(0, 400)); process.exitCode = 1; }
  else console.log(`wrote ${out}  (${w}x${h})`);
}

// Chrome writes 24-bit RGB; Play requires the app icon and every in-app product icon as a
// 32-bit PNG. Re-flatten them here rather than as a manual follow-up step, so a rebuild can
// never ship the wrong depth.
const NEEDS_RGBA = [
  'icon-512.png',
  'product-icons/analyses-10.png',
  'product-icons/analyses-30.png',
  'product-icons/analyses-100.png',
];

for (const rel of NEEDS_RGBA) {
  const file = join(ROOT, rel);
  const conv = spawnSync('python3', ['-c',
    `from PIL import Image; Image.open(${JSON.stringify(file)}).convert('RGBA').save(${JSON.stringify(file)})`,
  ], { encoding: 'utf8' });
  if (conv.status !== 0) {
    console.error(`FAILED to re-flatten ${rel} to 32-bit RGBA (needs Pillow):`, conv.stderr?.slice(0, 300));
    process.exitCode = 1;
  } else console.log(`${rel} re-flattened to 32-bit RGBA`);
}
