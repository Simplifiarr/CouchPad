'use strict';
// CouchPad client: touchpad + keyboard over a WebSocket. Every event is sent the moment it happens.

const $ = (id) => document.getElementById(id);

// ---------- settings ----------
const DEFAULTS = { sens: 2.0, accel: 0.6, scroll: 4, natural: true, autocap: false, shortcuts: true };
const cfg = Object.assign({}, DEFAULTS, JSON.parse(localStorage.getItem('cp.settings') || '{}'));
const saveCfg = () => localStorage.setItem('cp.settings', JSON.stringify(cfg));

// ---------- pairing from QR code ----------
// The PC's QR code opens this page with #pin=123456. Store it and wipe it from the address bar.
{
  const m = /pin=(\d{6})/.exec(location.hash);
  if (m) {
    localStorage.setItem('cp.pin', m[1]);
    history.replaceState(null, '', location.pathname + location.search);
  }
}

// ---------- device name ----------
// The page says "PC" by default; the Steam Deck version sends its name after pairing ("dev Steam Deck").
let dev = 'PC';
function setDev(name) {
  localStorage.setItem('cp.dev', name);
  if (name === dev) return;
  const from = new RegExp('\\b' + dev.replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + '\\b', 'g');
  const swap = (s) => s.replace(from, name);
  dev = name;
  const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n; (n = walk.nextNode());) n.nodeValue = swap(n.nodeValue);
  for (const el of document.querySelectorAll('[placeholder], [aria-label]')) {
    for (const a of ['placeholder', 'aria-label']) if (el.hasAttribute(a)) el.setAttribute(a, swap(el.getAttribute(a)));
  }
}
setDev(localStorage.getItem('cp.dev') || 'PC');

// ---------- connection ----------
let ws = null, authed = false, retry = 0, pingTimer = null;
const rtts = [];

function setStatus(text, state) {
  $('status').textContent = text;
  $('dot').className = 'dot' + (state ? ' ' + state : '');
}

function connect() {
  if (ws && (ws.readyState === 0 || ws.readyState === 1)) return;
  authed = false;
  setStatus('Connecting…');
  ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws');
  ws.onopen = () => {
    retry = 0;
    const pin = localStorage.getItem('cp.pin');
    if (pin) ws.send('a ' + pin); else showPin('');
  };
  ws.onmessage = (ev) => onMessage(ev.data);
  ws.onclose = () => {
    authed = false;
    clearInterval(pingTimer);
    setStatus('Disconnected', 'bad');
    $('rtt').textContent = '';
    setTimeout(connect, Math.min(5000, 500 * 2 ** retry++));
  };
}

function onMessage(m) {
  if (m === 'ok') {
    authed = true;
    hidePin();
    setStatus('Connected', 'ok');
    clearInterval(pingTimer);
    ping();
    pingTimer = setInterval(ping, 2000);
  } else if (m === 'no') {
    localStorage.removeItem('cp.pin');
    showPin('Wrong PIN, try again.');
  } else if (m === 'locked') {
    localStorage.removeItem('cp.pin');
    showPin('Too many tries. Wait a minute.');
  } else if (m === 'auth') {
    showPin('');
  } else if (m.startsWith('media ')) {
    showMedia(JSON.parse(m.slice(6)));
  } else if (m.startsWith('art ')) {
    $('art').src = m.slice(4);
  } else if (m.startsWith('gp ')) {
    const r = m.slice(3);
    $('gpMsg').textContent = r === 'ok' ? 'Controller plugged in' : r === 'nodriver'
      ? 'Needs the ViGEmBus driver on the PC (see README)' : `Controller couldn't be added. See the ${dev} log.`;
  } else if (m.startsWith('cb ')) {
    showPcClip(m.slice(3));
  } else if (m.startsWith('https ')) {
    httpsUrl = m.slice(6);
  } else if (m.startsWith('dev ')) {
    setDev(m.slice(4));
  } else if (m.startsWith('sc ')) {
    renderShortcuts(JSON.parse(m.slice(3)));
  } else if (m.startsWith('p ')) {
    const ms = performance.now() - parseFloat(m.slice(2));
    rtts.push(ms); if (rtts.length > 5) rtts.shift();
    const avg = rtts.reduce((a, b) => a + b, 0) / rtts.length;
    $('rtt').textContent = avg.toFixed(avg < 10 ? 1 : 0) + ' ms';
  }
}

function ping() { if (authed) ws.send('p ' + performance.now().toFixed(2)); }

function send(s) { if (authed && ws.readyState === 1) ws.send(s); }

document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible') { retry = 0; connect(); }
});

// ---------- pairing ----------
function showPin(err) {
  $('pinErr').textContent = err;
  $('pinDlg').classList.remove('hidden');
  $('pinIn').value = '';
  setTimeout(() => $('pinIn').focus(), 50);
}
function hidePin() { $('pinDlg').classList.add('hidden'); }
function submitPin() {
  const pin = $('pinIn').value.replace(/\D/g, '');
  if (pin.length !== 6) { $('pinErr').textContent = 'The PIN is 6 digits.'; return; }
  localStorage.setItem('cp.pin', pin);
  if (ws && ws.readyState === 1) ws.send('a ' + pin); else connect();
}
$('pinOk').addEventListener('click', submitPin);
$('pinIn').addEventListener('input', () => { if ($('pinIn').value.length === 6) submitPin(); });

// ---------- sticky modifiers ----------
// Tap Ctrl/Alt/Shift/Win once: held for the next key, text or click, then released. Tap again to cancel.
const sticky = new Set();
function releaseSticky() {
  for (const vk of sticky) send('ku ' + vk);
  sticky.clear();
  document.querySelectorAll('#keys [data-mod]').forEach((b) => b.classList.remove('on'));
}

// ---------- key bar ----------
let altTabTimer = null;
$('keys').addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (!b) return;
  if (b.dataset.mod) {
    const vk = b.dataset.mod;
    if (sticky.has(vk)) { sticky.delete(vk); send('ku ' + vk); b.classList.remove('on'); }
    else { sticky.add(vk); send('kd ' + vk); b.classList.add('on'); }
  } else if (b.dataset.k) {
    send('k ' + b.dataset.k);
    releaseSticky();
  } else if (b.dataset.combo === '12,09') {
    // Alt stays down for a moment so repeated taps cycle through windows.
    if (!altTabTimer) send('kd 12');
    send('k 09');
    clearTimeout(altTabTimer);
    altTabTimer = setTimeout(() => { send('ku 12'); altTabTimer = null; }, 1200);
  }
});

// ---------- shortcuts (defined on the PC in settings.json) ----------
let shortcutNames = [];
function renderShortcuts(names) {
  shortcutNames = names;
  const row = $('shortcuts');
  row.replaceChildren(...names.map((name, i) => {
    const b = document.createElement('button');
    b.textContent = name;
    b.addEventListener('click', () => { send('x ' + i); releaseSticky(); });
    return b;
  }));
  applyShortcutsVisible();
}
function applyShortcutsVisible() {
  const show = cfg.shortcuts && shortcutNames.length > 0;
  $('shortcuts').classList.toggle('hidden', !show);
  $('scBtn').classList.toggle('on', show);
  $('scBtn').style.display = shortcutNames.length ? '' : 'none';
}
$('scBtn').addEventListener('click', () => { cfg.shortcuts = !cfg.shortcuts; saveCfg(); applyShortcutsVisible(); });

// ---------- mouse buttons ----------
for (const [id, btn] of [['lb', 'l'], ['mb', 'm'], ['rb', 'r']]) {
  const el = $(id);
  const down = (e) => { e.preventDefault(); el.classList.add('pressed'); send('d ' + btn); };
  const up = (e) => {
    e.preventDefault();
    if (!el.classList.contains('pressed')) return;
    el.classList.remove('pressed'); send('u ' + btn); releaseSticky();
  };
  el.addEventListener('touchstart', down, { passive: false });
  el.addEventListener('touchend', up, { passive: false });
  el.addEventListener('touchcancel', up, { passive: false });
  el.addEventListener('mousedown', down);
  el.addEventListener('mouseup', up);
  el.addEventListener('mouseleave', up);
}

// ---------- touchpad ----------
const pad = $('pad');
const pts = new Map();          // touch id -> {x, y}
let g = null;                   // current gesture
let lastTapEnd = -1e9, dragging = false, holdTimer = 0;
let accX = 0, accY = 0, accV = 0, accH = 0, lastMoveT = 0;

// Timing uses performance.now(): Safari's touch event timestamps aren't reliable to compare.
const TAP_MS = 250, TAP_SLOP = 10, DRAG_WINDOW = 400, DRAG_START = 6, HOLD_MS = 450;
const now = () => performance.now();

function startDrag() {
  if (dragging) return;
  dragging = true;
  send('d l');
  pad.classList.add('dragging');
}
function endDrag() {
  if (!dragging) return;
  dragging = false;
  send('u l');
  pad.classList.remove('dragging');
}
function cancelHold() { clearTimeout(holdTimer); holdTimer = 0; }

function moveBy(dx, dy, t) {
  const dt = Math.max(1, t - lastMoveT);
  lastMoveT = t;
  const speed = Math.hypot(dx, dy) / dt;             // px per ms
  const gain = cfg.sens * (1 + cfg.accel * Math.min(speed, 3));
  accX += dx * gain; accY += dy * gain;
  const ix = Math.trunc(accX), iy = Math.trunc(accY);
  if (ix || iy) { accX -= ix; accY -= iy; send(`m ${ix} ${iy}`); }
}

function scrollBy(dx, dy) {
  // Wheel units: 120 = one notch. Positive vertical = scroll up.
  const dir = cfg.natural ? 1 : -1;
  accV += dy * cfg.scroll * dir;
  accH += -dx * cfg.scroll * dir;
  const iv = Math.trunc(accV), ih = Math.trunc(accH);
  if (iv || ih) { accV -= iv; accH -= ih; send(`s ${iv} ${ih}`); }
}

pad.addEventListener('touchstart', (e) => {
  e.preventDefault();
  pad.classList.add('used');
  const t0 = now();
  for (const t of e.changedTouches) pts.set(t.identifier, { x: t.clientX, y: t.clientY });
  if (!g) {
    g = { start: t0, max: 0, travel: 0, dragCandidate: t0 - lastTapEnd < DRAG_WINDOW };
    accX = accY = accV = accH = 0;
    // Press and hold (without moving) also starts a drag.
    cancelHold();
    holdTimer = setTimeout(() => {
      holdTimer = 0;
      if (g && g.max === 1 && pts.size === 1 && g.travel < TAP_SLOP) startDrag();
    }, HOLD_MS);
  }
  g.max = Math.max(g.max, pts.size);
  if (g.max > 1) cancelHold();
  lastMoveT = t0;
}, { passive: false });

pad.addEventListener('touchmove', (e) => {
  e.preventDefault();
  if (!g) return;
  let sx = 0, sy = 0;
  for (const t of e.changedTouches) {
    const p = pts.get(t.identifier);
    if (!p) continue;
    sx += t.clientX - p.x; sy += t.clientY - p.y;
    p.x = t.clientX; p.y = t.clientY;
  }
  g.travel += g.max === 2 ? Math.hypot(sx / 2, sy / 2) : Math.hypot(sx, sy);
  if (g.travel >= TAP_SLOP) cancelHold();
  if (g.max === 1) {
    if (g.dragCandidate && g.travel > DRAG_START) startDrag();
    moveBy(sx, sy, now());
  } else if (g.max === 2 && pts.size === 2) {
    scrollBy(sx / 2, sy / 2);
  }
}, { passive: false });

function touchEnd(e) {
  e.preventDefault();
  for (const t of e.changedTouches) pts.delete(t.identifier);
  if (pts.size || !g) return;
  cancelHold();
  const t1 = now();
  const tap = t1 - g.start < TAP_MS && g.travel < TAP_SLOP;
  if (dragging) {
    endDrag();
  } else if (tap) {
    if (g.max === 1) { send('c l'); lastTapEnd = t1; }
    else if (g.max === 2) send('c r');
    else if (g.max === 3) send('c m');
    releaseSticky();
  }
  g = null;
}
pad.addEventListener('touchend', touchEnd, { passive: false });
pad.addEventListener('touchcancel', touchEnd, { passive: false });

// Mouse fallback so the page can be tried from a desktop browser: drag to move, click to click.
let mdown = null;
pad.addEventListener('mousedown', (e) => { mdown = { x: e.clientX, y: e.clientY, moved: 0 }; lastMoveT = e.timeStamp; });
window.addEventListener('mousemove', (e) => {
  if (!mdown) return;
  const dx = e.clientX - mdown.x, dy = e.clientY - mdown.y;
  mdown.x = e.clientX; mdown.y = e.clientY; mdown.moved += Math.hypot(dx, dy);
  moveBy(dx, dy, e.timeStamp);
});
window.addEventListener('mouseup', () => {
  if (mdown && mdown.moved < TAP_SLOP) { send('c l'); releaseSticky(); }
  mdown = null;
});
pad.addEventListener('wheel', (e) => { e.preventDefault(); send(`s ${Math.round(-e.deltaY)} ${Math.round(e.deltaX)}`); }, { passive: false });

// Stop iOS pinch-zoom and double-tap zoom anywhere on the page.
document.addEventListener('gesturestart', (e) => e.preventDefault());
document.addEventListener('dblclick', (e) => e.preventDefault());

// ---------- keyboard ----------
// The phone's own keyboard types into a hidden text box. We diff the box after every change and
// send backspaces + new text, so autocorrect, swipe typing, dictation and ". " shortcuts all land right.
// The box is pre-filled with spaces so Backspace still registers when "empty".
const kb = $('kb');
const SENTINEL = ' '.repeat(8);
let prev = SENTINEL, composing = false;

function resetKb() { kb.value = SENTINEL; prev = SENTINEL; kb.setSelectionRange(kb.value.length, kb.value.length); }

function syncKb() {
  const cur = kb.value;
  let i = 0;
  const n = Math.min(prev.length, cur.length);
  while (i < n && prev[i] === cur[i]) i++;
  // Don't split an emoji (surrogate pair) in half.
  if (i > 0 && /[\uD800-\uDBFF]/.test(cur[i - 1] || '')) i--;
  const del = [...prev.slice(i)].length;   // count characters, not UTF-16 units
  const add = cur.slice(i);
  if (!del && !add) return;
  if (del) send('b ' + del);
  if (add) send('t ' + add);
  prev = cur;
  const hadSticky = sticky.size > 0;
  releaseSticky();
  if (hadSticky || add.includes('\n') || cur.length < 3 || cur.length > 300) resetKb();
}

kb.addEventListener('compositionstart', () => { composing = true; });
kb.addEventListener('compositionend', () => { composing = false; syncKb(); });
kb.addEventListener('input', () => { if (!composing) syncKb(); });

function applyAutocap() {
  kb.setAttribute('autocapitalize', cfg.autocap ? 'sentences' : 'off');
  kb.setAttribute('autocorrect', 'on');
}

$('kbBtn').addEventListener('click', () => {
  if (document.activeElement === kb) { kb.blur(); return; }
  resetKb();
  kb.focus();   // must run inside the tap handler or iOS won't show the keyboard
});
kb.addEventListener('focus', () => $('kbBtn').classList.add('on'));
kb.addEventListener('blur', () => $('kbBtn').classList.remove('on'));

// Keep the layout above the on-screen keyboard.
function fitViewport() {
  const vv = window.visualViewport;
  if (!vv) return;
  const app = $('app');
  app.style.height = vv.height + 'px';
  app.style.top = vv.offsetTop + 'px';
}
if (window.visualViewport) {
  visualViewport.addEventListener('resize', fitViewport);
  visualViewport.addEventListener('scroll', fitViewport);
}

// ---------- remote (media) mode ----------
let mediaTimer = 0, volTouched = 0;
const fmtTime = (s) => { s = Math.max(0, Math.round(s)); const h = Math.floor(s / 3600), m = Math.floor(s / 60) % 60;
  return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(s % 60).padStart(2, '0'); };

function showMedia(st) {
  $('npTitle').textContent = st.title || (st.hasSession ? st.app || 'Playing' : 'Nothing playing');
  $('npArtist').textContent = st.title ? st.artist : '';
  $('npApp').textContent = st.title && st.app ? st.app : '';
  const hasTime = st.dur > 0;
  document.querySelector('.prog').classList.toggle('hidden', !hasTime);
  $('npPos').textContent = hasTime ? fmtTime(st.pos) : '';
  $('npDur').textContent = hasTime ? fmtTime(st.dur) : '';
  $('npBar').style.width = hasTime ? (100 * st.pos / st.dur).toFixed(2) + '%' : '0';
  $('playBtn').textContent = st.playing ? '⏸︎' : '▶︎';
  $('volMute').classList.toggle('on', st.muted);
  $('volMute').textContent = st.muted ? '🔇' : '🔈';
  // Don't fight the slider while a finger is on it.
  if (performance.now() - volTouched > 1500) { $('vol').value = st.vol; $('volOut').textContent = st.vol; }
}

// Screen modes: the touchpad (default), the remote, or the gamepad. Tapping a mode's button again goes back.
let mode = 'pad';
function setMode(m) {
  if (m === mode) m = 'pad';
  if (mode === 'gamepad') gpLeave();
  mode = m;
  document.body.classList.toggle('media', m === 'media');
  document.body.classList.toggle('gamepad', m === 'gamepad');
  $('mediaBtn').classList.toggle('on', m === 'media');
  $('gpBtn').classList.toggle('on', m === 'gamepad');
  clearInterval(mediaTimer);
  if (m !== 'pad') kb.blur();
  if (m === 'media') { send('mg'); mediaTimer = setInterval(() => send('mg'), 1000); }
}
$('mediaBtn').addEventListener('click', () => setMode('media'));
$('gpBtn').addEventListener('click', () => setMode('gamepad'));
document.querySelectorAll('[data-mc]').forEach((b) => b.addEventListener('click', () => {
  send('mc ' + b.dataset.mc);
  setTimeout(() => send('mg'), 250);
}));
$('vol').addEventListener('input', () => {
  volTouched = performance.now();
  $('volOut').textContent = $('vol').value;
  send('vs ' + $('vol').value);
});
$('volMute').addEventListener('click', () => { send('vm'); setTimeout(() => send('mg'), 150); });
document.querySelectorAll('[data-vstep]').forEach((b) => b.addEventListener('click', () => {
  const v = Math.max(0, Math.min(100, +$('vol').value + +b.dataset.vstep));
  volTouched = performance.now();
  $('vol').value = v; $('volOut').textContent = v;
  send('vs ' + v);
}));

// ---------- gamepad mode ----------
// One virtual Xbox controller on the PC. The whole state goes out in one frame whenever it changes:
// g <buttons> <lx> <ly> <rx> <ry> <lt> <rt>
const gp = { held: new Map(), sticks: { l: [0, 0], r: [0, 0] }, last: '', raf: 0, touches: new Map() };
const STICK_R = 55;   // px of thumb travel for full tilt

function gpState() {
  let b = 0, lt = 0, rt = 0;
  for (const el of gp.held.values()) {
    if (!el) continue;
    if (el.dataset.b) b |= +el.dataset.b;
    if (el.dataset.t === 'l') lt = 255;
    if (el.dataset.t === 'r') rt = 255;
  }
  const ax = (v) => Math.round(Math.max(-1, Math.min(1, v)) * 32767);
  const [lx, ly] = gp.sticks.l, [rx, ry] = gp.sticks.r;
  return `g ${b} ${ax(lx)} ${ax(-ly)} ${ax(rx)} ${ax(-ry)} ${lt} ${rt}`;
}
function gpFlush() {
  gp.raf = 0;
  const s = gpState();
  if (s !== gp.last) { gp.last = s; send(s); }
}
const gpQueue = () => { if (!gp.raf) gp.raf = requestAnimationFrame(gpFlush); };

function gpPaint() {
  document.querySelectorAll('#gp [data-b], #gp [data-t]').forEach((el) => el.classList.remove('on'));
  for (const el of gp.held.values()) if (el) el.classList.add('on');
}

function gpLeave() {
  gp.held.clear(); gp.touches.clear(); gp.sticks.l = [0, 0]; gp.sticks.r = [0, 0];
  document.querySelectorAll('#gp .stick').forEach(resetStick);
  gpPaint();
  gp.last = '';
  send('g0');   // unplug the controller on the PC
}

function resetStick(el) {
  el.classList.remove('active');
  for (const c of el.querySelectorAll('.base, .knob')) { c.style.left = '50%'; c.style.top = '50%'; }
}

const gpEl = $('gp');
const gpButtonAt = (x, y) => { const el = document.elementFromPoint(x, y); return el && el.closest('#gp [data-b], #gp [data-t]'); };

gpEl.addEventListener('pointerdown', (e) => {
  e.preventDefault();
  const stick = e.target.closest('.stick');
  if (stick) {
    // The stick centres wherever the thumb lands, so you never have to find it.
    const r = stick.getBoundingClientRect();
    const ox = e.clientX - r.left, oy = e.clientY - r.top;
    gp.touches.set(e.pointerId, { stick, which: stick.dataset.stick, ox, oy, rect: r });
    stick.classList.add('active');
    for (const c of stick.querySelectorAll('.base, .knob')) { c.style.left = ox + 'px'; c.style.top = oy + 'px'; }
  } else {
    gp.touches.set(e.pointerId, { button: true });
    gp.held.set(e.pointerId, gpButtonAt(e.clientX, e.clientY));
    gpPaint();
  }
  gpQueue();
});

gpEl.addEventListener('pointermove', (e) => {
  const t = gp.touches.get(e.pointerId);
  if (!t) return;
  e.preventDefault();
  if (t.stick) {
    let dx = e.clientX - t.rect.left - t.ox, dy = e.clientY - t.rect.top - t.oy;
    const d = Math.hypot(dx, dy);
    if (d > STICK_R) { dx *= STICK_R / d; dy *= STICK_R / d; }
    const knob = t.stick.querySelector('.knob');
    knob.style.left = t.ox + dx + 'px'; knob.style.top = t.oy + dy + 'px';
    gp.sticks[t.which] = [dx / STICK_R, dy / STICK_R];
  } else {
    // Sliding a thumb across the D-pad or A/B/X/Y moves to the button under it.
    const el = gpButtonAt(e.clientX, e.clientY);
    if (el !== gp.held.get(e.pointerId)) { gp.held.set(e.pointerId, el); gpPaint(); }
  }
  gpQueue();
});

function gpUp(e) {
  const t = gp.touches.get(e.pointerId);
  if (!t) return;
  gp.touches.delete(e.pointerId);
  if (t.stick) { gp.sticks[t.which] = [0, 0]; resetStick(t.stick); }
  else { gp.held.delete(e.pointerId); gpPaint(); }
  gpQueue();
}
gpEl.addEventListener('pointerup', gpUp);
gpEl.addEventListener('pointercancel', gpUp);
gpEl.addEventListener('lostpointercapture', gpUp);
gpEl.addEventListener('contextmenu', (e) => e.preventDefault());

// ---------- send text / clipboard ----------
let pcClip = '';
function showPcClip(text) {
  if (!text) return;
  const fresh = text !== pcClip;
  pcClip = text;
  const box = $('pcClip');
  box.textContent = text;
  box.classList.add('has');
  if (fresh && $('txtDlg').classList.contains('hidden')) $('txtBtn').classList.add('new');
}
function clipMsg(s) { $('clipMsg').textContent = s; if (s) setTimeout(() => { if ($('clipMsg').textContent === s) $('clipMsg').textContent = ''; }, 2500); }

// iPhone only allows the clipboard API on https pages; on plain http fall back to the old copy command.
async function copyToPhone(text) {
  try {
    if (navigator.clipboard && window.isSecureContext) { await navigator.clipboard.writeText(text); return true; }
  } catch { /* fall through */ }
  const t = document.createElement('textarea');
  t.value = text; t.setAttribute('readonly', '');
  t.style.cssText = 'position:fixed;top:0;left:0;opacity:0;font-size:16px';
  document.body.appendChild(t);
  t.select(); t.setSelectionRange(0, text.length);
  let ok = false;
  try { ok = document.execCommand('copy'); } catch { }
  t.remove();
  return ok;
}

function sendBox(cmd, done) {
  const text = $('txt').value;
  if (!text) { clipMsg('Type or paste something first.'); return; }
  send(cmd + ' ' + text);
  releaseSticky();
  clipMsg(done);
  if (cmd !== 'cs') { $('txt').value = ''; $('txtDlg').classList.add('hidden'); }
}
$('txtBtn').addEventListener('click', () => {
  kb.blur();
  $('txtBtn').classList.remove('new');
  $('txtDlg').classList.remove('hidden');
  send('cg');
});
$('txtClose').addEventListener('click', () => $('txtDlg').classList.add('hidden'));
$('txtPaste').addEventListener('click', () => sendBox('cp', `Pasted on the ${dev}.`));
$('txtType').addEventListener('click', () => sendBox('t', `Typed on the ${dev}.`));
$('txtCopy').addEventListener('click', () => sendBox('cs', `On the ${dev} clipboard. Press Ctrl+V there to paste.`));
// One tap: paste whatever is on this phone's clipboard. Phones only allow reading it on https pages,
// so on plain http hop to the server's https address (keeping the pairing) when it has one.
let httpsUrl = '';
let noteTimer = 0;
function note(s) {
  const t = $('toast');
  t.textContent = s;
  t.classList.add('show');
  clearTimeout(noteTimer);
  noteTimer = setTimeout(() => t.classList.remove('show'), 2000);
}
$('pasteBtn').addEventListener('click', async () => {
  if (navigator.clipboard && navigator.clipboard.readText && window.isSecureContext) {
    let text = '';
    try { text = await navigator.clipboard.readText(); } catch { note('Clipboard not allowed'); return; }
    if (!text) { note('Phone clipboard is empty'); return; }
    send('cp ' + text);
    releaseSticky();
    note(`Pasted on the ${dev}`);
    return;
  }
  if (httpsUrl) {
    const pin = localStorage.getItem('cp.pin');
    location.href = httpsUrl + (pin ? '#pin=' + pin : '');
    return;
  }
  $('txtBtn').click();
  clipMsg('One-tap paste needs HTTPS. Paste into the box instead.');
});
$('clipRefresh').addEventListener('click', () => { send('cg'); clipMsg('Refreshed.'); });
$('clipToBox').addEventListener('click', () => { if (pcClip) $('txt').value = pcClip; });
$('clipToPhone').addEventListener('click', async () => {
  if (!pcClip) { clipMsg(`Nothing on the ${dev} clipboard yet.`); return; }
  clipMsg(await copyToPhone(pcClip) ? 'Copied to this phone.' : 'Couldn\'t copy. Long-press the text above and copy it.');
});

// ---------- settings dialog ----------
function bindRange(id, key, fmt) {
  const el = $(id), out = $(id + 'Out');
  el.value = cfg[key]; out.textContent = fmt(cfg[key]);
  el.addEventListener('input', () => { cfg[key] = parseFloat(el.value); out.textContent = fmt(cfg[key]); saveCfg(); });
}
bindRange('sens', 'sens', (v) => v.toFixed(1) + '×');
bindRange('accel', 'accel', (v) => v.toFixed(2));
bindRange('scroll', 'scroll', (v) => v.toFixed(1));
$('invert').checked = cfg.natural;
$('invert').addEventListener('change', () => { cfg.natural = $('invert').checked; saveCfg(); });
$('autocap').checked = cfg.autocap;
$('autocap').addEventListener('change', () => { cfg.autocap = $('autocap').checked; saveCfg(); applyAutocap(); });
$('setBtn').addEventListener('click', () => $('setDlg').classList.remove('hidden'));
$('setClose').addEventListener('click', () => $('setDlg').classList.add('hidden'));
$('unpair').addEventListener('click', () => { localStorage.removeItem('cp.pin'); location.reload(); });

applyAutocap();
applyShortcutsVisible();
resetKb();
connect();
