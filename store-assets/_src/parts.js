import { T } from './theme.js';

/** The headline every phone screenshot carries above the device content. */
export const caption = (line1, line2 = '') => `
<div style="padding:0 78px;">
  <div class="serif" style="font-size:66px;line-height:1.14;letter-spacing:-.02em;color:${T.ink};">
    ${line1}${line2 ? `<br><span style="color:${T.accent};">${line2}</span>` : ''}
  </div>
</div>`;

/** A rounded panel in the app's surface colour. */
export const panel = (inner, pad = 34) => `
<div style="background:${T.surface};border:2px solid ${T.line};border-radius:22px;padding:${pad}px;">${inner}</div>`;

/** The accent-washed panel the app uses for the personality note. */
export const accentPanel = (label, body) => `
<div style="background:${T.accentWash};border:2px solid ${T.accentLine};border-radius:22px;padding:34px;">
  <div style="font-size:19px;letter-spacing:.1em;text-transform:uppercase;color:${T.accent};font-weight:600;margin-bottom:18px;">${label}</div>
  <div class="serif" style="font-size:31px;line-height:1.55;color:${T.inkSoft};">${body}</div>
</div>`;

/** The verdict badge — a word, never a percentage. */
export const verdict = (text) => `
<div style="display:inline-flex;align-items:center;gap:14px;background:${T.accentWash};
     border:2px solid ${T.accentLine};border-radius:12px;padding:14px 22px;">
  <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="${T.accent}" stroke-width="2.4"
       stroke-linecap="round" stroke-linejoin="round"><path d="M20 6 9 17l-5-5"/></svg>
  <div style="font-size:25px;font-weight:600;color:${T.accent};">${text}</div>
</div>`;

/** A trait as a marker on a line — a position, never a filled bar. */
export const trait = (name, pct, band) => `
<div style="margin-bottom:30px;">
  <div style="display:flex;justify-content:space-between;align-items:baseline;margin-bottom:14px;">
    <div style="font-size:27px;color:${T.ink};">${name}</div>
    <div style="font-size:24px;color:${T.muted};">${band}</div>
  </div>
  <div style="position:relative;height:22px;display:flex;align-items:center;">
    <div style="width:100%;height:2px;background:${T.line};"></div>
    <div style="position:absolute;left:calc(${pct}% - 10px);width:20px;height:20px;border-radius:50%;background:${T.accent};"></div>
  </div>
</div>`;

/** The tick used for the two promises on the first screenshot. */
export const tick = (html) => `
<div style="display:flex;gap:20px;align-items:flex-start;margin-bottom:22px;">
  <svg width="30" height="30" viewBox="0 0 24 24" fill="none" stroke="${T.accent}" stroke-width="2.4"
       stroke-linecap="round" stroke-linejoin="round" style="flex-shrink:0;margin-top:4px;"><path d="M20 6 9 17l-5-5"/></svg>
  <div style="font-size:29px;line-height:1.5;color:${T.ink};">${html}</div>
</div>`;

/** The app mark, for the feature graphic. */
export const mark = (size = 132) => `
<svg width="${size}" height="${size}" viewBox="0 0 456 456" fill="none">
  <g stroke-linecap="round" stroke-linejoin="round" stroke-width="26">
    <path d="M228 340 L228 238" stroke="${T.accent}"/>
    <path d="M228 238 L150 160" stroke="#2F6F69"/>
    <path d="M228 238 L306 160" stroke="${T.accent}"/>
  </g>
  <circle cx="306" cy="152" r="21" fill="${T.accent}"/>
</svg>`;

/** The mark cropped to its own ink, for the store icon where it must fill the tile. */
export const markTight = (size) => `
<svg width="${size}" height="${size}" viewBox="58.5 68.5 347 347" fill="none">
  <g stroke-linecap="round" stroke-linejoin="round" stroke-width="26">
    <path d="M228 340 L228 238" stroke="${T.accent}"/>
    <path d="M228 238 L150 160" stroke="#2F6F69"/>
    <path d="M228 238 L306 160" stroke="${T.accent}"/>
  </g>
  <circle cx="306" cy="152" r="21" fill="${T.accent}"/>
</svg>`;

// ---------------------------------------------------------------------------
// Play Console in-app product icons
// ---------------------------------------------------------------------------
// Play's rule for these is "a unique and accurate image for each product, no text, no
// promotion, no branding" — so the three analysis packs can only be told apart by how many
// coins are in the frame. Nothing here may say "10", and the app mark is deliberately absent:
// it is branding, and a mark sitting on a coin face reads as exactly that.
//
// Two dimmed teals below are derived rather than taken from theme.js, the same way `mark`
// already derives #2F6F69 for its receding stroke. They exist to push the back of the pile
// away from the viewer; the coins that carry the tier live in the palette proper.
const COIN_FRONT = { rim: T.accentDim, face: T.accent,  inner: T.accentDim };
const COIN_MID   = { rim: '#4E8A84',   face: '#3FA79E', inner: '#4E8A84'   };
const COIN_BACK  = { rim: '#2A514C',   face: '#2F6F69', inner: '#2A514C'   };

// A coin is a light rim, a teal field, and a light inner circle — a minted disc, with no glyph
// on the face. An earlier pass stroked that inner circle in a dark teal and every coin came out
// looking like a plate; echoing the rim colour instead is what makes it read as struck metal.
//
// Each coin carries its own drop shadow and is stroked in the background colour. That stroke is
// what separates overlapping coins: against the background it disappears, and it only becomes
// visible where it crosses the coin behind — the one place separation is wanted. It is scaled
// to the coin so the back of a pile is not outlined more heavily than the front.
const coin = (cx, cy, r, tone) => `
  <g filter="url(#coinShadow)">
    <circle cx="${cx}" cy="${cy}" r="${r}" fill="${tone.rim}"
            stroke="${T.bg}" stroke-width="${Math.max(5, r * 0.035).toFixed(1)}"/>
    <circle cx="${cx}" cy="${cy}" r="${(r * 0.85).toFixed(1)}" fill="${tone.face}"/>
    <circle cx="${cx}" cy="${cy}" r="${(r * 0.56).toFixed(1)}" fill="none"
            stroke="${tone.inner}" stroke-width="${(r * 0.045).toFixed(1)}"/>
  </g>`;

// Back coins first, so each later coin overlaps the ones behind it. Coins shrink as the pile
// grows, which is what keeps twelve of them reading as a heap rather than a grid.
const PILES = {
  10: [coin(512, 512, 252, COIN_FRONT)],

  // The two back coins are placed just clear of each other on purpose. When they overlapped,
  // the cusp where their arcs met turned the whole silhouette into a heart.
  30: [
    coin(310, 452, 192, COIN_MID),
    coin(714, 452, 192, COIN_MID),
    coin(512, 546, 226, COIN_FRONT),
  ],

  // Twelve coins, every one placed by hand. Two things had to be fixed by eye here: an earlier
  // version ran to the frame edge, so the outer coins looked cropped rather than piled, and a
  // version on even rows with even spacing read as a grid of plates. The offsets below are
  // irregular on purpose — and hard-coded rather than jittered at random, so the same build
  // always produces the same image.
  100: [
    coin(268, 402, 130, COIN_BACK),
    coin(392, 378, 136, COIN_BACK),
    coin(516, 392, 128, COIN_BACK),
    coin(640, 374, 138, COIN_BACK),
    coin(758, 400, 132, COIN_BACK),

    coin(300, 512, 150, COIN_MID),
    coin(448, 496, 144, COIN_MID),
    coin(596, 514, 152, COIN_MID),
    coin(740, 500, 146, COIN_MID),

    coin(340, 622, 166, COIN_FRONT),
    coin(512, 606, 172, COIN_FRONT),
    coin(686, 624, 162, COIN_FRONT),
  ],
};

/** The coin pile for one analysis pack, keyed by how many analyses that pack grants. */
export const coinPile = (analyses) => `
<svg width="1024" height="1024" viewBox="0 0 1024 1024" fill="none">
  <defs>
    <filter id="coinShadow" x="-25%" y="-25%" width="150%" height="150%">
      <feDropShadow dx="0" dy="10" stdDeviation="16" flood-color="#000" flood-opacity=".5"/>
    </filter>
  </defs>
  ${PILES[analyses].join('')}
</svg>`;

/**
 * A real captured app screen, framed as a device and bled off the bottom of the canvas.
 *
 * The listing used to be five typographic posters with no interface in them at all — handsome,
 * but a visitor could not tell what they would actually be using. These put the shipped UI in
 * front of them. The screen is a genuine capture (see `shots/`), cropped only to drop Android's
 * status and navigation bars, which are the phone's chrome rather than this app's.
 *
 * Bleeding off the bottom rather than fitting the whole screen is what keeps the type inside it
 * legible at carousel size: fitting all 2162 captured pixels into the space under a headline
 * would scale the UI to about 70%, and the answer text is the thing people need to be able to
 * read.
 */
export const deviceShot = (dataUri, { width = 880, top = 360 } = {}) => `
<div style="position:absolute;left:50%;transform:translateX(-50%);top:${top}px;width:${width}px;
     border-radius:46px;border:2px solid ${T.line};overflow:hidden;
     box-shadow:0 40px 90px rgba(0,0,0,.55), 0 0 0 1px rgba(255,255,255,.03);">
  <img src="${dataUri}" style="display:block;width:100%;">
</div>`;

/** Headline plus one supporting line, the layout every phone screenshot now shares. */
export const heading = (line1, line2, sub = '') => `
<div style="padding:0 78px;">
  <div class="serif" style="font-size:62px;line-height:1.14;letter-spacing:-.02em;color:${T.ink};">
    ${line1}${line2 ? `<br><span style="color:${T.accent};">${line2}</span>` : ''}
  </div>
  ${sub ? `<div style="margin-top:22px;font-size:28px;line-height:1.5;color:${T.muted};">${sub}</div>` : ''}
</div>`;
