// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. All rights reserved; see LICENSE in the repository root.

// The deck on the phone. It knows where tiles are and what they are called, never what they do:
// a touch sends the id of a tile. Every message in both directions is sealed; Secure/Seal.cs is
// the other half of the arithmetic and says why there is any on top of https.

import * as link from './link.js';

// Nobody else's page gets to put this one into a frame, under something else to touch.
if (top !== self) { document.documentElement.hidden = true; throw new Error('in a frame'); }

/** From the web, with the straight way to the PC. Otherwise the PC itself is showing this page, and is asked as any site is. */
const direct = document.documentElement.dataset.way === 'web';

const $ = id => document.getElementById(id);
const utf8 = new TextEncoder();
let words = {};

/** What was chosen for this phone. Read before anything is drawn, so that nothing flashes in another colour. */
const look = { theme: 'night', text: 'usual', names: true, moves: true, buzz: true, reach: false, pair: false, rest: false, follow: true, bar: true };
try {
  const kept = JSON.parse(localStorage.getItem('look') ?? '{}');
  for (const [key, usual] of Object.entries(look)) if (typeof kept[key] === typeof usual) look[key] = kept[key];
} catch { /* Then as it comes. */ }

/* ---- bytes ---- */

const hex = bytes => Array.from(new Uint8Array(bytes), b => b.toString(16).padStart(2, '0')).join('');
const unhex = text => Uint8Array.from(text.match(/../g) ?? [], b => parseInt(b, 16));
const join = (...parts) => {
  const all = new Uint8Array(parts.reduce((n, p) => n + p.length, 0));
  let at = 0;
  for (const part of parts) { all.set(part, at); at += part.length; }
  return all;
};
const random = count => crypto.getRandomValues(new Uint8Array(count));

/* ---- keys. None of them can be read back out, not even by this page ---- */

const hash = async bytes => hex(await crypto.subtle.digest('SHA-256', bytes));
const forDeriving = bytes => crypto.subtle.importKey('raw', bytes, 'HKDF', false, ['deriveBits']);
const forSealing = bytes => crypto.subtle.importKey('raw', bytes, { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
const derive = (key, salt, info) => crypto.subtle.deriveBits({ name: 'HKDF', hash: 'SHA-256', salt, info: utf8.encode(info) }, key, 256);
const seal = async (key, ...said) => hex(await crypto.subtle.sign('HMAC', key, utf8.encode(said.join('\n'))));

/* ---- what the phone remembers: which phone it is, and its key ---- */

const store = {
  open: () => new Promise((yes, no) => {
    const asked = indexedDB.open('islet-deck', 1);
    asked.onupgradeneeded = () => asked.result.createObjectStore('kept');
    asked.onsuccess = () => yes(asked.result);
    asked.onerror = () => no(asked.error);
    asked.onblocked = () => no(new Error('blocked'));
  }),
  async do(how, work) {
    const db = await this.open();
    try {
      return await new Promise((yes, no) => {
        const change = db.transaction('kept', how);
        const asked = work(change.objectStore('kept'));
        change.oncomplete = () => yes(asked.result);
        change.onabort = change.onerror = () => no(change.error);
      });
    } finally { db.close(); }
  },
  get: name => store.do('readonly', s => s.get(name)),
  put: (name, what) => store.do('readwrite', s => s.put(what, name)),
  remove: name => store.do('readwrite', s => s.delete(name)),
};

/** { id, sealing, deriving, place } once this phone is known to the PC. */
let me = null;

/** Where the PC is, on the straight way. What link.js calls a place. */
let place = null;

async function remember(what) { me = { ...me, ...what }; await store.put('me', me); }

/** The way in from anywhere, once the PC has said that this phone may: { room, key }. The key closes notes and does nothing else. */
let away = null;
async function mayComeFromAway() {
  if ((me?.room ?? null) === (away?.room ?? null)) return;
  const { room, deriving } = me;
  const key = room && await crypto.subtle.importKey('raw', await derive(deriving, utf8.encode('islet-deck'), 'away'), 'AES-GCM', false, ['encrypt', 'decrypt']);
  if (me?.deriving === deriving) away = room ? { room, key } : null;
}

/* ---- talking to the PC ---- */

const { Lost } = link;
class Impostor extends Error { }
class NotKnown extends Error { }
class Refused extends Error { constructor(status) { super(String(status)); this.status = status; } }

async function post(path, body, seal, wait, stop) {
  if (direct) {
    if (!place) throw new Lost();
    await mayComeFromAway();
    const line = await link.open(place, { away });
    return line.ask(path, typeof body === 'string' ? utf8.encode(body) : body, seal, { wait, stop, isLong: /^\/(part|piece|speed|copy|copied)\b/.test(path) });
  }
  const over = new AbortController();
  const timer = setTimeout(() => over.abort(), wait);
  const end = () => over.abort();
  stop?.addEventListener('abort', end);
  try {
    const answer = await fetch(path, { method: 'POST', body, headers: seal ? { 'X-Deck': seal } : {}, signal: over.signal, cache: 'no-store', credentials: 'omit', redirect: 'error' });
    return { status: answer.status, sealed: answer.headers.get('X-Deck'), bytes: await answer.arrayBuffer() };
  } catch { throw new Lost('silent'); }
  finally { clearTimeout(timer); stop?.removeEventListener('abort', end); }
}

const read = bytes => JSON.parse(new TextDecoder().decode(bytes));

/** { id, up, down, number } from the last greeting, or null. */
let session = null;
let greeting = null;

function greet() {
  return greeting ??= (async () => {
    const mine = random(16);
    const nonce = hex(mine);
    const { status, bytes } = await post('/hello', JSON.stringify({ phone: me.id, nonce, seal: await seal(me.sealing, 'hello phone', me.id, nonce) }), '', 10000);
    if (status === 401) throw new NotKnown();
    if (status !== 200) throw new Lost();
    const said = read(bytes);
    if (said.state !== 'ok') return said.state;
    if (said.seal !== await seal(me.sealing, 'hello pc', nonce, said.nonce, said.session)) throw new Impostor();
    const both = join(mine, unhex(said.nonce));
    session = {
      id: said.session, number: 0,
      up: await forSealing(await derive(me.deriving, both, 'session up')),
      down: await forSealing(await derive(me.deriving, both, 'session down')),
    };
    return 'ok';
  })().finally(() => { greeting = null; });
}

/**
 * Says one thing to the PC and gives back the bytes of its answer.
 * bodyHash and replyHash are for the speed test, which seals the asking and not the noise.
 */
async function ask(path, what, { wait = 10000, stop, bodyHash, replyHash } = {}) {
  const body = what instanceof Uint8Array ? what : utf8.encode(what === undefined ? '' : JSON.stringify(what));
  const hashed = bodyHash ?? await hash(body);

  // A second time only when the PC had forgotten the session, and then nothing was done the first time.
  for (let again = false; ; again = true) {
    if (!session) await greet();
    const now = session;
    if (!now) throw new NotKnown();
    const number = String(++now.number);
    const answer = await post(path, body, [now.id, number, hashed, await seal(now.up, 'ask', path, now.id, number, hashed)].join('.'), wait, stop);
    if (answer.status === 401 && !again) {
      if (session === now) session = null;
      continue;
    }
    if (answer.status === 401) throw new NotKnown();

    // Turned away before the seal was looked at: too many at once, or something broken on the way.
    if (!answer.sealed && answer.status !== 200) throw new Refused(answer.status);
    const proof = await seal(now.down, 'reply', now.id, number, String(answer.status), replyHash ?? await hash(answer.bytes));
    if (answer.sealed !== proof) throw new Impostor();
    if (answer.status !== 200) throw new Refused(answer.status);
    return answer.bytes;
  }
}

const tell = async (path, what, how) => read(await ask(path, what, how));

/* ---- which screen ---- */

let shown = null;
function show(name) {
  if (shown === 'touch' && name !== 'touch') leaveHand();
  if (shown === 'desk' && name !== 'desk') leaveDesk();
  const was = shown;
  shown = name;
  if (name !== 'bed' && was === 'bed') leaveBed();
  for (const screen of ['pair', 'asking', 'install', 'deck', 'more', 'touch', 'bed', 'paper-page', 'desk']) $(screen).hidden = screen !== name;
  if (name) $('wait').textContent = '';
  $('dim').hidden = true;
  restLater();
  keepAwake();
}

let quiet = 0;
function say(text, stays = 4000) {
  // Emptied first, so that a screen reader says the same words a second time.
  $('say').textContent = '';
  clearTimeout(quiet);
  requestAnimationFrame(() => { $('say').textContent = text; });
  quiet = setTimeout(() => { $('say').textContent = ''; }, stays);
}

/** What is known about why the PC does not answer. The rest is in the list of things to check. */
const whyLost = (e, usual = words.lost) => ({ offline: words.lostOffline, half: words.lostHalf, asleep: words.lostAsleep, no: words.lostNo, clock: words.lostClock, often: words.lostOften })[e?.why] ?? usual;

function lost(text, canLook) {
  $('check').hidden = !text || text === words.impostor;
  $('look').hidden = !canLook;
  if ($('lost-say').textContent === text && $('lost').hidden === !text) return;
  $('lost-say').textContent = text;
  $('lost').hidden = !text;
}

const sleep = ms => new Promise(yes => setTimeout(yes, ms));
const size = bytes => bytes < 1024 * 1024 ? Math.max(1, Math.round(bytes / 1024)) + ' KB' : bytes < 1024 ** 3 ? (bytes / 1024 ** 2).toFixed(1) + ' MB' : bytes < 1000 * 1024 ** 3 ? (bytes / 1024 ** 3).toFixed(1) + ' GB' : (bytes / 1024 ** 4).toFixed(1) + ' TB';

/** Touch once, then again after a moment. For what cannot be undone, and for whoever cannot press and hold. */
const asked = new WeakMap();
function twice(element) {
  const since = performance.now() - (asked.get(element) ?? -1e9);
  if (since > 600 && since < 3000) { asked.delete(element); return true; }
  if (since >= 3000) asked.set(element, performance.now());
  return false;
}

/* ---- the first time ---- */

// Nought and O, one and I and L: nobody should have to tell them apart.
const tidy = code => code.toUpperCase().replace(/[^0-9A-Z]/g, '').replace(/O/g, '0').replace(/[IL]/g, '1');

async function ownName() {
  if (/iPhone/.test(navigator.userAgent)) return 'iPhone';
  if (/iPad/.test(navigator.userAgent) || (/Macintosh/.test(navigator.userAgent) && navigator.maxTouchPoints > 1)) return 'iPad';
  try {
    const { model } = await navigator.userAgentData.getHighEntropyValues(['model']);
    if (model) return model;
  } catch { /* not in this browser */ }
  return /Android/.test(navigator.userAgent) ? 'Android' : 'Browser';
}

/** The code is not said before there is a line, so that ringing again does not use it up. */
async function reach(patience = 25000) {
  const until = performance.now() + patience;
  while (true) {
    try { return await link.open(place); } catch (e) {
      if (performance.now() > until) throw e;
      await sleep(300);
    }
  }
}

let isPairing = false;
async function pair(code) {
  const isMove = code.length > 12;
  if (direct) { show(null); $('wait').textContent = words.connecting; }
  $('pair-say').textContent = '';
  $('pair-lost').hidden = true;
  const invitedTo = place;
  isPairing = $('connect').disabled = true;
  try {
    // Before the code is used up: can this browser keep a key at all?
    try { await store.put('try', await forSealing(random(32))); await store.remove('try'); } catch { return problem('noStore'); }

    const name = $('name').value.trim() || await ownName();
    const mine = await crypto.subtle.generateKey({ name: 'ECDH', namedCurve: 'P-256' }, false, ['deriveBits']);
    const own = new Uint8Array(await crypto.subtle.exportKey('raw', mine.publicKey));
    const vouch = await forSealing(await derive(await forDeriving(utf8.encode(code)), utf8.encode('islet-deck'), 'code'));
    if (direct) await reach();
    const { status, bytes } = await post('/pair', JSON.stringify({ name, public: hex(own), seal: await seal(vouch, 'pair phone', hex(own), name) }), '', 10000);
    if (status !== 200) return problem(status === 409 ? 'busy' : status === 413 ? 'full' : status === 403 ? 'wrongCode' : 'lost');

    // Only the PC that made the code can say this. Something in between cannot put in a key of its own.
    const said = read(bytes);
    if (said.seal !== await seal(vouch, 'pair pc', hex(own), said.public, said.phone)) return problem('impostor');
    const theirs = unhex(said.public);
    const key = await crypto.subtle.importKey('raw', theirs, { name: 'ECDH', namedCurve: 'P-256' }, false, []);
    const shared = await crypto.subtle.deriveBits({ name: 'ECDH', public: key }, mine.privateKey, 256);
    const raw = await derive(await forDeriving(shared), join(own, theirs), 'phone ' + said.phone);
    const now = { id: said.phone, sealing: await forSealing(raw), deriving: await forDeriving(raw), place };

    const four = new DataView(await crypto.subtle.sign('HMAC', now.sealing, utf8.encode('digits'))).getUint32(0) % 10000;
    $('digits').textContent = String(four).padStart(4, '0');
    if (!isMove) show('asking');
    else $('wait').textContent = words.connecting;

    const before = me;
    me = now;
    session = null;
    for (let tries = 0; ; ) {
      try {
        const state = await greet();
        if (state === 'ok') break;
        if (state === 'refused') { me = before; return problem('refused'); }
        tries = 0;
      } catch (e) {
        if (e instanceof Impostor) { me = before; return problem('impostor'); }
        // Nobody answered on the PC in time, or it went away.
        if (e instanceof NotKnown || ++tries > 20) { me = before; return problem(e instanceof NotKnown ? 'refused' : 'lost'); }
      }
      await sleep(700);
    }
    if (before?.place && before.place.fingerprint !== now.place?.fingerprint) {
      // Another PC. The one there was stays, and can be gone back to.
      await putAside((await store.get('pcs').catch(() => null) ?? []).filter(o => o.me.place?.fingerprint !== now.place?.fingerprint), before);
      deck = null;
      version = layout = 0;
    }
    await store.put('me', now);
    offersApp = direct && !isApp;
    start();
  } catch (e) {
    problem(e instanceof Lost ? 'lost' : 'failed', e);
  } finally { isPairing = $('connect').disabled = false; }

  function problem(which, e) {
    if (direct && place !== me?.place) { place = me?.place ?? null; link.hangUp(); }
    $('pair-say').textContent = which === 'lost' ? whyLost(e, direct ? words.lostPair : words.lost) : words[which];

    // It may only be the Wi-Fi, and then the same picture is still good.
    $('pair-lost').hidden = which !== 'lost';
    $('pair-again').onclick = () => { if (direct) place = invitedTo; pair(code); };
    if (shown !== 'pair') show('pair');
  }
}

/* ---- hearing what is new ---- */

let deck = null;
let layout = 0;
let version = 0;
let values = {};
let fileCount = 0;
let listening = null;

const seen = () => document.visibilityState === 'visible';

function start() {
  show(deck ? 'deck' : null);
  if (!deck) $('wait').textContent = words.connecting;
  follow();
}

let lostSince = 0;
let sayLater = 0;
let searchedAt = 0;
async function follow() {
  // One at a time. A phone that wakes up drops the old question, whose answer may never come.
  listening?.abort();
  const mine = listening = new AbortController();
  let wait = 500;
  while (!mine.signal.aborted && me) {
    try {
      const news = await tell('/state', { has: version, layout }, { wait: 40000, stop: mine.signal });
      if (mine.signal.aborted) return;
      wait = 500;
      lostSince = searchedAt = 0;
      lost('');
      take(news);
      if (direct && session && toldBy !== session.id) await learnWhere(mine.signal);
    } catch (e) {
      if (mine.signal.aborted) return;
      if (e instanceof NotKnown) return forgotten();
      session = null;
      if (!seen()) return;

      // A line that broke is up again in a moment, mostly, and then there is nothing to say. But said
      // at once and not hidden: somebody is in between, or this is another PC at the old address.
      const isBad = e instanceof Impostor;
      lostSince ||= Date.now();
      clearTimeout(sayLater);
      const rest = isBad ? 0 : 2500 - (Date.now() - lostSince);
      const sayIt = () => { if (listening === mine && lostSince) lost(isBad ? words.impostor : whyLost(e), direct && !isBad); };
      if (rest <= 0) sayIt(); else sayLater = setTimeout(sayIt, rest);

      // A router gives a PC that was away for a moment another address. Ten seconds are for the PC
      // to come back to the old one, and no more than one search in two minutes while it is away.
      if (direct && !isBad && !link.isAway() && Date.now() - lostSince > 10000 && Date.now() - searchedAt > 120000) {
        searchedAt = Date.now();
        await search();
        continue;
      }
      await sleep(wait);
      wait = Math.min(wait * 1.6, 2500);
    }
  }
}

/** After each greeting: where the PC is now, for the day it is somewhere else. Newest first, and the old ones stay for a while. */
let toldBy = null;
async function learnWhere(stop) {
  const { id } = session;
  const { addresses, port, name } = await tell('/where', {}, { stop });
  toldBy = id;

  // It may speak another language than the phone. That is its owner's choice, here as well.
  const { status, bytes } = await post('/words', '', '', 10000, stop);
  if (status === 200) {
    const said = read(bytes);
    const now = withTheirs(words, said);
    if (Object.entries(now).some(([k, v]) => words[k] !== v)) {
      words = now;
      label();
      if (deck) draw();
    }
    await store.put('words', said);
  }

  // On a network it does not use, the PC can only be reached from away and has no address to give.
  // The one it has at home is still right.
  if (!port || !addresses.length) return;
  const all = [...new Set([...addresses.filter(link.isAddress), ...place.addresses])].slice(0, 8);
  if (all.join() === place.addresses.join() && port === place.port && name === place.name) return;
  place = { ...place, addresses: all, port, name };
  await remember({ place });
}

/** Whether it is there under another address of the networks it was last seen in. */
async function search() {
  $('look').disabled = true;
  $('look').textContent = words.looking;
  try { await link.look(place, { away }); return true; } catch { return false; } finally {
    $('look').disabled = false;
    $('look').textContent = words.look;
  }
}

$('look').onclick = async () => {
  listening?.abort();
  if (!await search()) say(words.lookNot);
  follow();
};

function forgotten() {
  // The key stays until there is another. Anything that answers at this address can say
  // "I do not know you", and that alone must not be able to make the phone forget its PC.
  listening?.abort();
  lost('');

  // The picture was scanned again, and the PC does not know the old key: then as a new phone.
  if (codeLeft) { const code = codeLeft; codeLeft = ''; $('pair-say').textContent = ''; return void pair(code); }
  show('pair');
  $('pair-say').textContent = gave ? words.inApp : words.removed;
  if (gave) handOver('');
}

/** How far the PC's clock is ahead of this one, in milliseconds. Null with an Islet from before, which says nothing of the kind. */
let ahead = null;

/** What this one phone may do, as the PC said last. All of it is asked again there. */
let may = {};
const warned = new Set();
let copiedTimes = 0;

let saidAway = false;

/** Another number each time what the PC puts out has changed. One taken away and another put there is the same count. */
let filesTurn = 0;
function take(news) {
  // Kept for the day it is somewhere else. A page the PC shows by itself could not use it.
  if (direct && (news.room ?? null) !== (me.room ?? null)) void remember({ room: news.room ?? null });
  if (!!news.away !== saidAway) { saidAway = !!news.away; if (saidAway) say(words.fromAway); }
  const newFiles = news.files !== fileCount || (news.put ?? 0) !== filesTurn;
  filesTurn = news.put ?? 0;
  ({ version, values, files: fileCount } = news);
  ahead = news.now ? news.now - Date.now() : null;
  $('tab-pc').hidden = ahead === null;
  if (news.deck) {
    ({ deck, layout } = news);
    document.title = deck.pc;
    if (shown === 'bed') show('deck');
    draw();
  }
  refresh();
  followPc(news.front ?? null);
  $('badge').hidden = !fileCount;
  $('badge').textContent = fileCount;
  $('share').hidden = !!news.guest;
  $('share').ariaLabel = fileCount ? `${words.tabShare}, ${fileCount}` : words.tabShare;
  $('send-to').textContent = fill(words.sendTo, deck?.pc ?? '');
  $('send').hidden = $('tools').hidden = !news.receives;
  $('no-send').hidden = news.receives;

  // An Islet from before says nothing about it, and has nothing of the kind.
  $('texts-too').hidden = !news.copies && !news.receives;
  $('clip-put').hidden = !news.copies;
  $('note-send').hidden = !news.receives;
  $('clip-yes').hidden = !news.copies;
  $('clip-no').hidden = news.copies !== false;
  $('clip-get').hidden = !news.offers;
  $('clip-off').hidden = !news.copies || !!news.offers;
  if (!news.offers) showCopied('');
  $('hand').hidden = news.controls === undefined;
  $('hand-yes').hidden = !news.controls;
  $('hand-no').hidden = !!news.controls;
  const couldNear = may.near;
  may = { guest: !!news.guest, edits: !!news.edits, copies: !!news.copies, controls: !!news.controls, receives: news.receives, finger: news.finger ?? null, fingers: !!news.fingers, near: !!news.near, away: !!news.away };
  $('near-switch').hidden = !may.near;
  if (shown === 'touch' && may.near !== couldNear) void watchNear();
  $('eye').hidden = news.sees === undefined;
  $('eye-yes').hidden = !news.sees;
  $('eye-no').hidden = !!news.sees;
  $('eye-only').hidden = !!news.controls;
  if (shown === 'desk' && !news.sees) { show('more'); say(words.deskEnded); }
  $('tab-share').hidden = may.guest;
  $('tab-control').hidden = may.guest;
  $('tab-pc').hidden ||= may.guest;
  drawSafe();
  for (const one of news.warned ?? []) if (!warned.has(one.id)) { warned.add(one.id); say(one.say, 12000); buzz([60, 60, 60]); }
  ringing(!!news.ring);
  if (news.copied && news.copied !== copiedTimes) { if (copiedTimes) freshCopy(); copiedTimes = news.copied; }
  if (shown === 'more' && $('tab-' + tab).hidden) pick(tab);
  if (shown === 'touch' && !news.controls) { show('more'); say(words.handEnded); }
  if (shown === null) { if (offersApp) offer(); else show('deck'); }
  if (hasShared && shown === 'deck') takeShared();
  offersApp = false;
  codeLeft = '';
  if (!may.guest && (newFiles || (shown === 'more' && performance.now() - filesAt > 5000))) listFiles();
}

/**
 * To the page that is for what somebody does on the PC now. Only when that changes: whoever
 * swipes away from it stays where they went. And never from under an open list or a question.
 */
let front = null;
function followPc(now) {
  const isNew = now !== front;
  front = now;
  if (!isNew || !now || !look.follow || !deck || shown !== 'deck' || asking || sheet || !$('about').hidden || now === (folder ?? page)) return;
  if (deck.pages.some(p => p.id === now)) open(now, false);
}

/** While a phone is being added, the place there is may be one of another PC than the key. */
const follows = () => me && !isPairing && shown !== 'pair' && shown !== 'asking';

let hiddenAt = 0;
document.addEventListener('visibilitychange', () => {
  if (!seen()) { hiddenAt = Date.now(); return; }
  if (!follows()) return;

  // Nothing tells a phone that slept whether its line still stands. A new one is up sooner than an old one is found dead.
  if (Date.now() - hiddenAt > 5000) { lostSince = 0; if (direct) link.hangUp(); }
  follow();
  keepAwake();
});

/** The phone has another network than before, so what goes through the old one is dead, whether it knows that or not. */
function anew() {
  if (!follows() || !seen()) return;
  lostSince = 0;
  if (direct) link.hangUp();
  follow();
}
addEventListener('online', anew);
addEventListener('pageshow', e => { if (e.persisted) anew(); });
let network = navigator.connection?.type;
navigator.connection?.addEventListener?.('change', () => {
  const now = navigator.connection.type;
  if (now === network) return;
  network = now;
  if (now === 'wifi' || now === 'ethernet') anew();
});

/* ---- drawing the deck ---- */

const SVG = 'http://www.w3.org/2000/svg';
const views = new Map();
let folder = null;
let page = null;
let turned = null;

const make = (name, className, text) => {
  const made = document.createElement(name);
  if (className) made.className = className;
  if (text !== undefined) made.textContent = text;
  return made;
};

function lines(d) {
  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('aria-hidden', 'true');
  const path = document.createElementNS(SVG, 'path');
  path.setAttribute('d', d);
  svg.append(path);
  return svg;
}

/** How many pages are side by side: two on a tablet, for whoever wants that, and one on a phone. */
const across = () => look.pair && !folder && $('pages').clientWidth >= 760 && deck?.pages.filter(p => !p.folder).length > 1 ? 2 : 1;
const step = () => $('pages').clientWidth / across();
const wide = () => step() > $('pages').clientHeight;

/** All there is on this phone, the quick menu with the rest. An Islet from before has none, nor does a guest. */
const everywhere = () => [...deck?.pages ?? [], ...deck?.quick ? [deck.quick] : []];

function refresh() { for (const [id, show] of views) show(values[id.replace('bar ', '')]); }

function draw() {
  const pages = deck.pages.filter(p => !p.folder);
  if (folder && !deck.pages.some(p => p.id === folder && p.folder)) folder = null;
  const now = folder ? deck.pages.filter(p => p.id === folder) : pages;
  const kept = document.activeElement?.closest?.('[data-tile]')?.dataset.tile;
  const within = document.activeElement?.closest?.('#quick, #bar') ?? $('pages');

  views.clear();
  $('pages').style.setProperty('--across', across());
  turned = wide();
  $('pages').replaceChildren(...now.map(drawPage));
  $('dots').replaceChildren(...(now.length > 1 ? now.map((p, i) => {
    const dot = make('button');
    dot.type = 'button';
    dot.ariaLabel = p.name || `${i + 1}`;
    dot.onclick = () => go(i, true);
    return dot;
  }) : []));
  drawQuick();
  $('back').hidden = !folder;
  $('list').hidden = deck.pages.length < 2;
  if (!$('all').hidden) closeSheet();
  $('ask-what').hidden = !deck.pages.some(p => p.tiles.some(t => t.about));
  if (!$('about').hidden) closeAbout();
  if (asking) wonder(true);
  ticking();
  beat();
  const at = Math.max(0, now.findIndex(p => p.id === page));
  go(at, false);
  focusOn(kept, within);
}

/** On a tile, or on the first thing in it that can have it. */
function focusOn(id, within = $('pages')) {
  const tile = id && within.querySelector(`[data-tile="${CSS.escape(id)}"]`);
  if (tile) (tile.matches('button, [tabindex]') ? tile : tile.querySelector('button, input'))?.focus({ preventScroll: true });
}

const current = () => folder ? deck.pages.filter(p => p.id === folder) : deck.pages.filter(p => !p.folder);

function go(index, smoothly) {
  const box = $('pages');
  box.scrollTo({ left: index * step(), behavior: smoothly ? 'auto' : 'instant' });
  arrived(index);
}

function arrived(index) {
  const now = current();
  const here = now[index];
  if (!here) return;
  if (!folder) page = here.id;
  $('title').textContent = here.name || deck.pc;
  [...$('pages').children].forEach((p, i) => { p.inert = i < index && index <= now.length - across() || i >= index + across(); });
  [...$('dots').children].forEach((d, i) => i === index ? d.setAttribute('aria-current', 'page') : d.removeAttribute('aria-current'));
}

let scrolling = 0;
$('pages').addEventListener('scroll', () => {
  cancelAnimationFrame(scrolling);
  scrolling = requestAnimationFrame(() => { if (deck) arrived(Math.round($('pages').scrollLeft / Math.max(1, step()))); });
}, { passive: true });

new ResizeObserver(() => {
  if (!deck || !$('pages').clientWidth) return;
  if (wide() !== turned || $('pages').style.getPropertyValue('--across') !== String(across())) return draw();
  go(Math.max(0, current().findIndex(p => p.id === (folder ?? page))), false);
}).observe($('pages'));

/* ---- the quick menu ---- */

/** What one touch is enough for. A slider needs more room than the bar has. */
const ROUND = ['button', 'microphone', 'camera', 'mute', 'play', 'next', 'previous', 'page', 'list'];

function drawQuick() {
  const tiles = [...deck.quick?.tiles ?? []].sort((a, b) => a.y - b.y || a.x - b.x);
  $('bar-row').hidden = !tiles.length;
  if (!tiles.length) {
    if (sheet === $('quick')) closeSheet();
    $('bar').hidden = $('quick-open').hidden = true;
    return;
  }

  const more = make('button', 'round more');
  more.type = 'button';
  more.setAttribute('aria-haspopup', 'dialog');
  const sign = make('span', 'face');
  sign.append(lines('M6 15l6-6l6 6'));
  more.append(sign, make('span', 'label', words.quickMore));
  more.onclick = openQuick;
  $('bar').replaceChildren(...tiles.filter(t => ROUND.includes(t.kind)).slice(0, 4).map(drawRound), more);

  const grid = $('quick-tiles');
  grid.style.gridTemplateColumns = `repeat(${deck.quick.columns}, minmax(0, 1fr))`;
  grid.replaceChildren(...tiles.map(t => {
    const tile = drawTile(t, t.w, t.h);
    tile.dataset.tile = t.id;
    tile.style.gridArea = `${t.y + 1} / ${t.x + 1} / span ${t.h} / span ${t.w}`;
    paint(tile, t);
    return tile;
  }));
  showBar();
}

function showBar() {
  const has = !!deck?.quick?.tiles.length;
  $('bar').hidden = !has || !look.bar;
  $('quick-open').hidden = !has || look.bar;
  $('quick-bar').textContent = look.bar ? words.barHide : words.barShow;
}

/** One of the bar: a round sign with its name under it, and red for a microphone or a camera that is off. */
function drawRound(t) {
  const button = make('button', 'round');
  button.type = 'button';
  button.dataset.tile = t.id;
  button.append(face(t), make('span', 'label', t.label));
  button.ariaLabel = t.label;
  if (t.about) button.setAttribute('aria-description', [t.hold ? words.holdSpoken : '', t.about].filter(Boolean).join('. '));
  paint(button, t);
  const switches = ['microphone', 'camera', 'mute'].includes(t.kind);
  if (switches || t.kind === 'button' || t.kind === 'play') {
    const show = r => {
      button.classList.toggle('off', !!r?.off);
      button.classList.toggle(switches ? 'silent' : 'open', !!r?.on);
      if (!switches) return;
      button.ariaPressed = String(!!r?.on);
      button.ariaLabel = [t.label, r?.t].filter(Boolean).join(', ');
      cross(button, t, !!r?.on);
    };
    views.set('bar ' + t.id, show);
    show(values[t.id]);
  }
  if (t.kind === 'list') presses(button, t, () => openChoice(t));
  else if (t.kind === 'page') presses(button, t, () => open(t.goes));
  else presses(button, { ...t, swipe: false });    // Up over the bar is for the menu.
  return button;
}

/** A line through the sign: red alone says nothing to whoever does not see red. */
function cross(element, t, isOff) {
  if (t.kind !== 'mute') element.querySelector('.face path')?.setAttribute('d', t.lines + (isOff ? ' M4 4l16 16' : ''));
}

const openQuick = () => openSheet('quick', $('quick-name'));
$('quick-open').onclick = openQuick;
$('quick-close').onclick = () => closeSheet();
$('quick-bar').onclick = () => { closeSheet(); change({ bar: !look.bar }); ($('bar').hidden ? $('quick-open') : $('bar').lastElementChild).focus(); };
$('quick').addEventListener('click', e => { if (e.target === $('quick')) closeSheet(); });
$('quick').addEventListener('keydown', e => { if (e.key === 'Escape') closeSheet(); });

/** A finger that goes up or down over it. What it was put down on is then not pressed. */
function pulls(element, up, down) {
  let from = null;
  let gone = false;
  element.addEventListener('pointerdown', e => { gone = false; from = e.isPrimary && !e.button ? [e.clientX, e.clientY] : null; });
  element.addEventListener('pointermove', e => {
    const far = from ? e.clientY - from[1] : 0;
    if (Math.abs(far) < 28 || Math.abs(e.clientX - from[0]) > Math.abs(far) || !(far < 0 ? up : down)) return;
    from = null;
    gone = true;
    (far < 0 ? up : down)();
  });

  // It may be hidden by then, and hears nothing of the finger. The press that could follow comes at once or not at all.
  for (const over of ['pointerup', 'pointercancel']) addEventListener(over, () => { from = null; if (gone) setTimeout(() => { gone = false; }, 50); });
  element.addEventListener('click', e => { if (gone) { gone = false; e.stopPropagation(); e.preventDefault(); } }, true);
}
pulls($('bar'), openQuick, () => { change({ bar: false }); say(words.barGone, 5000); });
pulls($('quick-head'), null, () => closeSheet());
$('quick-head').addEventListener('pointerdown', e => $('quick-head').setPointerCapture(e.pointerId));

function drawPage(p) {
  const box = make('section', 'page');
  box.ariaLabel = p.name;
  if (!p.tiles.length) { box.append(make('p', 'empty', words.empty)); return box; }

  // A deck of four by three held upright is one of three by four: the same tiles, turned
  // over the corner, so none of them gets small.
  const turn = p.columns !== p.rows && (p.columns > p.rows) !== turned;
  const [columns, rows] = turn ? [p.rows, p.columns] : [p.columns, p.rows];
  const grid = make('div', 'grid');
  grid.style.gridTemplateColumns = `repeat(${columns}, minmax(0, 1fr))`;
  grid.style.gridTemplateRows = `repeat(${rows}, minmax(0, 1fr))`;
  const placed = p.tiles.map(t => turn ? { t, x: t.y, y: t.x, w: t.h, h: t.w } : { t, x: t.x, y: t.y, w: t.w, h: t.h });

  // In the order they are read in, which is the order a screen reader goes through them.
  placed.sort((a, b) => a.y - b.y || a.x - b.x);
  for (const { t, x, y, w, h } of placed) {
    const tile = drawTile(t, w, h);
    tile.dataset.tile = t.id;
    tile.style.gridArea = `${y + 1} / ${x + 1} / span ${h} / span ${w}`;
    paint(tile, t);
    grid.append(tile);
  }
  box.append(grid);
  return box;
}

/** What the PC calls the colour of a tile nobody gave one: then it is the theme's own. */
const PLAIN = '#2A2833';
function paint(element, t) {
  element.classList.toggle('plain', t.colour === PLAIN);
  if (t.colour === PLAIN) element.style.removeProperty('--c');
  else element.style.setProperty('--c', t.colour);
}

/** The first of a moving picture, for whoever wants nothing to move. */
function stopped(image) {
  const still = make('canvas');
  still.width = image.naturalWidth;
  still.height = image.naturalHeight;
  still.getContext('2d').drawImage(image, 0, 0);
  image.src = still.toDataURL();
}

function face(t) {
  const box = make('span', 'face');
  box.ariaHidden = 'true';
  const picture = t.picture && deck.pictures[t.picture];
  if (picture) {
    const image = make('img');
    image.src = 'data:image/png;base64,' + picture;
    image.alt = '';
    image.draggable = false;
    if (!look.moves || matchMedia('(prefers-reduced-motion: reduce)').matches) image.addEventListener('load', () => stopped(image), { once: true });
    box.append(image);
  } else if (t.text) box.append(make('span', '', t.text));
  else if (t.lines) box.append(lines(t.lines));
  return box;
}

function drawTile(t, w, h) {
  if (t.kind === 'volume' || t.kind === 'brightness') return drawSlider(t, w, h);
  if (t.kind === 'knob') return drawKnob(t);
  if (t.kind === 'playing') return drawSong(t);
  if (t.kind === 'timer' || t.kind === 'stopwatch') return drawTimer(t, w, h);
  if (t.kind === 'sleep') return drawSleep(t, w, h);
  if (t.kind === 'countdown') return drawCountdown(t, w, h);
  const isShown = ['clock', 'processor', 'memory', 'battery'].includes(t.kind);

  // A reading leads to all of them. The clock leads nowhere, nor does anything with an Islet from before.
  const leads = isShown && t.kind !== 'clock' && ahead !== null;
  const tile = make(isShown && !leads ? 'div' : 'button', 'tile' + (w >= 2 * h ? ' wide' : ''));
  const text = make('span', 'words');

  if (isShown) {
    const big = make('span', 'big');
    const small = make('span', 'small');
    text.append(big, small);
    tile.append(text);
    if (leads) {
      tile.type = 'button';
      tile.onclick = () => openMore('pc');
    } else tile.setAttribute('role', 'group');
    tile.ariaLabel = t.label;
    if (t.kind === 'clock') {
      views.set(t.id, () => {
        const now = new Date();
        big.textContent = now.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
        small.textContent = now.toLocaleDateString(words.lang, { weekday: 'short', day: 'numeric', month: 'short' });
      });
      minutes();
    } else {
      const bar = make('span', 'fill');
      bar.append(make('i'));
      tile.append(bar);
      views.set(t.id, r => {
        big.textContent = r?.t ?? '–';
        big.className = r?.off ? 'small' : 'big';
        small.textContent = r?.s ?? t.label;
        if (leads) tile.ariaLabel = [t.label, r?.t, r?.s].filter(Boolean).join(', ');
        tile.classList.toggle('off', !!r?.off);
        tile.style.setProperty('--v', r?.v ?? 0);
      });
    }
    views.get(t.id)(values[t.id]);
    return tile;
  }

  tile.type = 'button';
  const label = make('span', 'label', t.text === t.label ? '' : t.label);
  if (!label.textContent) tile.ariaLabel = t.label;
  text.append(label);
  if (t.noted && w > 1) {
    const note = make('span', 'small note', t.about);
    note.ariaHidden = 'true';
    text.append(note);
  }
  tile.append(face(t), text);
  if (t.hold || t.waits) {
    const mark = make('span', 'mark');
    mark.ariaHidden = 'true';
    tile.append(mark);
  }
  const about = [t.waits ? words.waits : t.hold ? words.holdSpoken : '', t.about].filter(Boolean).join('. ');
  if (about) tile.setAttribute('aria-description', about);

  if (t.kind === 'mute' || t.kind === 'play') {
    views.set(t.id, r => {
      tile.classList.toggle('on', !!r?.on);
      tile.classList.toggle('off', !!r?.off);
      tile.classList.toggle('plays', t.kind === 'play' && !!r?.on);
      if (t.kind === 'mute') tile.ariaPressed = String(!!r?.on);
    });
  }
  views.get(t.id)?.(values[t.id]);

  // The light of a button whose app is open, and the red one of a microphone nobody hears.
  if (t.kind === 'button') views.set(t.id, r => tile.classList.toggle('open', !!r?.on));
  if (t.kind === 'microphone' || t.kind === 'camera') views.set(t.id, r => {
    cross(tile, t, !!r?.on);
    tile.classList.toggle('silent', !!r?.on);
    tile.classList.toggle('off', !!r?.off);
    tile.ariaPressed = String(!!r?.on);
    label.textContent = r?.on || r?.off ? r.t : t.label;
    tile.ariaLabel = [t.label, r?.t].filter(Boolean).join(', ');
  });
  views.get(t.id)?.(values[t.id]);

  if (t.kind === 'list') presses(tile, t, () => openChoice(t));
  else if (t.kind === 'page') presses(tile, t, () => open(t.goes));
  else presses(tile, t);
  return tile;
}

/** Which way the next page comes: into a folder, or out of it. */
function comes(how) {
  const box = $('pages');
  box.classList.remove('into', 'out');
  box.classList.add(how);
  setTimeout(() => box.classList.remove(how), 350);
}

function open(id, focuses = true) {
  const to = deck.pages.find(p => p.id === id);
  if (!to) return;
  if (sheet === $('quick')) closeSheet();
  comes('into');
  if (to.folder) {
    folder = to.id;
    draw();
  } else {
    folder = null;
    page = to.id;
    draw();
  }
  if (focuses) $('title').focus({ preventScroll: true });
}

$('back').onclick = () => { folder = null; comes('out'); draw(); $('title').focus({ preventScroll: true }); };

let minute = 0;
function minutes() {
  clearTimeout(minute);
  minute = setTimeout(() => {
    for (const p of everywhere()) for (const t of p.tiles) if (t.kind === 'clock' || t.kind === 'countdown') views.get(t.id)?.();
    if (seen()) minutes();
  }, 60000 - Date.now() % 60000 + 20);
}
document.addEventListener('visibilitychange', () => { if (seen() && everywhere().some(p => p.tiles.some(t => t.kind === 'clock' || t.kind === 'countdown'))) { minutes(); refresh(); } });

/* ---- touching ---- */

/** @param long What a finger that stays does, where that is not the question what the button is for. */
function presses(tile, t, act = () => void press(tile, t, false), long = null) {
  let timer = 0;
  let held = false;
  let from = null;
  let up = null;
  let second = 0;
  const let_go = () => { clearTimeout(timer); tile.classList.remove('holding'); from = null; };

  // A finger that goes up over it. The pages still go sideways under it, and nothing goes up or down there.
  if (t.swipe) {
    tile.classList.add('swipes');
    tile.addEventListener('pointerdown', e => { up = e.isPrimary && !e.button ? [e.clientX, e.clientY] : null; });
    tile.addEventListener('pointermove', e => {
      if (!up || up[1] - e.clientY < 34 || Math.abs(e.clientX - up[0]) > 34) return;
      up = null;
      held = true;
      let_go();
      press(tile, t, false, 'swipe');
    });
    for (const over of ['pointerup', 'pointercancel']) tile.addEventListener(over, () => { up = null; });
  }

  // One that does something at a touch says what, to a finger that stays.
  if (!t.hold && (t.about || long)) {
    tile.addEventListener('pointerdown', e => {
      if (!e.isPrimary || e.button) return;
      held = false;
      from = [e.clientX, e.clientY];
      timer = setTimeout(() => { held = true; let_go(); buzz(15); if (long) long(); else openAbout(t, tile); }, 550);
    });
  }

  if (t.hold) {
    tile.addEventListener('pointerdown', e => {
      if (!e.isPrimary || e.button) return;
      held = false;
      from = [e.clientX, e.clientY];
      tile.classList.add('holding');
      timer = setTimeout(() => { held = true; let_go(); press(tile, t, true); }, 700);
    });
  }
  tile.addEventListener('pointermove', e => { if (from && Math.hypot(e.clientX - from[0], e.clientY - from[1]) > 12) let_go(); });
  for (const over of ['pointerup', 'pointercancel', 'pointerleave']) tile.addEventListener(over, let_go);

  tile.addEventListener('contextmenu', e => e.preventDefault());
  tile.addEventListener('click', () => {
    if (held) { held = false; return; }
    if (!t.hold && t.twice) {
      // One press waits a moment, to see whether there is a second.
      if (second) { clearTimeout(second); second = 0; return void press(tile, t, false, 'twice'); }
      second = setTimeout(() => { second = 0; act(); }, 280);
      return;
    }
    if (!t.hold) return void act();
    if (twice(tile)) press(tile, t, true);
    else say(`${words.hold}. ${words.again}.`);
  });
}

const buzz = long => { if (look.buzz) navigator.vibrate?.(long); };

/** An Islet from before knows no parts of a tile, so they are only named where there are some. */
async function press(tile, t, held, part) {
  buzz(held ? 25 : 10);
  try {
    const { outcome, say: said } = await tell('/press', part ? { tile: t.id, held, part } : { tile: t.id, held });
    if (outcome === 'finger') { if (await finger()) return void await press(tile, t, held, part); flash(tile, false); return; }
    flash(tile, outcome === 'done');
    if (outcome === 'done') { if (said || held) say(said ?? words.done); }
    if (outcome === 'done' && t.points && !part) followRing();

    // The edge of the tile says that it was done. Words for that would lie over the next one to press.
    if (outcome !== 'done') say(said ?? words[outcome] ?? words.failed);
  } catch (e) {
    flash(tile, false);
    if (e instanceof NotKnown) return forgotten();
    say(e instanceof Impostor ? words.impostor : words.failed);

    // The other end may have gone without a word. Asking again finds out.
    if (e instanceof Lost) follow();
  }
}

function flash(tile, good) {
  tile.classList.remove('good', 'bad');
  tile.classList.add(good ? 'good' : 'bad');
  setTimeout(() => tile.classList.remove('good', 'bad'), good ? 250 : 1200);
}

/* ---- what is playing ---- */

const covers = new Map();

/** The picture of a song, asked for once. The last few stay, for whoever goes back and forth. */
async function coverOf(id) {
  if (!covers.has(id)) {
    covers.set(id, ask('/cover', { id }).then(bytes => URL.createObjectURL(new Blob([bytes], { type: 'image/jpeg' })), () => null));
    if (covers.size > 4) {
      const [oldest, address] = covers.entries().next().value;
      covers.delete(oldest);
      address.then(a => a && URL.revokeObjectURL(a));
    }
  }
  const address = await covers.get(id);
  if (!address) covers.delete(id);
  return address;
}

const minutesOf = seconds => {
  const s = Math.max(0, Math.round(seconds));
  const rest = String(s % 60).padStart(2, '0');
  return s < 3600 ? `${Math.floor(s / 60)}:${rest}` : `${Math.floor(s / 3600)}:${String(Math.floor(s / 60) % 60).padStart(2, '0')}:${rest}`;
};

const PLAY = 'M8 5l11 7l-11 7z';
const PAUSE = 'M8 5v14M16 5v14';

/** Tiles whose song moves on while nobody says anything. */
const songs = new Map();
let songTimer = 0;
function ticking() {
  clearInterval(songTimer);
  for (const id of songs.keys()) if (!views.has(id)) songs.delete(id);
  if (songs.size) songTimer = setInterval(() => { if (seen() && shown === 'deck') for (const tick of songs.values()) tick(); }, 500);
}

function drawSong(t) {
  const tile = make('div', 'tile song');
  tile.setAttribute('role', 'group');
  tile.ariaLabel = t.label;
  const main = make('button', 'main-part');
  main.type = 'button';
  if (t.about) main.setAttribute('aria-description', t.about);
  const inside = make('div', 'in');
  const text = make('span', 'words');
  const title = make('span', 'title', t.label);
  const artist = make('span', 'small');
  text.append(title, artist);
  text.ariaHidden = 'true';

  const line = make('div', 'line');
  const gone = make('span');
  const whole = make('span');
  gone.ariaHidden = whole.ariaHidden = 'true';
  const range = make('input');
  Object.assign(range, { type: 'range', min: 0, max: 1000, step: 1, ariaLabel: words.songPlace });
  line.append(gone, range, whole);

  const keys = make('div', 'keys');
  const key = (name, d, part) => {
    const button = make('button');
    button.type = 'button';
    button.ariaLabel = name;
    button.append(lines(d));
    button.onclick = () => { if (!part) turn(); press(tile, t, false, part); };
    keys.append(button);
    return button;
  };
  const before = key(words.songBefore, 'M19 5l-10 7l10 7zM5 5v14', 'previous');
  const go = key(words.songPlay, PLAY);
  const next = key(words.songNext, 'M5 5l10 7l-10 7zM19 5v14', 'next');
  go.classList.add('go');
  inside.append(main, text, line, keys);
  tile.append(inside);

  let now = null;
  let drags = false;
  let own = -1e9;
  let cover = null;

  const at = () => !now?.m ? 0 : now.m.began == null ? now.m.at : Math.min(now.m.length, (Date.now() + (ahead ?? 0) - now.m.began) / 1000 * now.m.rate);
  const tick = () => {
    if (!now?.m?.length || drags || performance.now() - own < 1500) return;
    putAt(at() / now.m.length);
  };
  const putAt = share => {
    range.value = Math.round(share * 1000);
    gone.textContent = minutesOf(share * now.m.length);
    whole.textContent = minutesOf(now.m.length);
    range.setAttribute('aria-valuetext', words.of.replace('{0}', gone.textContent).replace('{1}', whole.textContent));
  };

  // The sign changes with the finger. What the PC says a moment later has the last word.
  const turn = () => { if (now && !now.off) sign(!now.on); };
  const sign = plays => go.querySelector('path').setAttribute('d', plays ? PAUSE : PLAY);

  range.addEventListener('input', () => { drags = true; if (now?.m) putAt(range.value / 1000); });
  range.addEventListener('change', async () => {
    drags = false;
    own = performance.now();
    try {
      const { outcome, say: said } = await tell('/slide', { tile: t.id, to: range.value / 1000 });
      if (outcome !== 'done') { own = -1e9; say(said ?? words.failed); }
    } catch (e) {
      own = -1e9;
      if (e instanceof NotKnown) return forgotten();
      say(e instanceof Impostor ? words.impostor : words.failed);
      if (e instanceof Lost) follow();
    }
  });
  presses(main, t, () => { turn(); press(tile, t, false); });

  views.set(t.id, r => {
    now = r ?? null;
    title.textContent = r?.t ?? t.label;
    artist.textContent = [r?.s, r?.m?.album].filter(Boolean).join(' · ');
    tile.classList.toggle('off', !!r?.off);
    tile.classList.toggle('long', !!r?.m?.length);
    keys.hidden = !r?.m;
    before.disabled = !r?.m?.canPrevious;
    next.disabled = !r?.m?.canNext;
    range.disabled = !r?.m?.canSeek;
    sign(!!r?.on);
    main.ariaLabel = [words.songPlay, r?.t, r?.s].filter(Boolean).join(', ');
    tick();
    if ((r?.m?.cover ?? null) === cover) return;
    const wanted = cover = r?.m?.cover ?? null;
    const put = address => {
      if (cover !== wanted) return;
      for (const old of tile.querySelectorAll('.back, .art')) old.remove();
      tile.classList.toggle('covered', !!address);
      if (!address) return;
      const [back, art] = ['back', 'art'].map(name => {
        const image = make('img', name);
        image.src = address;
        image.alt = '';
        image.draggable = false;
        return image;
      });
      tile.prepend(back);
      inside.prepend(art);
    };
    if (wanted) coverOf(wanted).then(put); else put(null);
  });
  songs.set(t.id, tick);
  views.get(t.id)(values[t.id]);
  return tile;
}

/* ---- asking what a button does ---- */

let asking = false;
let cameFrom = null;

function wonder(on) {
  asking = on;
  $('what').hidden = !on;
  $('what').ariaPressed = String(on);
  $('deck').classList.toggle('asking', on);

  // What cannot be pressed can be asked about all the same.
  for (const tile of $('pages').querySelectorAll('div.tile:not(.slider, .song)')) if (on) tile.tabIndex = 0; else tile.removeAttribute('tabindex');
}

$('what').onclick = () => { wonder(false); $('title').focus(); };
$('what-start').onclick = () => { show('deck'); wonder(true); $('what').focus(); say(words.whatForHow); };

const tileAt = e => {
  const id = e.target.closest?.('[data-tile]')?.dataset.tile;
  return id && deck.pages.flatMap(p => p.tiles).find(t => t.id === id);
};

// Before the tiles hear of it, so that nothing is done and nothing slides.
$('pages').addEventListener('pointerdown', e => { if (asking && tileAt(e)) e.stopPropagation(); }, true);
$('pages').addEventListener('click', e => {
  const t = asking && tileAt(e);
  if (!t) return;
  e.stopPropagation();
  e.preventDefault();
  openAbout(t, e.target.closest('[data-tile]'));
}, true);
$('pages').addEventListener('keydown', e => {
  const t = asking && (e.key === 'Enter' || e.key === ' ') && tileAt(e);
  if (!t) return;
  e.stopPropagation();
  e.preventDefault();
  openAbout(t, e.target.closest('[data-tile]'));
}, true);

function openAbout(t, tile) {
  if (shown !== 'deck') return void say(t.about);
  if (sheet) closeSheet();
  cameFrom = tile.closest('[data-tile]')?.dataset.tile;
  $('about-name').textContent = t.label;
  $('about-text').textContent = t.waits ? `${t.about}\n${words.waits}` : t.about;
  $('about-hold').hidden = !t.hold;
  paint($('about-face'), t);
  $('about-face').replaceChildren(...face(t).childNodes);

  // One that wants to be held is not to be had by two touches in a hurry.
  const does = ['button', 'play', 'next', 'previous', 'mute', 'playing', 'page'].includes(t.kind) && !t.hold && !t.waits;
  $('about-do').hidden = !does;
  $('about-do').onclick = () => {
    closeAbout();
    wonder(false);
    if (t.kind === 'page') return open(t.goes);
    const there = $('deck').querySelector(`[data-tile="${CSS.escape(t.id)}"]`);
    if (there) press(there, t, false);
  };

  // The quick menu is changed on the PC.
  $('about-edit').hidden = !may.edits || !tileOf(t.id);
  $('about-edit').onclick = () => { closeAbout(); wonder(false); openEdit(t.id); };
  for (const part of ['twice', 'swipe']) {
    $('about-' + part).hidden = !t[part] || t.waits;
    $('about-' + part).onclick = () => {
      closeAbout();
      wonder(false);
      const there = $('deck').querySelector(`[data-tile="${CSS.escape(t.id)}"]`);
      if (there) press(there, t, false, part);
    };
  }
  for (const other of $('deck').children) if (other !== $('about')) other.inert = true;
  $('about').hidden = false;
  $('about-name').focus();
}

function closeAbout() {
  $('about').hidden = true;
  for (const other of $('deck').children) other.inert = false;
  focusOn(cameFrom, $('deck'));
}
$('about-close').onclick = closeAbout;
$('about').addEventListener('click', e => { if (e.target === $('about')) closeAbout(); });
$('about').addEventListener('keydown', e => { if (e.key === 'Escape') closeAbout(); });

/* ---- changing how a button looks ---- */

let editing = null;

/** Where it is, how big and in what colour. What it does is changed on the PC, and nothing here can. */
function openEdit(id) {
  editing = id;
  $('edit-say').textContent = '';
  $('edit-label').value = tileOf(id)?.label ?? '';
  openSheet('edit', $('edit-name'));
  drawEdit();
}
const tileOf = id => deck?.pages.flatMap(p => p.tiles).find(t => t.id === id);

function drawEdit() {
  const moves = [
    ['M19 12H5M11 6l-6 6l6 6', words.moveLeft, t => ['move', t.x - 1, t.y]], ['M12 19V5M6 11l6-6l6 6', words.moveUp, t => ['move', t.x, t.y - 1]],
    ['M12 5v14M6 13l6 6l6-6', words.moveDown, t => ['move', t.x, t.y + 1]], ['M5 12h14M13 6l6 6l-6 6', words.moveRight, t => ['move', t.x + 1, t.y]],
    ['M4 12h16M8 8l-4 4l4 4M16 8l4 4l-4 4', words.wider, t => ['size', t.w + 1, t.h]], ['M3 12h6M6 9l3 3l-3 3M21 12h-6M18 9l-3 3l3 3', words.narrower, t => ['size', t.w - 1, t.h]],
    ['M12 4v16M8 8l4-4l4 4M8 16l4 4l4-4', words.taller, t => ['size', t.w, t.h + 1]], ['M12 3v6M9 6l3 3l3-3M12 21v-6M9 18l3-3l3 3', words.lower, t => ['size', t.w, t.h - 1]],
  ];
  $('edit-moves').replaceChildren(...moves.map(([d, name, to]) => {
    const button = make('button');
    button.type = 'button';
    button.ariaLabel = button.title = name;
    button.append(lines(d));
    button.onclick = () => { const t = tileOf(editing); if (t) { const [what, x, y] = to(t); edit({ do: what, x, y }); } };
    return button;
  }));
  $('edit-colours').replaceChildren(...(deck.colours ?? []).map(({ id, name, hex }) => {
    const button = make('button');
    button.type = 'button';
    button.ariaLabel = button.title = name;
    if (hex) button.style.setProperty('--c', hex);
    button.onclick = () => edit({ do: 'colour', what: id });
    return button;
  }));
}

async function edit(what) {
  buzz(10);
  try {
    if (what.x < 0 || what.y < 0) throw new Refused(400);
    const { outcome, say: said } = await tell('/edit', { tile: editing, ...what });
    $('edit-say').textContent = outcome === 'done' ? '' : said ?? words.failed;
  } catch (e) {
    if (e instanceof NotKnown) return forgotten();
    $('edit-say').textContent = e instanceof Refused ? words.noRoom : words.failed;
  }
}
$('edit-label').onchange = () => edit({ do: 'name', what: $('edit-label').value.trim() });
$('edit-close').onclick = closeSheet;
$('edit').addEventListener('click', e => { if (e.target === $('edit')) closeSheet(); });
$('edit').addEventListener('keydown', e => { if (e.key === 'Escape') closeSheet(); });

/* ---- all pages in a list ---- */

let sheet = null;
let sheetFrom = null;
function openSheet(id, first) {
  if (sheet) closeSheet();
  sheetFrom = document.activeElement;
  sheet = $(id);
  for (const other of $('deck').children) if (other !== sheet) other.inert = true;
  sheet.hidden = false;
  first.focus();
}
function closeSheet() {
  if (!sheet) return;
  sheet.hidden = true;
  sheet = null;
  for (const other of $('deck').children) other.inert = false;
  if (sheetFrom?.isConnected) sheetFrom.focus({ preventScroll: true });
}
$('all').addEventListener('click', e => { if (e.target === $('all')) closeSheet(); });
$('all').addEventListener('keydown', e => { if (e.key === 'Escape') closeSheet(); });
$('all-close').onclick = closeSheet;

function openList() {
  const here = folder ?? page;
  $('all-list').replaceChildren(...deck.pages.map((p, i) => {
    const row = make('li');
    const button = make('button', p.folder ? 'inner' : '');
    button.type = 'button';
    const small = make('span', 'mini');
    small.ariaHidden = 'true';
    small.style.gridTemplateColumns = `repeat(${p.columns}, 1fr)`;
    small.style.gridTemplateRows = `repeat(${p.rows}, 1fr)`;
    for (const t of p.tiles) {
      const dot = make('i');
      dot.style.gridArea = `${t.y + 1} / ${t.x + 1} / span ${t.h} / span ${t.w}`;
      paint(dot, t);
      small.append(dot);
    }
    button.append(small, make('span', '', p.name || `${i + 1}`), make('small', '', p.folder ? words.folder : ''));
    if (p.id === here) button.setAttribute('aria-current', 'page');
    button.onclick = () => { closeSheet(); if (p.id !== here) open(p.id); };
    row.append(button);
    return row;
  }));
  openSheet('all', $('all-name'));
}
$('list').onclick = openList;
$('title').onclick = () => { if (!$('list').hidden) openList(); };

/* ---- a list of what there is on the PC ---- */

let choosing = null;
let choosingAgain = 0;

function openChoice(t) {
  choosing = t;
  $('choose-name').textContent = t.label;
  $('choose-list').replaceChildren();
  $('choose-say').textContent = words.pcBusyWait;
  openSheet('choose-one', $('choose-name'));
  void listChoice();
}

/** Every three seconds while it is open, for what is opened or closed on the PC meanwhile. */
async function listChoice() {
  clearTimeout(choosingAgain);
  const t = choosing;
  if (!t || $('choose-one').hidden) return;
  try {
    if (seen()) {
      const { items, say: said } = await tell('/list', { id: t.id });
      if (choosing !== t || $('choose-one').hidden) return;
      $('choose-say').textContent = said ?? (items.length ? '' : words.listEmpty);
      showChoice(t, items);
    }
  } catch (e) {
    if (e instanceof NotKnown) return forgotten();
    if (choosing === t && !(e instanceof Refused && e.status === 429)) $('choose-say').textContent = words.failed;
  }
  clearTimeout(choosingAgain);
  if (choosing === t && !$('choose-one').hidden) choosingAgain = setTimeout(listChoice, 3000);
}

function showChoice(t, items) {
  const box = $('choose-list');
  const have = new Map([...box.children].map(row => [row.dataset.item, row]));
  const rows = items.map(item => {
    let row = have.get(item.id);
    if (!row) {
      row = make('li');
      row.dataset.item = item.id;
      const main = make('button', 'one');
      main.type = 'button';
      main.append(make('b'), make('small'));
      main.onclick = () => choose(t, row, '');
      row.append(main);
      if (item.v !== undefined) {
        const range = make('input');
        Object.assign(range, { type: 'range', min: 0, max: 100, step: 1 });
        let wanted = null;
        let sending = false;
        range.oninput = async () => {
          row.own = performance.now();
          wanted = range.value / 100;
          if (sending) return;
          sending = true;
          while (wanted !== null) { const to = wanted; wanted = null; await choose(t, row, 'level', to); }
          sending = false;
        };
        row.append(range);
      }
      if (t.windows) {
        for (const [part, name, d] of [['screen', words.toScreen, 'M3 5h10v8H3zM14 9h7v9h-9v-3M16 13.5h3M17.5 12l1.5 1.5l-1.5 1.5'], ['away', words.putAway, 'M5 18h14M12 5v8M8.5 10l3.5 3.5l3.5-3.5']]) {
          const button = make('button', 'part');
          button.type = 'button';
          button.dataset.part = part;
          button.title = name;
          button.append(lines(d));
          button.onclick = () => choose(t, row, part);
          row.append(button);
        }
      }
    }
    const [name, sub] = row.querySelector('.one').children;
    name.textContent = item.name;
    sub.textContent = item.v !== undefined && item.on && !item.sub && t.lists === 'sounds' ? words.silenced : item.sub ?? '';
    row.classList.toggle('on', !!item.on);
    row.querySelector('.one').ariaPressed = String(!!item.on);
    const range = row.querySelector('input');
    if (range) { range.ariaLabel = item.name; if (performance.now() - (row.own ?? -1e9) > 2000) range.value = Math.round(item.v * 100); }
    for (const button of row.querySelectorAll('.part')) button.ariaLabel = `${button.title}: ${item.name}`;
    return row;
  });

  // Left where they are if nothing came or went: one of them may be under a finger.
  if (rows.length !== box.children.length || rows.some((r, i) => box.children[i] !== r)) {
    const kept = box.contains(document.activeElement) ? document.activeElement : null;
    box.replaceChildren(...rows);
    if (kept?.isConnected) kept.focus({ preventScroll: true });
  }
}

async function choose(t, row, part, to = 0) {
  if (part !== 'level') buzz(10);
  try {
    const { outcome, say: said } = await tell('/choose', { tile: t.id, id: row.dataset.item, part, to });
    if (outcome !== 'done') $('choose-say').textContent = said ?? words.failed;
    if (part !== 'level') await listChoice();
  } catch (e) {
    if (e instanceof NotKnown) return forgotten();
    if (!(e instanceof Refused && e.status === 429)) $('choose-say').textContent = e instanceof Impostor ? words.impostor : words.failed;
  }
}
$('choose-close').onclick = closeSheet;
$('choose-one').addEventListener('click', e => { if (e.target === $('choose-one')) closeSheet(); });
$('choose-one').addEventListener('keydown', e => { if (e.key === 'Escape') closeSheet(); });

/* ---- time ---- */

/** The timers and stopwatches of this phone, by their tile: when one began, and what it had before that. All in milliseconds. */
let clocks = {};
try { clocks = JSON.parse(localStorage.getItem('clocks') ?? '{}') ?? {}; } catch { /* Then none runs. */ }
const beats = new Map();
let beating = 0;

function keepClock(id, clock) {
  if (clock) clocks[id] = clock; else delete clocks[id];
  localStorage.setItem('clocks', JSON.stringify(clocks));
  beat();
}
const goneBy = clock => !clock ? 0 : clock.had + (clock.began ? Math.max(0, Date.now() - clock.began) : 0);

/** Only while something runs, and only while somebody can see it. */
function beat() {
  clearInterval(beating);
  for (const id of beats.keys()) if (!views.has(id)) beats.delete(id);
  for (const tick of beats.values()) tick();
  if (Object.values(clocks).some(c => c.began) || Object.values(values).some(r => r.u)) beating = setInterval(() => { if (seen()) for (const tick of beats.values()) tick(); }, 250);
}
document.addEventListener('visibilitychange', () => { if (seen()) beat(); });

let sound = null;
/** A few tones, made here. A phone lets a page be heard only after a touch, and every timer begins with one. */
function chime(times) {
  try {
    sound ??= new AudioContext();
    sound.resume();
    for (let i = 0; i < times; i++) {
      const [tone, loud] = [sound.createOscillator(), sound.createGain()];
      const at = sound.currentTime + i * .35;
      tone.frequency.value = 880;
      loud.gain.setValueAtTime(0, at);
      loud.gain.linearRampToValueAtTime(.25, at + .02);
      loud.gain.exponentialRampToValueAtTime(.001, at + .3);
      tone.connect(loud).connect(sound.destination);
      tone.start(at);
      tone.stop(at + .32);
    }
  } catch { /* Then it is only to be seen and felt. */ }
}

const runs = ms => {
  const s = Math.floor(ms / 1000);
  const rest = `${String(Math.floor(s / 60) % 60).padStart(s < 3600 ? 1 : 2, '0')}:${String(s % 60).padStart(2, '0')}`;
  return s < 3600 ? rest : `${Math.floor(s / 3600)}:${rest}`;
};

function drawTimer(t, w, h) {
  const down = t.kind === 'timer';
  const whole = down ? Number(t.goal) * 1000 : 0;
  const tile = make('button', 'tile timer' + (w >= 2 * h ? ' wide' : ''));
  tile.type = 'button';
  const text = make('span', 'words');
  const big = make('span', 'big');
  const small = make('span', 'small', t.label);
  text.append(big, small);
  tile.append(text);
  if (down) { const bar = make('span', 'fill'); bar.append(make('i')); tile.append(bar); }
  tile.setAttribute('aria-description', t.about ?? '');

  let toldEnd = goneBy(clocks[t.id]) >= whole;
  let toldSoon = goneBy(clocks[t.id]) >= whole - 60000;
  const tick = () => {
    const clock = clocks[t.id];
    const gone = goneBy(clock);
    const left = Math.max(0, whole - gone);
    big.textContent = runs(down ? Math.ceil(left / 1000) * 1000 : gone);
    tile.classList.toggle('on', !!clock?.began);
    tile.classList.toggle('over', down && !!clock && left === 0);
    if (down) tile.style.setProperty('--v', left / whole);
    tile.ariaLabel = `${t.label}, ${big.textContent}`;
    if (!down || !clock?.began) return;

    // Once each. Whoever speaks on a stage feels it in the hand.
    if (left <= 60000 && left > 0 && whole > 120000 && !toldSoon) { toldSoon = true; buzz([60, 60, 60]); }
    if (left === 0) {
      if (!toldEnd) { toldEnd = true; buzz([300, 150, 300, 150, 300]); chime(4); say(`${t.label}: ${words.timeUp}`); }
      keepClock(t.id, { had: whole, began: 0 });
    }
  };
  const again = () => { toldEnd = toldSoon = false; keepClock(t.id, null); };
  presses(tile, { ...t, hold: false }, () => {
    buzz(10);
    chime(0);
    const clock = clocks[t.id];
    if (down && clock && goneBy(clock) >= whole) return again();
    if (clock?.began) return keepClock(t.id, { had: goneBy(clock), began: 0 });
    if (!clock) toldEnd = toldSoon = false;
    keepClock(t.id, { had: clock?.had ?? 0, began: Date.now() });
  }, again);
  views.set(t.id, () => { });
  beats.set(t.id, tick);
  tick();
  return tile;
}

function drawSleep(t, w, h) {
  const tile = make('button', 'tile timer' + (w >= 2 * h ? ' wide' : ''));
  tile.type = 'button';
  const text = make('span', 'words');
  const big = make('span', 'big');
  text.append(big, make('span', 'small', t.label));
  tile.append(face(t), text);
  tile.setAttribute('aria-description', t.about ?? '');
  const tick = () => {
    const until = values[t.id]?.u;
    big.textContent = until ? runs(Math.max(0, until - Date.now() - (ahead ?? 0))) : runs(Number(t.goal) * 60000);
    tile.classList.toggle('on', !!until);
    tile.ariaPressed = String(!!until);
    tile.ariaLabel = `${t.label}, ${big.textContent}`;
  };
  presses(tile, t);
  views.set(t.id, () => beat());
  beats.set(t.id, tick);
  tick();
  return tile;
}

function drawCountdown(t, w, h) {
  const tile = make('div', 'tile' + (w >= 2 * h ? ' wide' : ''));
  tile.setAttribute('role', 'group');
  const text = make('span', 'words');
  const big = make('span', 'big');
  const small = make('span', 'small', t.label);
  text.append(big, small);
  tile.append(text);
  views.set(t.id, () => {
    const timed = t.goal?.includes('T');
    const to = t.goal ? new Date(timed ? t.goal : t.goal + 'T00:00') : null;
    const left = to ? to - Date.now() : 0;
    if (!to) big.textContent = '–';
    else if (timed && left > 0 && left < 86400000) big.textContent = fill(words.pcHours, Math.floor(left / 3600000), Math.floor(left / 60000) % 60);
    else {
      const today = new Date();
      const days = Math.round((new Date(to).setHours(0, 0, 0, 0) - today.setHours(0, 0, 0, 0)) / 86400000);
      big.textContent = days === 0 ? words.today : new Intl.NumberFormat(words.lang, { style: 'unit', unit: 'day', unitDisplay: 'long' }).format(Math.max(0, days));
    }
    tile.ariaLabel = `${t.label}, ${big.textContent}`;
  });
  views.get(t.id)();
  minutes();
  return tile;
}

/* ---- beside the bed, and when nobody touches it ---- */

const hourNow = () => new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
let bedTimer = 0;

$('bed-open').onclick = () => {
  if (!deck) return;

  // The first three things to touch on the page somebody was on, made large. They are the same tiles.
  const here = deck.pages.find(p => p.id === (folder ?? page)) ?? deck.pages[0];
  const three = [...here.tiles].sort((a, b) => a.y - b.y || a.x - b.x).filter(t => ['button', 'play', 'mute', 'volume', 'brightness'].includes(t.kind)).slice(0, 3);
  views.clear();
  $('bed-tiles').replaceChildren(...three.map(t => { const tile = drawTile(t, 1, 1); tile.dataset.tile = t.id; paint(tile, { ...t, colour: PLAIN }); return tile; }));
  ticking();
  show('bed');
  const tick = () => {
    $('bed-time').textContent = hourNow();
    $('bed-day').textContent = new Date().toLocaleDateString(words.lang, { weekday: 'long', day: 'numeric', month: 'long' });
  };
  tick();
  clearInterval(bedTimer);
  bedTimer = setInterval(tick, 5000);
  $('bed-close').focus();
};
function leaveBed() { clearInterval(bedTimer); $('bed-tiles').replaceChildren(); if (deck) draw(); }
$('bed-close').onclick = () => { show('deck'); };

let idle = 0;
function restLater() {
  clearTimeout(idle);
  if (!look.rest || shown !== 'deck') return;
  idle = setTimeout(() => {
    if (shown !== 'deck' || !seen()) return;
    $('dim-time').textContent = hourNow();
    $('dim').hidden = false;
    idle = setInterval(() => { $('dim-time').textContent = hourNow(); }, 10000);
  }, 60000);
}
document.addEventListener('pointerdown', restLater, { passive: true });
document.addEventListener('keydown', () => { $('dim').hidden = true; restLater(); });

// The touch that wakes it does nothing else: nobody sees in the dark what is under the finger.
$('dim').addEventListener('click', e => { e.stopPropagation(); $('dim').hidden = true; clearInterval(idle); restLater(); });

/* ---- sliders and knobs ---- */

function stroke(name, d) {
  const path = document.createElementNS(SVG, 'path');
  path.setAttribute('class', name);
  path.setAttribute('d', d);
  return path;
}
const arc = name => {
  const path = stroke(name, 'M19.6 80.4A43 43 0 1 1 80.4 80.4');
  path.setAttribute('pathLength', 270);
  return path;
};
const circle = (name, r) => {
  const made = document.createElementNS(SVG, 'circle');
  for (const [k, v] of Object.entries({ class: name, cx: 50, cy: 50, r })) made.setAttribute(k, v);
  return made;
};
const angleOf = (element, e) => {
  const box = element.getBoundingClientRect();
  return Math.atan2(e.clientY - box.top - box.height / 2, e.clientX - box.left - box.width / 2) * 180 / Math.PI;
};

function drawSlider(t, w, h) {
  // Measured in the end and not by the count of squares: they are rarely square.
  const tile = make('div', 'tile slider' + (t.dial ? ' dial' : ''));
  const level = make('span', t.dial ? 'knob' : 'level');
  const inside = make('span', 'inside');
  const text = make('span', 'words');
  const number = make('span', 'big');
  text.append(number, make('span', 'small', t.label));
  text.ariaHidden = 'true';
  const range = make('input');
  Object.assign(range, { type: 'range', min: 0, max: 100, step: 1, ariaLabel: t.label });
  const upright = h > w || (h === w && !wide());
  if (upright) { tile.classList.add('tall'); range.setAttribute('aria-orientation', 'vertical'); }

  let icon = face(t);
  if (t.kind === 'volume') {
    const quieter = make('button', 'quiet');
    quieter.type = 'button';
    quieter.append(icon);
    quieter.ariaLabel = `${t.label}, ${words.silenced}`;
    quieter.ariaPressed = 'false';
    quieter.addEventListener('pointerdown', e => e.stopPropagation());
    quieter.onclick = () => press(tile, t, false);
    icon = quieter;
  }
  if (t.dial) {
    // The ring, how far it is turned, the knob, and the line on it. The number and what silences it are in the middle.
    const ring = lines('');
    ring.setAttribute('viewBox', '0 0 100 100');
    ring.replaceChildren(arc('rail'), arc('run'), circle('cap', 33), stroke('hand', 'M50 20.5v5'));
    const middle = make('span', 'middle');
    middle.append(number, icon);
    level.append(ring, middle);
    text.replaceChildren(make('span', 'label', t.label));
    inside.append(level, text);
    tile.append(range, inside);
  } else {
    inside.append(...(upright ? [text, icon] : [icon, text]));
    tile.append(level, range, inside);
  }
  if (t.about) range.setAttribute('aria-description', t.about);

  let at = 0;
  let own = -1e9;
  let sending = false;
  let wanted = null;
  let off = false;

  const show = () => {
    tile.style.setProperty('--v', at);
    number.textContent = `${Math.round(at * 100)}%`;
    range.value = Math.round(at * 100);
  };
  const move = async to => {
    if (off) return;
    at = Math.min(1, Math.max(0, to));
    own = performance.now();
    show();
    wanted = at;

    // One on its way at a time, and then the latest. A slow network gets fewer, never a queue.
    if (sending) return;
    sending = true;
    try {
      while (wanted !== null) {
        const now = Math.round(wanted * 100) / 100;
        wanted = null;
        const { outcome, say: said } = await tell('/slide', { tile: t.id, to: now });
        if (outcome !== 'done') { say(said ?? words.failed); break; }
      }
    } catch (e) {
      wanted = null;
      if (e instanceof NotKnown) forgotten(); else { say(e instanceof Impostor ? words.impostor : words.failed); if (e instanceof Lost) follow(); }
    } finally { sending = false; }
  };

  // From where it is and not to where it is touched: a finger put down by mistake must not
  // make the loudest sound there is.
  let from = null;
  tile.addEventListener('pointerdown', e => {
    if (!e.isPrimary || e.button || off) return;
    from = { x: e.clientX, y: e.clientY, at, far: 0, angle: t.dial ? angleOf(level, e) : 0 };
    tile.setPointerCapture(e.pointerId);
    tile.classList.add('turning');
  });
  tile.addEventListener('pointermove', e => {
    if (!from) return;
    const box = tile.getBoundingClientRect();
    if (t.dial) {
      // Round the middle, however often: only the way since the last time counts. Its whole way is three quarters round.
      const now = angleOf(level, e);
      from.far += ((now - from.angle + 540) % 360 - 180) / 270;
      from.angle = now;
      from.far = Math.min(1 - from.at, Math.max(-from.at, from.far));
    } else from.far = upright ? (from.y - e.clientY) / box.height : (e.clientX - from.x) / box.width;
    const to = Math.round(Math.min(1, Math.max(0, from.at + from.far)) * 100) / 100;
    if (to === at) return;

    // A notch to feel at every twentieth, and at both ends.
    if (t.dial && Math.floor(to * 20 + 1e-6) !== Math.floor(at * 20 + 1e-6)) buzz(to === 0 || to === 1 ? 20 : 4);
    move(to);
  });
  for (const over of ['pointerup', 'pointercancel']) tile.addEventListener(over, () => { from = null; tile.classList.remove('turning'); });
  tile.addEventListener('contextmenu', e => e.preventDefault());
  range.addEventListener('input', () => move(range.value / 100));

  views.set(t.id, r => {
    off = !r || r.off;
    tile.classList.toggle('off', off);
    tile.classList.toggle('silenced', !!r?.on);
    range.disabled = off;
    if (icon.classList.contains('quiet')) { icon.ariaPressed = String(!!r?.on); icon.disabled = off; }

    // What the PC says of a moment ago would pull the slider back from under the finger.
    if (from || sending || performance.now() - own < 1500) return;
    at = r?.v ?? 0;
    show();
    if (off) number.textContent = '–';
    range.setAttribute('aria-valuetext', off ? r?.t ?? '' : r.on ? `${r.t}, ${words.silenced}` : r.t);
  });
  views.get(t.id)(values[t.id]);
  return tile;
}

/**
 * A knob without an end. The PC presses a shortcut for each notch, and nobody here knows how far
 * what it does has gone, so it shows only that it turns.
 */
function drawKnob(t) {
  const tile = make('div', 'tile slider dial endless');
  const knob = make('span', 'knob');
  const inside = make('span', 'inside');
  const range = make('input');

  // For a screen reader and the arrow keys: always in the middle, and each step from there is a notch.
  Object.assign(range, { type: 'range', min: 0, max: 100, step: 1, value: 50, ariaLabel: t.label });
  range.setAttribute('aria-valuetext', words.knob);
  range.setAttribute('aria-description', [t.waits ? words.waits : '', t.about].filter(Boolean).join('. '));
  range.addEventListener('input', () => { const by = Math.sign(range.value - 50); range.value = 50; if (by) turn(by); });

  const ring = lines('');
  ring.setAttribute('viewBox', '0 0 100 100');
  ring.replaceChildren(circle('notches', 45), circle('cap', 35), stroke('hand', 'M50 19v8'));
  knob.append(ring);
  const icon = face(t);
  if (t.middle) {
    const middle = make('button', 'quiet');
    middle.type = 'button';
    middle.append(icon);
    middle.ariaLabel = `${t.label}, ${words.knobPress}`;
    middle.addEventListener('pointerdown', e => e.stopPropagation());
    presses(middle, { ...t, about: '' }, () => void press(tile, t, false));
    knob.append(middle);
  } else knob.append(icon);
  inside.append(knob, make('span', 'label', t.label));
  tile.append(range, inside);
  if (t.waits) tile.append(make('span', 'mark'));

  const notch = 360 / (Number(t.goal) || 20);
  let shown = 0;
  let owed = 0;
  let sending = false;
  const turn = by => {
    shown += by * notch;
    tile.style.setProperty('--turn', `${shown}deg`);
    buzz(4);
    owed += by;
    send();
  };

  // One on its way at a time, and what was turned meanwhile goes with the next. Never more than the
  // PC takes at once: a knob that goes on turning after the finger has stopped is a broken one.
  const send = async () => {
    if (sending) return;
    sending = true;
    try {
      while (owed) {
        const by = Math.max(-12, Math.min(12, owed));
        owed = 0;
        const { outcome, say: said } = await tell('/turn', { tile: t.id, by });
        if (outcome !== 'done') { say(said ?? words.failed); flash(tile, false); break; }
        await new Promise(then => setTimeout(then, 35));
      }
    } catch (e) {
      if (e instanceof NotKnown) forgotten(); else { say(e instanceof Impostor ? words.impostor : words.failed); if (e instanceof Lost) follow(); }
    } finally { owed = 0; sending = false; }
  };

  let from = null;
  tile.addEventListener('pointerdown', e => {
    if (!e.isPrimary || e.button) return;
    from = { angle: angleOf(knob, e), far: 0 };
    tile.setPointerCapture(e.pointerId);
    tile.classList.add('turning');
  });
  tile.addEventListener('pointermove', e => {
    if (!from) return;
    const now = angleOf(knob, e);
    from.far += (now - from.angle + 540) % 360 - 180;
    from.angle = now;
    const by = Math.trunc(from.far / notch);
    if (!by) return;
    from.far -= by * notch;
    turn(by);
  });
  for (const over of ['pointerup', 'pointercancel']) tile.addEventListener(over, () => { from = null; tile.classList.remove('turning'); });
  tile.addEventListener('contextmenu', e => e.preventDefault());
  return tile;
}

/* ---- what was copied, here and there ---- */

const LONGEST_COPY = 256 * 1024;

/** Beside the button it is about: "clip-say" for what goes to the PC, "clip-back" for what comes. */
function clipSay(text, where = 'clip-say') {
  $('clip-say').textContent = $('clip-back').textContent = '';
  requestAnimationFrame(() => { $(where).textContent = text; });
}

/** Browsers show what was copied to a page only after a touch, some only after a question of their own, and some never. */
$('clip-send').onclick = async () => {
  let text;
  try { text = await navigator.clipboard.readText(); } catch {
    clipSay(words.clipRefused);
    $('note').focus();
    return;
  }
  if (text) await sendCopied(text); else clipSay(words.clipNothing);
};

$('clip-put').onclick = async () => {
  const text = $('note').value;
  if (!text) return void $('note').focus();
  if (await sendCopied(text) && $('note').value === text) $('note').value = '';
};

async function sendCopied(text) {
  if (text.length > LONGEST_COPY) { clipSay(words.clipLong); return false; }
  try {
    const { outcome, say: said } = await tell('/copy', utf8.encode(text), { wait: 20000 });
    clipSay(outcome === 'done' ? words.clipSent : said ?? words.failed);
    return outcome === 'done';
  } catch (e) { clipFailed(e); return false; }
}

function clipFailed(e, where) {
  if (e instanceof NotKnown) return forgotten();
  clipSay(e instanceof Impostor ? words.impostor : words.failed, where);
  if (e instanceof Lost) follow();
}

$('clip-get').onclick = async () => {
  showCopied('');
  const got = (async () => {
    const { outcome, text, say: said } = await tell('/copied', {}, { wait: 20000 });
    if (outcome !== 'done') throw Object.assign(new Error('no'), { said: said ?? words.failed });
    return text;
  })();

  // The clipboard is given only to a touch, and asking the PC takes a moment. So it gets a promise.
  let isCopied = false;
  try {
    const blob = got.then(t => new Blob([t], { type: 'text/plain' }));
    blob.catch(() => { /* said below */ });
    await navigator.clipboard.write([new ClipboardItem({ 'text/plain': blob })]);
    isCopied = true;
  } catch { /* Not in this browser, or not this time. Then there is a button. */ }

  let text;
  try { text = await got; } catch (e) { if (e.said) clipSay(e.said, 'clip-back'); else clipFailed(e, 'clip-back'); return; }
  showCopied(text, isCopied);
  clipSay(isCopied ? words.clipGot : '', 'clip-back');
  if (!isCopied) $('clip-copy').focus();
};

/** Shown so that somebody sees what came, and can open a link. Gone when the page is closed. */
function showCopied(text, isCopied) {
  const isLink = /^https?:\/\/\S+$/i.test(text.trim()) && URL.canParse?.(text.trim());
  $('clip-shown').textContent = text.length > 2000 ? text.slice(0, 2000) + '…' : text;
  $('clip-got').hidden = !text;
  $('clip-copy').hidden = !!isCopied;
  $('clip-copy').onclick = async () => {
    try { await navigator.clipboard.writeText(text); clipSay(words.clipGot, 'clip-back'); } catch { clipSay(words.failed, 'clip-back'); }
  };
  $('clip-open').hidden = !isLink;
  if (isLink) $('clip-open').href = text.trim(); else $('clip-open').removeAttribute('href');
}

/** The PC says that something was copied, to a phone that was allowed to hear it. Then it is asked for, as by the button. */
async function freshCopy() {
  if (!seen()) return;
  let answer;
  try { answer = await tell('/copied', {}, { wait: 20000 }); } catch { return; }
  if (answer.outcome !== 'done' || answer.text === lastText) return;
  lastText = answer.text;

  // Some browsers let a page copy without a touch, and others want one.
  try { await navigator.clipboard.writeText(answer.text); say(words.clipGot); return; } catch { /* With the button. */ }
  $('fresh-text').textContent = answer.text.length > 200 ? answer.text.slice(0, 200) + '…' : answer.text;
  $('fresh').hidden = false;
  $('fresh-copy').onclick = async () => {
    try { await navigator.clipboard.writeText(answer.text); say(words.clipGot); } catch { say(words.failed); }
    $('fresh').hidden = true;
  };
}
$('fresh-close').onclick = () => { $('fresh').hidden = true; };

/** And the other way: whoever comes back to the deck with something copied. Only where the browser gives it without a question. */
let lastText = null;
async function copyBack() {
  if (!copiedTimes || !may.copies || !document.hasFocus()) return;
  try {
    if ((await navigator.permissions.query({ name: 'clipboard-read' })).state !== 'granted') return;
    const text = await navigator.clipboard.readText();
    if (!text || text === lastText || text.length > LONGEST_COPY) return;
    lastText = text;
    if (await sendCopied(text)) say(words.clipSent);
  } catch { /* Not in this browser. There is the button. */ }
}
addEventListener('focus', () => { setTimeout(copyBack, 300); });

/* ---- a finger on the sensor ---- */

const unb64 = text => Uint8Array.from(atob(text.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));
const b64 = bytes => { let text = ''; for (const b of new Uint8Array(bytes)) text += String.fromCharCode(b); return btoa(text); };
let proving = false;

/** The phone's own question for a finger or a face. What it signs goes to the PC, which looks whether it is right. */
async function finger() {
  if (proving) return false;
  proving = true;
  try {
    const { challenge, id } = await tell('/finger', {});
    let proof;
    if (id) {
      const got = await navigator.credentials.get({ publicKey: { challenge: unb64(challenge), allowCredentials: [{ type: 'public-key', id: unb64(id) }], userVerification: 'required', timeout: 60000 } });
      proof = { id, client: b64(got.response.clientDataJSON), data: b64(got.response.authenticatorData), sign: b64(got.response.signature) };
    } else {
      const made = await navigator.credentials.create({ publicKey: {
        challenge: unb64(challenge), rp: { name: 'Islet' }, user: { id: random(16), name: deck.pc, displayName: deck.pc }, pubKeyCredParams: [{ type: 'public-key', alg: -7 }],
        authenticatorSelection: { authenticatorAttachment: 'platform', userVerification: 'required', residentKey: 'discouraged' }, timeout: 60000,
      } });
      proof = { id: b64(made.rawId), client: b64(made.response.clientDataJSON), data: b64(made.response.getAuthenticatorData()), key: b64(made.response.getPublicKey()) };
    }
    const { outcome } = await tell('/finger', { proof });
    if (outcome !== 'done') say(words.fingerNot);
    return outcome === 'done';
  } catch (e) {
    if (e instanceof NotKnown) forgotten(); else say(e instanceof Impostor ? words.impostor : words.fingerNot);
    return false;
  } finally { proving = false; }
}

/** Only where a page can have such keys: not at a number for an address. */
let hasSensor = false;
globalThis.PublicKeyCredential?.isUserVerifyingPlatformAuthenticatorAvailable?.().then(is => { hasSensor = is && !/^[\d.]+$|^\[/.test(location.hostname); drawSafe(); }, () => { });
function drawSafe() {
  $('safe').hidden = !may.fingers || (!hasSensor && !may.finger);
  $('finger-on').hidden = !!may.finger;
  $('finger-is').hidden = !may.finger;
}
$('finger-on').onclick = async () => { if (await finger()) say(words.done); };

/* ---- somebody at the PC looks for the phone ---- */

let ringTimer = 0;
function ringing(on) {
  if (on === !$('ring').hidden) return;
  $('ring').hidden = !on;
  clearInterval(ringTimer);
  if (!on) return;
  const once = () => { chime(2); navigator.vibrate?.([300, 150, 300]); };
  once();
  ringTimer = setInterval(once, 1600);
  $('ring-found').focus();
}
$('ring-found').onclick = () => { ringing(false); tell('/found', {}).catch(() => { }); };

/* ---- the phone as a mouse and a keyboard ---- */

let pointing = false;        // The touchpad was opened by the tile for the ring round the pointer.
let backToDeck = false;

async function openPad(fromDeck) {
  if (may.finger && !await finger()) return;
  backToDeck = fromDeck;
  show('touch');
  $('touch-title').focus();
  void watchNear();
}
$('hand-open').onclick = () => openPad(false);
$('touch-close').onclick = () => { if (backToDeck) return show('deck'); show('more'); $('hand-open').focus(); };

/** The ring is there now, and the finger moves it. The next press takes it away, and then there is nothing to move. */
function followRing() {
  pointing = !pointing;
  if (pointing && !$('hand').hidden && !$('hand-yes').hidden) openPad(true);
}

const STILL = 8;             // Dots a finger may tremble and still be a tap.
const LONG = 400;            // Milliseconds of holding still before it drags.
const MOST_ON_THE_WAY = 3;
const APART = 8;             // Milliseconds. More often than any screen draws, and half of what the PC takes.

/** What the PC has not been told yet, in order. Ways of the pointer next to each other are put together. */
let toDo = [];
let onTheWay = 0;
let sentAt = 0;
let later = 0;
let isHolding = false;
let stillHeld = 0;

function tellHand(ask) {
  if (!ask.do) {
    const last = toDo.at(-1);
    if (last && !last.do) {
      for (const way of ['x', 'y', 'down', 'across']) last[way] += ask[way] ?? 0;
      last.alive ||= ask.alive;
      return sendHand();
    }
    ask = { x: 0, y: 0, down: 0, across: 0, ...ask };
  }
  toDo.push(ask);
  sendHand();
}

/**
 * Ways are the same in any order, so a few can be on their way at once, and a slow network gets
 * bigger ones and never a queue. A click has to come after the way to it: it goes alone.
 */
function sendHand() {
  clearTimeout(later);
  while (toDo.length) {
    const next = toDo[0];
    if (onTheWay >= (next.do ? 1 : MOST_ON_THE_WAY)) return;
    const soon = sentAt + APART - performance.now();
    if (soon > 0) { later = setTimeout(sendHand, soon); return; }
    let ask = next;
    if (next.place) { toDo.shift(); ask = next.ask; }
    else if (next.do) toDo.shift();
    else {
      // No further in one go than the PC takes. The rest, and what is less than a dot, stays.
      ask = {};
      for (const [way, most] of [['x', 2000], ['y', 2000], ['down', 4800], ['across', 4800]]) {
        const whole = Math.trunc(Math.min(most, Math.max(-most, next[way])));
        if (whole) ask[way] = whole;
        next[way] -= whole;
      }
      const isDone = Math.max(...['x', 'y', 'down', 'across'].map(way => Math.abs(next[way]))) < 1;
      if (!Object.keys(ask).length && !next.alive) {
        // Less than a dot. With more behind it, that is lost; without, it waits for more.
        if (toDo.length === 1) return;
        toDo.shift();
        continue;
      }
      next.alive = false;
      if (isDone && toDo.length > 1) toDo.shift();
    }
    sentAt = performance.now();
    onTheWay += next.do ? MOST_ON_THE_WAY : 1;
    ask1(ask).finally(() => { onTheWay -= next.do ? MOST_ON_THE_WAY : 1; sendHand(); });
  }
}

/** What came after it was meant for after it, so it is dropped. But nobody should have to write a text twice. */
function giveBack(ask) {
  const text = [ask, ...toDo].filter(a => a.do === 'type').map(a => a.what).join('');
  toDo = [];
  if (shown === 'touch' && !$('hand-text').value) $('hand-text').value = text;
  if (shown === 'desk' && !$('desk-text').value) $('desk-text').value = text;
}

let toldAt = -1e9;
async function ask1(ask) {
  try {
    const { outcome, say: said } = await tell('/control', ask, { wait: 10000 });
    if (outcome === 'done') return true;
    if (outcome === 'finger') { giveBack(ask); if (!proving) await finger(); return false; }

    giveBack(ask);
    if (ask.do === 'hold') held(false);

    // A finger that goes on over such a window would say it fifty times a second.
    if (ask.do || performance.now() - toldAt > 3000) { toldAt = performance.now(); say(said ?? words.failed); }
  } catch (e) {
    giveBack(ask);
    held(false);
    if (ask.do === 'stop') return false;
    if (e instanceof NotKnown) forgotten();
    else { say(e instanceof Impostor ? words.impostor : words.failed); if (e instanceof Lost) follow(); }
  }
  return false;
}

/** The PC lets go by itself of what a phone holds and says nothing about. So this says so every second. */
function held(on) {
  isHolding = on;
  $('hand-hold').ariaPressed = String(on);
  $('pad').classList.toggle('held', on);
  clearInterval(stillHeld);
  if (on) stillHeld = setInterval(() => tellHand({ alive: true }), 1000);
}

function grip(on) {
  if (on === isHolding) return;
  held(on);
  tellHand({ do: on ? 'hold' : 'release' });
}

function leaveHand() {
  held(false);
  toDo = [];
  fingers.clear();
  clearTimeout(longer);
  $('hand-text').value = '';
  leaveNear();
  tellHand({ do: 'stop' });
}
document.addEventListener('visibilitychange', () => {
  if (shown !== 'touch') return;
  if (seen()) return void watchNear();
  const text = $('hand-text').value;
  leaveHand();
  $('hand-text').value = text;
});

$('hand-click').onclick = () => { held(false); tellHand({ do: 'click' }); };
$('hand-menu').onclick = () => { held(false); tellHand({ do: 'menu' }); };
$('hand-hold').onclick = () => grip(!isHolding);
for (const key of document.querySelectorAll('[data-key]')) {
  // Without this a press takes the text field its focus, and the phone's keyboard goes down each time.
  key.addEventListener('pointerdown', e => e.preventDefault());
  key.onclick = () => tellHand({ do: 'key', what: key.dataset.key });
}

function typeIt() {
  const text = $('hand-text').value;
  $('hand-text').value = '';

  // Not through the middle of a letter that is two to a computer.
  const letters = [...text];
  for (let at = 0; at < letters.length; at += 400) tellHand({ do: 'type', what: letters.slice(at, at + 400).join('') });
  return text.length > 0;
}
$('hand-type').onclick = () => { typeIt(); $('hand-text').focus(); };
$('hand-text').onkeydown = e => {
  if (e.key !== 'Enter' || e.isComposing) return;
  e.preventDefault();
  if (!typeIt()) tellHand({ do: 'key', what: 'enter' });
};

$('hand-fast').value = localStorage.getItem('fast') ?? 1.5;
$('hand-fast').onchange = () => localStorage.setItem('fast', $('hand-fast').value);

/* Fingers on the pad: where each was last, how far the first went, and how many there were at most. */
const fingers = new Map();
let far = 0;
let most = 0;
let since = 0;
let longer = 0;
let drags = false;

$('pad').addEventListener('pointerdown', e => {
  if (e.pointerType === 'mouse' && e.button) return;
  e.preventDefault();
  $('pad').setPointerCapture(e.pointerId);
  if (!fingers.size) {
    [far, most, since, drags] = [0, 0, performance.now(), false];
    longer = setTimeout(() => { if (fingers.size === 1 && most === 1 && far <= STILL && !isHolding) { drags = true; buzz(25); grip(true); } }, LONG);
  }
  fingers.set(e.pointerId, [e.clientX, e.clientY]);
  most = Math.max(most, fingers.size);
  if (most > 1) clearTimeout(longer);
  $('pad').classList.add('used');
});

$('pad').addEventListener('pointermove', e => {
  const was = fingers.get(e.pointerId);
  if (!was) return;
  const [x, y] = [e.clientX - was[0], e.clientY - was[1]];
  far += Math.hypot(x, y);

  // Until it is no tap any more nothing moves, or every click would slip from what it is for.
  if (far <= STILL && !drags) { fingers.set(e.pointerId, [e.clientX, e.clientY]); return; }
  fingers.set(e.pointerId, [e.clientX, e.clientY]);
  if (most === 1) {
    const fast = Number($('hand-fast').value);
    tellHand({ x: x * fast, y: y * fast });
  } else if (fingers.size > 1) {
    // As on a phone: what is under the fingers goes with them. Each of them brings its share.
    tellHand({ down: -y * 3 / fingers.size, across: -x * 3 / fingers.size });
  }
});

for (const over of ['pointerup', 'pointercancel']) {
  $('pad').addEventListener(over, e => {
    if (!fingers.delete(e.pointerId) || fingers.size) return;
    clearTimeout(longer);
    if (drags) grip(false);
    else if (over === 'pointerup' && far <= STILL * most && performance.now() - since < LONG) {
      if (most === 1) { if (isHolding) grip(false); else tellHand({ do: 'click' }); }
      else if (most === 2) tellHand({ do: 'menu' });
    }
    drags = false;
  });
}
$('pad').addEventListener('contextmenu', e => e.preventDefault());

/* ---- what is around the pointer, in the upper half of the pad ---- */

const NEARS = [1280, 960, 720, 540, 400, 300];   // Dots of the PC across it, from far to close.
const nearLook = { on: localStorage.getItem('near') !== 'no', step: Math.min(NEARS.length - 1, Math.max(0, Math.trunc(Number(localStorage.getItem('near-step') ?? 3)) || 0)) };
let nearing = null;       // Goes on for as long as there is something to see.

function drawNear() {
  const is = !!may.near && nearLook.on;
  $('near-switch').ariaPressed = String(is);
  $('near').hidden = !is;
  $('near-less').disabled = nearLook.step === 0;
  $('near-more').disabled = nearLook.step === NEARS.length - 1;
  return is;
}

/** As the whole screen, but the PC says which part: it knows first where the pointer is. */
async function watchNear() {
  nearing?.abort();
  nearing = null;
  if (!drawNear()) return;
  const mine = nearing = new AbortController();
  const goesOn = () => !mine.signal.aborted && shown === 'touch' && seen();
  const canvas = $('near-view');
  let [has, fails, isIn] = ['', 0, false];
  try {
    while (goesOn()) {
      try {
        if (!isIn) {
          const { outcome, say: said } = await tell('/screens', {});
          if (!goesOn()) return;
          if (outcome === 'finger') { if (await finger()) continue; return hideNear(); }
          if (outcome !== 'done') { hideNear(); return say(said ?? words.failed, 8000); }
          isIn = true;
        }
        const [w, h] = [canvas.clientWidth, canvas.clientHeight];
        if (w < 40 || h < 20) { await sleep(300); continue; }
        const dots = devicePixelRatio || 1;
        const across = NEARS[nearLook.step];
        const bytes = await ask('/screen', { screen: 0, x: 0, y: 0, w: 1, h: 1, near: across, tall: Math.min(2600, Math.max(50, Math.round(across * h / w))), width: Math.min(across, Math.round(w * dots)), quality: may.away ? 50 : 70, has }, { wait: 15000, stop: mine.signal });
        if (!goesOn()) return;
        fails = 0;
        has = new TextDecoder().decode(bytes.slice(0, 32));
        if (bytes.byteLength <= 32) continue;
        const bitmap = await createImageBitmap(new Blob([bytes.slice(32)], { type: 'image/jpeg' }));
        if (canvas.width !== Math.round(w * dots) || canvas.height !== Math.round(h * dots)) [canvas.width, canvas.height] = [Math.round(w * dots), Math.round(h * dots)];
        const less = Math.min(canvas.width / bitmap.width, canvas.height / bitmap.height);
        const draws = canvas.getContext('2d');
        draws.clearRect(0, 0, canvas.width, canvas.height);
        draws.drawImage(bitmap, (canvas.width - bitmap.width * less) / 2, (canvas.height - bitmap.height * less) / 2, bitmap.width * less, bitmap.height * less);
        bitmap.close();
      } catch (e) {
        if (mine.signal.aborted) return;
        if (e instanceof NotKnown) return forgotten();
        if (e instanceof Impostor) { hideNear(); return say(words.impostor); }

        // The mouse goes on without it. When it is refused, the next question says why.
        isIn = false;
        if (++fails > 6) return hideNear();
        await sleep(300 * fails);
      }
    }
  } finally { if (nearing === mine && !goesOn()) nearing = null; }
}

/** Until the pad is opened again. */
function hideNear() { $('near').hidden = true; $('near-switch').ariaPressed = 'false'; $('near-view').width = 0; }

function leaveNear() {
  if (!nearing) return;
  nearing.abort();
  nearing = null;
  $('near-view').width = 0;
  tell('/screens', { stop: true }).catch(() => { });
}

$('near-switch').onclick = () => {
  nearLook.on = $('near').hidden;
  localStorage.setItem('near', nearLook.on ? 'yes' : 'no');
  if (nearLook.on) return void watchNear();
  leaveNear();
  drawNear();
};
for (const [id, by] of [['near-less', -1], ['near-more', 1]]) {
  $(id).addEventListener('pointerdown', e => e.stopPropagation());
  $(id).onclick = () => {
    nearLook.step = Math.min(NEARS.length - 1, Math.max(0, nearLook.step + by));
    localStorage.setItem('near-step', nearLook.step);
    void watchNear();
  };
}
addEventListener('resize', () => { if (shown === 'touch' && nearing) void watchNear(); });

/* ---- the PC's screen ---- */

let screens = [];
let screen = 0;
let looking = null;

/** What of the screen is in view: its middle in shares of the screen, and how much larger than fitting it is. */
const eye = { x: 0.5, y: 0.5, zoom: 1 };
let picture = null;       // The last one, and which part of the screen it is of.
let mark = '';
let soon = 0;

/** Where the whole screen lies on the phone now, in dots of the page. */
function laid() {
  const canvas = $('desk-view');
  const [w, h] = [canvas.clientWidth, canvas.clientHeight];
  const size = screens[screen] ?? { w: 16, h: 9 };
  const less = Math.min(w / size.w, h / size.h) * eye.zoom;
  const [wide, high] = [size.w * less, size.h * less];

  // Never past its edges. And what is smaller than the phone is in the middle.
  const half = [Math.min(0.5, w / wide / 2), Math.min(0.5, h / high / 2)];
  eye.x = Math.min(1 - half[0], Math.max(half[0], eye.x));
  eye.y = Math.min(1 - half[1], Math.max(half[1], eye.y));
  return { w, h, wide, high, left: w / 2 - eye.x * wide, top: h / 2 - eye.y * high };
}

function inView() {
  const { w, h, wide, high, left, top } = laid();
  const [x, y] = [Math.max(0, -left / wide), Math.max(0, -top / high)];
  return { x, y, w: Math.min(1 - x, w / wide), h: Math.min(1 - y, h / high), width: Math.min(wide, w) };
}

function drawDesk() {
  const canvas = $('desk-view');
  const { w, h, wide, high, left, top } = laid();
  const dots = devicePixelRatio || 1;
  if (canvas.width !== Math.round(w * dots) || canvas.height !== Math.round(h * dots)) [canvas.width, canvas.height] = [Math.round(w * dots), Math.round(h * dots)];
  const draws = canvas.getContext('2d');
  draws.setTransform(dots, 0, 0, dots, 0, 0);
  draws.clearRect(0, 0, w, h);
  if (picture) draws.drawImage(picture.bitmap, left + picture.x * wide, top + picture.y * high, picture.w * wide, picture.h * high);
}

/** Another part is wanted. Not at each step of a finger, but when it slows down. */
function lookElsewhere() {
  drawDesk();
  clearTimeout(soon);
  soon = setTimeout(() => { mark = ''; void watchDesk(); }, 120);
}

async function openDesk() {
  $('desk-open').disabled = true;
  try {
    let answer = await tell('/screens', {});
    if (answer.outcome === 'finger') { if (!await finger()) return; answer = await tell('/screens', {}); }
    if (answer.outcome !== 'done' || !answer.screens.length) return void say(answer.say ?? words.failed);
    ({ screens } = answer);
    screen = 0;
    Object.assign(eye, { x: 0.5, y: 0.5, zoom: 1 });
    picture = null;
    mark = '';
    show('desk');
    $('desk-next').hidden = screens.length < 2;
    for (const id of ['desk-keys', 'desk-drag', 'desk-up', 'desk-down']) $(id).hidden = !may.controls;
    $('desk-say').textContent = words.connecting;
    $('desk-view').focus();
    void watchDesk();
  } catch (e) {
    if (e instanceof NotKnown) return forgotten();
    say(e instanceof Impostor ? words.impostor : words.failed);
  } finally { $('desk-open').disabled = false; }
}
$('desk-open').onclick = openDesk;

/** One picture after the other. The PC answers when something has changed, or after two seconds with nothing. */
async function watchDesk() {
  looking?.abort();
  const mine = looking = new AbortController();
  let fails = 0;
  while (!mine.signal.aborted && shown === 'desk' && seen()) {
    const view = inView();
    const part = { x: view.x, y: view.y, w: view.w, h: view.h };
    const width = Math.max(16, Math.min(2600, Math.round(view.width * Math.min(2, devicePixelRatio || 1))));
    try {
      const bytes = await ask('/screen', { screen, ...part, width, quality: eye.zoom > 1.5 ? 75 : 65, has: mark }, { wait: 15000, stop: mine.signal });
      if (mine.signal.aborted) return;
      fails = 0;
      mark = new TextDecoder().decode(bytes.slice(0, 32));
      if (bytes.byteLength > 32) {
        const bitmap = await createImageBitmap(new Blob([bytes.slice(32)], { type: 'image/jpeg' }));
        picture?.bitmap.close();
        picture = { bitmap, ...part };
        $('desk-say').textContent = '';
        drawDesk();
      }
    } catch (e) {
      if (mine.signal.aborted) return;
      if (e instanceof NotKnown) return forgotten();
      if (e instanceof Impostor) { show('more'); return say(words.impostor); }

      // It was ended there, or the PC is locked. It says which.
      if (e instanceof Refused && e.status === 403) {
        const why = await tell('/screens', {}).catch(() => null);
        if (why?.outcome === 'done' || (why?.outcome === 'finger' && shown === 'desk' && await finger())) continue;
        if (shown === 'desk') { show('more'); say(why?.say ?? words.deskEnded, 8000); }
        return;
      }
      if (++fails > 6) { show('more'); return say(words.lost); }
      $('desk-say').textContent = words.lost;
      await sleep(400 * fails);
    }
  }
}

function leaveDesk() {
  looking?.abort();
  clearTimeout(soon);
  picture?.bitmap.close();
  picture = null;
  mark = '';
  $('desk-view').width = 0;
  $('desk-text').value = '';
  $('desk-typing').hidden = true;
  $('desk-keys').ariaPressed = $('desk-drag').ariaPressed = 'false';
  tell('/screens', { stop: true }).catch(() => { });
  if (may.controls) { held(false); toDo = []; tellHand({ do: 'stop' }); }
}
$('desk-close').onclick = () => { show('more'); $('desk-open').focus(); };
document.addEventListener('visibilitychange', () => { if (shown === 'desk') { if (seen()) { mark = ''; void watchDesk(); } else { looking?.abort(); if (isHolding) held(false); } } });
addEventListener('resize', () => { if (shown === 'desk') lookElsewhere(); });

/** Which place of the screen is under this place of the phone, or null beside it. */
function under(x, y) {
  const box = $('desk-view').getBoundingClientRect();
  const { wide, high, left, top } = laid();
  const [px, py] = [(x - box.left - left) / wide, (y - box.top - top) / high];
  return px < 0 || py < 0 || px > 1 || py > 1 ? null : { screen, left: px, top: py };
}

function pointAt(at) {
  // Places are no ways: the newest counts, and an older one that has not gone yet is no use.
  const last = toDo.at(-1);
  if (last?.place) last.ask = at; else toDo.push({ do: 'at', place: true, ask: at });
  sendHand();
}

const zoomBy = by => { eye.zoom = Math.min(8, Math.max(1, eye.zoom * by)); lookElsewhere(); };
$('desk-more').onclick = () => zoomBy(1.5);
$('desk-less').onclick = () => zoomBy(1 / 1.5);
$('desk-next').onclick = () => { screen = (screen + 1) % screens.length; Object.assign(eye, { x: 0.5, y: 0.5, zoom: 1 }); picture?.bitmap.close(); picture = null; lookElsewhere(); };
$('desk-up').onclick = () => tellHand({ down: -360 });
$('desk-down').onclick = () => tellHand({ down: 360 });
$('desk-drag').onclick = () => { const on = $('desk-drag').ariaPressed !== 'true'; $('desk-drag').ariaPressed = String(on); say(on ? words.deskDragOn : words.deskDragOff); };
$('desk-keys').onclick = () => {
  const on = $('desk-typing').hidden;
  $('desk-typing').hidden = !on;
  $('desk-keys').ariaPressed = String(on);
  if (on) $('desk-text').focus();
  lookElsewhere();
};
function typeAtDesk() {
  const letters = [...$('desk-text').value];
  $('desk-text').value = '';
  for (let at = 0; at < letters.length; at += 400) tellHand({ do: 'type', what: letters.slice(at, at + 400).join('') });
  return letters.length > 0;
}
$('desk-type').onclick = () => { typeAtDesk(); $('desk-text').focus(); };
$('desk-text').onkeydown = e => {
  if (e.key !== 'Enter' || e.isComposing) return;
  e.preventDefault();
  if (!typeAtDesk()) tellHand({ do: 'key', what: 'enter' });
};

/* A touch is a click there, a finger that stays the other button. One finger moves the view, two make it larger, and with "drag" one finger drags. */
const touches = new Map();
let pinch = null;
let desk = { moved: false, dragging: false, stays: 0, from: null };

$('desk-view').addEventListener('pointerdown', e => {
  if (e.pointerType === 'mouse' && e.button) return;
  e.preventDefault();
  $('desk-view').setPointerCapture(e.pointerId);
  touches.set(e.pointerId, [e.clientX, e.clientY]);
  if (touches.size === 1) {
    desk = { moved: false, dragging: false, stays: 0, from: [e.clientX, e.clientY] };
    const at = under(e.clientX, e.clientY);
    if (may.controls && at) desk.stays = setTimeout(() => { desk.moved = true; buzz(25); pointAt(at); tellHand({ do: 'menu' }); }, 600);
  } else {
    clearTimeout(desk.stays);
    if (desk.dragging) { grip(false); desk.dragging = false; }
    desk.moved = true;
    pinch = spread();
  }
});

const spread = () => { const [a, b] = [...touches.values()]; return { far: Math.max(20, Math.hypot(a[0] - b[0], a[1] - b[1])), x: (a[0] + b[0]) / 2, y: (a[1] + b[1]) / 2 }; };

$('desk-view').addEventListener('pointermove', e => {
  const was = touches.get(e.pointerId);
  if (!was) return;
  touches.set(e.pointerId, [e.clientX, e.clientY]);
  if (touches.size > 1) {
    const now = spread();
    const { wide, high, left, top } = laid();
    const box = $('desk-view').getBoundingClientRect();

    // What was between the fingers stays between them.
    const [px, py] = [(pinch.x - box.left - left) / wide, (pinch.y - box.top - top) / high];
    const zoom = Math.min(8, Math.max(1, eye.zoom * now.far / pinch.far));
    const grows = zoom / eye.zoom;
    eye.zoom = zoom;
    eye.x = px - (now.x - box.left - box.width / 2) / (wide * grows);
    eye.y = py - (now.y - box.top - box.height / 2) / (high * grows);
    pinch = now;
    return lookElsewhere();
  }
  if (!desk.moved) {
    if (Math.hypot(e.clientX - desk.from[0], e.clientY - desk.from[1]) <= STILL) return;
    desk.moved = true;
    clearTimeout(desk.stays);
    const at = under(...desk.from);
    if (may.controls && at && $('desk-drag').ariaPressed === 'true') { desk.dragging = true; pointAt(at); grip(true); }
  }
  if (desk.dragging) { const at = under(e.clientX, e.clientY); if (at) pointAt(at); return; }
  const { wide, high } = laid();
  eye.x -= (e.clientX - was[0]) / wide;
  eye.y -= (e.clientY - was[1]) / high;
  lookElsewhere();
});

for (const over of ['pointerup', 'pointercancel']) {
  $('desk-view').addEventListener(over, e => {
    if (!touches.delete(e.pointerId) || touches.size) return;
    clearTimeout(desk.stays);
    if (desk.dragging) { desk.dragging = false; grip(false); return; }
    if (over !== 'pointerup' || desk.moved) return;
    const at = under(e.clientX, e.clientY);
    if (!at) return;
    if (!may.controls) return void say(words.deskOnly);
    buzz(10);
    pointAt(at);
    tellHand({ do: 'click' });
  });
}
$('desk-view').addEventListener('contextmenu', e => e.preventDefault());
$('desk-view').addEventListener('wheel', e => { e.preventDefault(); if (may.controls) tellHand({ down: e.deltaY }); }, { passive: false });

/* ---- the parts of the menu ---- */

const TABS = ['share', 'control', 'pc', 'look'];
let tab = 'share';
function pick(name) {
  tab = !$('tab-' + name).hidden ? name : may.guest ? 'look' : 'share';
  for (const one of TABS) {
    $('part-' + one).hidden = one !== tab;
    $('tab-' + one).ariaSelected = String(one === tab);
    $('tab-' + one).tabIndex = one === tab ? 0 : -1;
  }
  scrollTo(0, 0);
  if (tab === 'share' && !may.guest) listFiles();
  if (tab === 'look') drawPcs();
  if (tab === 'pc') watchPc();
}
for (const one of TABS) $('tab-' + one).onclick = () => pick(one);
$('tabs').addEventListener('keydown', e => {
  const step = { ArrowRight: 1, ArrowLeft: -1 }[e.key];
  if (!step) return;
  const there = TABS.filter(t => !$('tab-' + t).hidden);
  pick(there[(there.indexOf(tab) + step + there.length) % there.length]);
  $('tab-' + tab).focus();
});

function openMore(name) {
  show('more');
  pick(name);
  $('more-title').focus({ preventScroll: true });
}

$('menu').onclick = () => openMore(tab);
$('share').onclick = () => openMore('share');

/* ---- how the PC is doing ---- */

const PAST = 60;
const past = { cpu: [], memory: [], down: [], up: [] };
let watching = null;
let lookedAt = 0;

const canWatch = () => shown === 'more' && tab === 'pc' && seen();
const percent = n => `${Math.round(n)}%`;
const rate = n => size(n).replace(/^1 KB$/, n < 512 ? '0 KB' : '1 KB') + '/s';
const fill = (text, ...with_) => with_.reduce((t, w, i) => t.replace(`{${i}}`, w), text);

/** Asks once a second while it is on show, and not at all otherwise. */
function watchPc() {
  watching ??= (async () => {
    // A gap would be drawn as if nothing had happened in it.
    if (performance.now() - lookedAt > 5000) for (const list of Object.values(past)) list.length = 0;
    while (canWatch()) {
      try {
        const pc = await tell('/pc', {});
        lookedAt = performance.now();
        if (canWatch()) showPc(pc);
      } catch (e) {
        if (e instanceof NotKnown) return forgotten();
        if (!(e instanceof Refused)) await sleep(2000);
      }
      await sleep(1000);
    }
  })().finally(() => { watching = null; });
}
document.addEventListener('visibilitychange', () => { if (canWatch()) watchPc(); });

function showPc(pc) {
  const add = (list, n) => { list.push(n); if (list.length > PAST) list.shift(); };
  add(past.cpu, pc.cpu);
  add(past.memory, pc.memory);
  $('pc-cpu-now').textContent = percent(pc.cpu);
  $('pc-memory-now').textContent = percent(pc.memory);
  $('pc-memory-is').textContent = fill(words.of, size(pc.memoryUsed), size(pc.memoryTotal));
  graph($('pc-cpu-graph'), words.pcProcessor, [past.cpu], 100, percent);
  graph($('pc-memory-graph'), words.pcMemory, [past.memory], 100, percent);

  $('pc-net').hidden = !pc.net;
  if (pc.net) {
    add(past.down, pc.net.down);
    add(past.up, pc.net.up);
    $('pc-down').textContent = rate(pc.net.down);
    $('pc-up').textContent = rate(pc.net.up);

    // Never so near that a trickle looks like a flood.
    graph($('pc-net-graph'), words.pcNet, [past.down, past.up], Math.max(128 * 1024, ...past.down, ...past.up), rate);
  }

  showParts(pc);
  $('pc-programs-say').hidden = !!pc.programs?.length;
  $('pc-programs-say').textContent = pc.tells ? words.pcBusyWait : words.pcBusyNo;
  const most = Math.max(10, ...(pc.programs ?? []).map(p => p.busy));
  $('pc-programs-list').replaceChildren(...(pc.programs ?? []).map(p => row(p.name, `${p.busy.toFixed(1)}% · ${size(p.memory)}`, p.busy / most)));

  $('pc-drives').hidden = !pc.drives.length;
  $('pc-drives-list').replaceChildren(...pc.drives.map(d => {
    const item = row(d.name, fill(words.pcFree, size(d.free), size(d.total)), 1 - d.free / d.total);
    const does = pc.parts?.disks.find(x => x.name === d.name);
    if (does) item.append(facts([
      [words.pcReads, does.read != null && rate(does.read)],
      [words.pcWrites, does.written != null && rate(does.written)],
      [words.pcWrittenSince, does.writtenSince != null && size(does.writtenSince)],
      [words.pcWrittenEver, does.writtenEver != null && size(does.writtenEver)],
    ], 'line-two'));
    return item;
  }));

  const rest = [];
  const hours = Math.floor(pc.running / 3600);
  rest.push([words.pcRunning, hours >= 48 ? fill(words.pcDays, Math.floor(hours / 24), hours % 24) : fill(words.pcHours, hours, Math.floor(pc.running / 60) % 60)]);
  $('pc-rest-list').replaceChildren(...rest.flatMap(([name, value]) => [make('dt', '', name), make('dd', '', value)]));
}

/** Names and values below each other, without those the PC has nothing for. */
function facts(list, how = '', into = make('dl')) {
  if (how) into.className = how;
  into.replaceChildren(...list.filter(([, value]) => value).flatMap(([name, value]) => [make('dt', '', name), make('dd', '', String(value))]));
  return into;
}

/** An Islet from before has no parts. Then only what it does say is here. */
function showParts({ parts, heat, gpu, power }) {
  const degrees = n => n != null && `${Math.round(n)} °C`;
  const watts = n => n != null && `${Math.abs(n).toFixed(Math.abs(n) < 10 ? 1 : 0)} W`;
  const { processor: cpu, memory, graphics = [], link, battery, devices } = parts ?? {};
  $('pc-cpu-is').textContent = cpu?.name ?? '';
  facts([
    [words.pcHeat, degrees(heat)],
    [words.pcClock, cpu?.gigahertz && `${cpu.gigahertz.toFixed(2)} GHz`],
    [words.pcUses, watts(cpu?.watts)],
    [words.pcCores, cpu && fill(words.pcThreads, cpu.cores, cpu.threads)],
    [words.pcTasks, cpu?.running],
  ], '', $('pc-cpu-more'));

  // The one that says more about itself is asked only while the PC is plugged in.
  const cards = graphics.map(g => ({ name: g.name, busy: g.busy, heat: gpu?.name === g.name ? gpu.heat : null }));
  if (gpu && !cards.some(c => c.name === gpu.name)) cards.push(gpu);
  $('pc-gpu').hidden = !cards.length;
  $('pc-gpu-list').replaceChildren(...cards.map(c => row(c.name, [c.busy != null && percent(c.busy), degrees(c.heat)].filter(Boolean).join(' · '), (c.busy ?? 0) / 100)));

  facts(memory ? [
    [words.pcPressure, [words.pcEasy, words.pcTight, words.pcShort][memory.pressure]],
    [words.pcSqueezed, size(memory.squeezed)],
    [words.pcCached, size(memory.cached)],
    [words.pcSwap, memory.swapTotal && fill(words.of, size(memory.swapUsed), size(memory.swapTotal))],
    [words.pcPromised, memory.promisedMost && fill(words.of, size(memory.promised), size(memory.promisedMost))],
  ] : [], '', $('pc-memory-more'));

  $('pc-power').hidden = !power;
  if (power) {
    const { minutes: m } = power;
    $('pc-power-now').textContent = percent(power.percent);
    $('pc-power-is').textContent = power.charging ? words.pcCharging : power.plugged ? words.pcPlugged : words.pcOnBattery;
    $('pc-power-bar').style.setProperty('--v', power.percent / 100);
    facts([
      [words.pcLasts, !power.plugged && m && fill(words.pcLeft, Math.floor(m / 60), m % 60)],
      [battery?.watts > 0 ? words.pcGets : words.pcUses, battery?.watts && watts(battery.watts)],
      [words.pcHeat, degrees(battery?.heat)],
      [words.pcHealth, battery?.health && percent(battery.health)],
      [words.pcCycles, battery?.cycles],
      [words.pcHolds, battery?.fullWattHours && battery.newWattHours && fill(words.pcHoldsOf, battery.fullWattHours, battery.newWattHours)],
    ], '', $('pc-power-more'));
  }

  facts(link ? [
    [words.pcLink, [link.isWireless ? words.pcWifi : words.pcCable, link.speed > 0 && `${link.speed >= 1e9 ? link.speed / 1e9 + ' Gb/s' : Math.round(link.speed / 1e6) + ' Mb/s'}`].filter(Boolean).join(' · ')],
    [words.pcDownSince, size(link.downSince)],
    [words.pcUpSince, size(link.upSince)],
  ] : [], '', $('pc-net-more'));

  $('pc-devices').hidden = !devices;
  if (devices) {
    const one = (name, value) => { const item = make('li'); item.append(make('span', '', name), make('b', '', value)); return item; };
    $('pc-devices-list').replaceChildren(
      ...devices.usb.map(name => one(name, 'USB')),
      ...devices.charges.map(c => one(c.name, percent(c.percent))),
      one(words.pcCount, String(devices.usb.length + (devices.bluetooth ?? 0))));
  }
}

function row(name, value, share) {
  const item = make('li');
  const meter = make('span', 'meter');
  meter.ariaHidden = 'true';
  const bar = make('i');
  bar.style.setProperty('--v', Math.min(1, Math.max(0, share)));
  meter.append(bar);
  item.append(make('span', '', name), make('b', '', value), meter);
  return item;
}

/** The last minute as lines, the newest at the right edge. The finger on it reads one moment. */
function graph(box, name, lists, most, say_) {
  const x = (list, i) => 100 - (list.length - 1 - i) * 100 / (PAST - 1);
  const y = n => 38 - Math.min(1, n / most) * 36;
  const way = list => list.map((n, i) => `${i ? 'L' : 'M'}${x(list, i).toFixed(2)} ${y(n).toFixed(2)}`).join('');
  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('viewBox', '0 0 100 40');
  svg.setAttribute('preserveAspectRatio', 'none');
  svg.setAttribute('role', 'img');
  svg.setAttribute('aria-label', `${name}. ${words.pcMinute}: ${lists.map(l => say_(Math.min(...l)) + ' – ' + say_(Math.max(...l))).join(', ')}`);
  svg.append(stroke('rule', 'M0 2H100'), stroke('rule', 'M0 20H100'), stroke('rule', 'M0 38H100'));
  if (lists.length === 1) svg.append(stroke('under', `${way(lists[0])}L100 38L${x(lists[0], 0).toFixed(2)} 38Z`));
  lists.forEach((list, n) => svg.append(stroke('ab'[n], way(list))));
  box.querySelector('svg')?.remove();
  box.prepend(svg);
  let label = box.querySelector('.most');
  if (!label) {
    label = make('span', 'most');
    label.ariaHidden = 'true';
    box.append(label);
    const over = () => { box.asked = null; box.querySelectorAll('.tip, .at').forEach(e => e.remove()); };
    for (const type of ['pointerdown', 'pointermove']) box.addEventListener(type, e => {
      const { left, width } = box.getBoundingClientRect();
      box.asked = Math.min(1, Math.max(0, (e.clientX - left) / width));
      box.read();
    });
    for (const type of ['pointerleave', 'pointercancel']) box.addEventListener(type, over);
  }
  label.textContent = say_(most);
  box.read = () => {
    if (box.asked == null) return;
    const back = Math.round((1 - box.asked) * (PAST - 1));
    const there = lists.map(l => l[l.length - 1 - back]).filter(n => n !== undefined);
    box.querySelectorAll('.tip, .at').forEach(e => e.remove());
    if (!there.length) return;
    const [mark, tip] = [make('span', 'at'), make('span', 'tip', there.map(say_).join(' / '))];
    const at = 100 - back * 100 / (PAST - 1);
    mark.style.left = at + '%';
    tip.style.left = Math.min(82, Math.max(18, at)) + '%';
    box.append(mark, tip);
  };
  box.read();
}

/* ---- how the page looks, on this phone alone ---- */

const THEMES = { night: words => words.themeNight, black: words => words.themeBlack, light: words => words.themeLight, ocean: words => words.themeOcean, forest: words => words.themeForest, sunset: words => words.themeSunset, strong: words => words.themeStrong };

/** Its background, a tile and what is chosen, as in deck.css. */
const SHOWN = { night: '#111017 #2a2833 #7dd3fc', black: '#000 #1a1a1e #7dd3fc', light: '#eeedf4 #fff #0b5cad', ocean: '#071420 #173244 #5eead4', forest: '#0b140e #1f3226 #bef264', sunset: '#1a0f14 #3a2630 #fdba74', strong: '#000 #fff #ffe500' };
const TEXTS = { usual: words => words.textUsual, large: words => words.textLarge, largest: words => words.textLargest };

const TICKS = [['names', 'names'], ['moves', 'moves'], ['buzz', 'buzz'], ['reach', 'reach'], ['pair', 'pair-pages'], ['rest', 'rest'], ['follow', 'follow'], ['bar', 'bar-on']];

function dress() {
  const root = document.documentElement.dataset;
  root.theme = look.theme;
  root.text = look.text;
  root.names = look.names ? 'yes' : 'no';
  root.moves = look.moves ? 'yes' : 'no';
  root.reach = look.reach ? 'yes' : 'no';
  document.querySelector('meta[name=theme-color]').content = SHOWN[look.theme].split(' ')[0];
}

function change(what) {
  Object.assign(look, what);
  localStorage.setItem('look', JSON.stringify(look));
  dress();
  drawLook();
  if ('bar' in what) showBar();
  if ('moves' in what && deck) draw();    // Pictures that move, or stand still.
}

function drawLook() {
  const choices = (box, all, key) => {
    const kept = box.contains(document.activeElement);
    box.replaceChildren(...Object.entries(all).map(([id, name]) => {
      const button = make('button');
      button.type = 'button';
      button.setAttribute('role', 'radio');
      button.ariaChecked = String(look[key] === id);
      button.tabIndex = look[key] === id ? 0 : -1;
      if (key === 'theme') {
        const sample = make('i');
        SHOWN[id].split(' ').forEach((c, i) => sample.style.setProperty('--' + 'xyz'[i], c));
        button.append(sample);
      }
      button.append(make('span', '', name(words)));
      button.onclick = () => change({ [key]: id });
      button.onkeydown = e => {
        const step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key];
        if (!step) return;
        e.preventDefault();
        const ids = Object.keys(all);
        change({ [key]: ids[(ids.indexOf(id) + step + ids.length) % ids.length] });
      };
      return button;
    }));
    if (kept) box.querySelector('[aria-checked=true]').focus();
  };
  choices($('themes'), THEMES, 'theme');
  choices($('texts'), TEXTS, 'text');
  for (const [key, id] of TICKS) $(id).checked = look[key];
  $('buzz-row').hidden = !navigator.vibrate;
}
for (const [key, id] of TICKS) $(id).onchange = () => { change({ [key]: $(id).checked }); if (key === 'pair' && deck) draw(); };
$('more-close').onclick = () => { clipSay(''); showCopied(''); show('deck'); $('menu').focus(); };

let filesAt = -1e9;
let largest = 0;
async function listFiles() {
  filesAt = performance.now();
  let said;
  try { said = await tell('/files', {}); } catch { return; }
  largest = said.largest;
  $('no-files').hidden = said.files.length > 0;

  // Rows that stay are left alone: one of them may have the focus, or be on its way.
  const box = $('files');
  const have = new Map([...box.children].map(row => [row.dataset.file, row]));
  for (const file of said.files) {
    if (have.delete(file.id)) continue;
    const row = make('li');
    row.dataset.file = file.id;
    row.file = file;
    const get = make('button', '', words.get);
    get.type = 'button';
    get.ariaLabel = `${words.get}: ${file.name}`;
    const state = make('small', '', size(file.size));
    get.onclick = () => fetchFile(file, get, state, row);
    row.append(make('span', '', file.name), get, state);
    box.append(row);
  }
  for (const gone of have.values()) gone.remove();
  $('files-all').hidden = !direct || said.files.length < 2;
  offerFiles(said.files);
}

/* ---- the PC sends something: it is offered wherever the page is, as one phone does to another ---- */

/** What was offered here once, also before the page was loaded anew. */
const offered = new Set((() => { try { return JSON.parse(localStorage.getItem('offered')) ?? []; } catch { return []; } })());
let gifts = [];
function offerFiles(files) {
  const there = new Set(files.map(f => f.id));
  const fresh = files.filter(f => !offered.has(f.id));
  gifts = [...gifts.filter(f => there.has(f.id)), ...fresh];
  for (const file of fresh) offered.add(file.id);
  if (fresh.length) try { localStorage.setItem('offered', JSON.stringify([...offered].slice(-200))); } catch { /* Then it is offered again the next time. */ }
  if (!gifts.length) { $('gift').hidden = true; return; }
  if (!fresh.length) return;

  // They are in front of whoever looks at the list already.
  if (shown === 'more' && tab === 'share') { gifts = []; return; }
  const [one] = gifts;
  const isOne = gifts.length === 1;
  $('gift').classList.remove('bad');
  $('gift-from').textContent = fill(words.giftFrom, deck?.pc ?? '');
  $('gift-name').textContent = isOne ? one.name : fill(words.giftMany, gifts.length);
  $('gift-state').textContent = size(gifts.reduce((all, f) => all + f.size, 0));
  const get = $('gift-get');
  get.disabled = false;
  get.textContent = isOne ? words.save : words.giftLook;
  get.onclick = isOne ? () => fetchFile(one, get, $('gift-state'), $('gift'), () => setTimeout(() => { if (gifts[0] === one) noGift(); }, 1500)) : () => { noGift(); openMore('share'); };
  $('gift').hidden = false;
  buzz([30, 60, 30]);
}
function noGift() { gifts = []; $('gift').hidden = true; }
$('gift-later').onclick = noGift;

/** Every file that waits, in one go. */
$('files-all').onclick = async () => {
  const [button, rows] = [$('files-all'), [...$('files').children]];
  button.disabled = true;
  try {
    const all = [];
    for (const row of rows) all.push(await wholeOf(row.file, row.querySelector('small')));
    for (const [i, row] of rows.entries()) row.querySelector('small').textContent = `${size(all[i].size)} · ${words.ready}`;
    if (!mustShare(all)) { for (const one of all) keep(one); return; }
    button.textContent = words.save;
    button.onclick = async () => { if (!await shareOut(all)) return; button.textContent = words.getAll; button.onclick = before; };
  } catch (e) { say(e instanceof Impostor ? words.changed : words.failed); } finally { button.disabled = false; }
};
const before = $('files-all').onclick;

async function fetchFile(file, button, state, row, over) {
  button.disabled = true;
  row.classList.remove('bad');
  const done = make('a');
  try {
    if (direct) { await fetchPieces(file, state, button, over); return; }
    if (file.size > 32 * 1024 * 1024) {
      // Too big to hold in the page while its seal is checked. The browser saves it by
      // itself, from a link that works once.
      const { ticket } = await tell('/ticket', { id: file.id });
      done.href = '/file/' + ticket;
      done.download = file.name;
      done.click();
    } else {
      state.textContent = words.getting;
      const bytes = await ask('/fetch', { id: file.id }, { wait: 120000 });
      const url = URL.createObjectURL(new Blob([bytes], { type: 'application/octet-stream' }));
      done.href = url;
      done.download = file.name;
      done.click();
      setTimeout(() => URL.revokeObjectURL(url), 60000);
    }
    state.textContent = `${size(file.size)} · ${words.done}`;
    over?.();
  } catch (e) {
    row.classList.add('bad');
    state.textContent = e instanceof Impostor ? words.changed : words.failed;
  } finally { button.disabled = false; }
}

const FILE_PIECE = 4 * 1024 * 1024;

/** The straight way has no links a browser could save from. So all of it comes through here, each piece sealed, and is put together. */
async function wholeOf(file, state) {
  const parts = [];
  for (let from = 0; from < file.size;) {
    state.textContent = words.of.replace('{0}', size(from)).replace('{1}', size(file.size));
    const at = from;
    const bytes = await patiently(() => ask('/piece', { id: file.id, from: at, size: file.size }, { wait: 60000 }));
    if (bytes.byteLength !== Math.min(FILE_PIECE, file.size - from)) throw new Impostor();
    parts.push(new Blob([bytes]));
    from += bytes.byteLength;
  }
  return new File(parts, file.name, { type: 'application/octet-stream' });
}

/** What an iPhone has to be told, or it offers no "Save Image". Anything else is only a file. */
const SORTS = { jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', gif: 'image/gif', webp: 'image/webp', heic: 'image/heic', mp4: 'video/mp4', mov: 'video/quicktime', pdf: 'application/pdf', mp3: 'audio/mpeg', m4a: 'audio/mp4', txt: 'text/plain' };
const sorted = file => new File([file], file.name, { type: SORTS[/\.(\w+)$/.exec(file.name)?.[1].toLowerCase()] ?? 'application/octet-stream' });

// An app on an iPhone's home screen has no downloads. It has the Share sheet, with "Save to
// Files" in it, and that opens only for a touch, which the one that began this no longer is.
const mustShare = files => isApple && isApp && !!navigator.canShare?.({ files: files.map(sorted) });
const shareOut = async files => { try { await navigator.share({ files: files.map(sorted) }); return true; } catch { return false; /* closed without choosing */ } };

function keep(whole) {
  const url = URL.createObjectURL(whole);
  Object.assign(make('a'), { href: url, download: whole.name }).click();
  setTimeout(() => URL.revokeObjectURL(url), 60000);
}

async function fetchPieces(file, state, button, over) {
  const whole = await wholeOf(file, state);
  if (mustShare([whole])) {
    state.textContent = `${size(file.size)} · ${words.ready}`;
    const [name, first] = [button.textContent, button.onclick];
    button.textContent = words.save;
    button.onclick = async () => {
      if (!await shareOut([whole])) return;
      button.textContent = name;
      button.onclick = first;
      state.textContent = `${size(file.size)} · ${words.done}`;
      over?.();
    };
    return;
  }
  keep(whole);
  state.textContent = `${size(file.size)} · ${words.done}`;
  over?.();
}

const PART = 512 * 1024;
for (const id of ['chosen', 'photos']) $(id).onchange = () => { const files = [...$(id).files]; $(id).value = ''; sendFiles(files); };
$('photo').onchange = () => { const files = [...$('photo').files]; $('photo').value = ''; sendFiles(files.map(f => named(f, words.photoName, /\.\w+$/.exec(f.name)?.[0] ?? '.jpg'))); };

/** "Photo 2026-12-28 10.15.03.jpg": phones call every photo "image.jpg", and a colon is no letter for a file. */
const stamp = () => { const now = new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString(); return `${now.slice(0, 10)} ${now.slice(11, 19).replaceAll(':', '.')}`; };
const named = (blob, name, ending) => new File([blob], `${name} ${stamp()}${ending}`, { type: blob.type });

/* The ring round the PC: how far all that is on its way is, however many times something was added. */
const load = { all: 0, there: 0, bad: 0, runs: 0 };
let ticked = 0;
function drawLoad() {
  $('send-face').style.setProperty('--far', load.all ? Math.min(100, load.there / load.all * 100).toFixed(1) : 0);
  $('send-how').textContent = load.runs ? fill(words.of, size(load.there), size(load.all)) : words.sendHow;
}

/** Large pictures cost more to open than they are worth here. */
function little(file) {
  if (!file.type.startsWith('image/') || file.size > 12 * 1024 * 1024) { const none = make('i', '', /\.(\w{1,4})$/.exec(file.name)?.[1].toUpperCase() ?? ''); none.ariaHidden = 'true'; return none; }
  const picture = make('img');
  picture.alt = '';
  picture.src = URL.createObjectURL(file);
  picture.onload = picture.onerror = () => URL.revokeObjectURL(picture.src);
  return picture;
}

async function sendFiles(files) {
  if (!files.length) return;
  if (!load.runs) Object.assign(load, { all: 0, there: 0, bad: 0 });
  load.runs++;
  load.all += files.reduce((all, f) => all + f.size, 0);
  clearTimeout(ticked);
  $('send').classList.remove('sent');
  drawLoad();
  const rows = files.map(file => {
    const row = make('li');
    const state = make('small', '', size(file.size));
    const bar = make('progress');
    Object.assign(bar, { max: Math.max(1, file.size), value: 0, ariaLabel: file.name });
    row.append(little(file), make('span', '', file.name), state, bar);
    $('sending').prepend(row);
    return { file, row, state, bar };
  });
  for (const each of rows) if (!await sendFile(each)) load.bad++;
  if (--load.runs) return;
  drawLoad();
  if (load.bad) {
    ticked = setTimeout(() => { load.all = 0; drawLoad(); }, 3500);
    return;
  }
  $('send').classList.add('sent');
  $('send-how').textContent = words.sent;
  buzz(25);
  ticked = setTimeout(() => { $('send').classList.remove('sent'); load.all = 0; drawLoad(); }, 3500);
}

async function sendFile({ file, row, state, bar }) {

  // Several may be on their way at once, so each says only how much further it is.
  let gone = 0;
  const upTo = at => { load.there += at - gone; gone = at; drawLoad(); };
  state.textContent = words.sending;
  try {
    let answer = await patiently(() => tell('/send', { name: file.name, size: file.size }));
    if (answer.outcome !== 'ok') throw answer;
    const { id } = answer;
    for (let at = 0; at < file.size || file.size === 0;) {
      const part = new Uint8Array(await file.slice(at, at + PART).arrayBuffer());
      answer = await patiently(() => tell(`/part/${id}/${at}`, part, { wait: 60000 }));
      if (answer.outcome !== 'ok') throw answer;
      at = answer.at;
      bar.value = at;
      upTo(at);
      state.textContent = words.of.replace('{0}', size(at)).replace('{1}', size(file.size));
      if (file.size === 0) break;
    }
    state.textContent = `${size(file.size)} · ${words.sent}`;
    say(`${file.name}: ${words.sent}`);
    return true;
  } catch (e) {
    // It is no part of the whole any more.
    upTo(0);
    load.all -= file.size;
    row.classList.add('bad');
    state.textContent = e?.say ?? (e instanceof Impostor ? words.impostor : words.failed);
    say(`${file.name}: ${state.textContent}`);
    return false;
  } finally { bar.remove(); }
}

/* A note is a file like any other, so it lies where the photos are and needs nothing on the PC. */
const sendNote = text => sendFiles([named(new Blob([text.replace(/\r?\n/g, '\r\n')], { type: 'text/plain' }), words.noteName, '.txt')]);
$('note-send').onclick = async () => {
  const text = $('note').value.trim();
  if (!text) return void $('note').focus();
  $('note').value = '';
  await sendNote(text);
};

/* ---- what was shared with the deck in the phone's own menu ---- */

/** Asked first, because any website can put something there. One touch, and it is on its way. */
let hasShared = false;
async function takeShared() {
  hasShared = false;
  if (!may.receives) return;
  const box = await caches.open('islet-shared');
  const files = [];
  for (const key of await box.keys()) {
    const kept = await box.match(key);
    if (key.url.endsWith('/text')) files.push(named(await kept.blob(), words.noteName, '.txt'));
    else files.push(new File([await kept.blob()], decodeURIComponent(kept.headers.get('x-name') ?? '') || words.photoName, { type: kept.headers.get('content-type') ?? '' }));
  }
  if (!files.length) return;
  openMore('share');
  $('came').hidden = false;
  $('came-list').replaceChildren(...files.map(file => { const row = make('li'); row.append(make('span', '', file.name), make('small', '', size(file.size))); return row; }));
  $('came-send').focus();
  const over = () => { $('came').hidden = true; return caches.delete('islet-shared'); };
  $('came-send').onclick = async () => { $('came').hidden = true; await sendFiles(files); await over(); };
  $('came-no').onclick = over;
}

/* ---- a code on a box or a poster ---- */

$('barcode').onchange = async () => {
  const [photo] = $('barcode').files;
  $('barcode').value = '';
  if (!photo) return;
  $('code-got').hidden = true;
  $('code-say').textContent = words.codeLooking;
  let text = '';
  try { text = (await new BarcodeDetector().detect(await createImageBitmap(photo)))[0]?.rawValue ?? ''; } catch { /* None, then. */ }
  $('code-say').textContent = text ? '' : words.codeNone;
  if (!text) return;
  $('code-got').hidden = false;
  $('code-text').textContent = text;
  $('code-type').hidden = !may.controls;
  $('code-copy').hidden = !may.copies;
  $('code-type').onclick = async () => {
    if (may.finger && !await finger()) return;
    if (text.length > 1000) return void ($('code-say').textContent = words.clipLong);
    const isDone = await ask1({ do: 'type', what: text });
    tell('/control', { do: 'stop' }).catch(() => { });
    if (isDone) $('code-say').textContent = words.done;
  };
  $('code-copy').onclick = async () => { $('code-say').textContent = await sendCopied(text) ? words.clipSent : words.failed; };
  $('code-note').onclick = () => sendNote(text);
  $('code-text').focus();
};
if (globalThis.BarcodeDetector) BarcodeDetector.getSupportedFormats().then(all => { $('code-row').hidden = !all.length; }, () => { });

/* ---- a sheet of paper ---- */

let sheets = [];
let photo = null;
let corners = [];

$('paper').onchange = async () => {
  const [file] = $('paper').files;
  $('paper').value = '';
  if (!file) return;
  if (shown !== 'paper-page') sheets = [];
  else if (photo) await keepSheet();
  let bitmap;
  try { bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' }); } catch { return say(words.failed); }

  // More dots than this no printer shows, and a phone has only so much memory for a page.
  const less = Math.min(1, 2600 / Math.max(bitmap.width, bitmap.height));
  const canvas = $('paper-photo');
  [canvas.width, canvas.height] = [Math.round(bitmap.width * less), Math.round(bitmap.height * less)];
  const draws = canvas.getContext('2d', { willReadFrequently: true });
  draws.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();
  photo = draws.getImageData(0, 0, canvas.width, canvas.height);
  const [w, h] = [canvas.width, canvas.height];
  corners = [[0.08, 0.08], [0.92, 0.08], [0.92, 0.92], [0.08, 0.92]].map(([x, y]) => [x * w, y * h]);
  show('paper-page');
  $('paper-title').focus();
  $('paper-say').textContent = sheets.length ? fill(words.scanCount, sheets.length + 1) : '';
  drawCorners();
};

function drawCorners() {
  const box = $('paper-box');
  for (const old of box.querySelectorAll('button')) old.remove();
  const place = () => {
    $('paper-lines').setAttribute('viewBox', `0 0 ${photo.width} ${photo.height}`);
    $('paper-lines').firstElementChild.setAttribute('d', `M${corners.map(c => c.join(' ')).join('L')}Z`);
    box.querySelectorAll('button').forEach((b, i) => { b.style.left = `${corners[i][0] / photo.width * 100}%`; b.style.top = `${corners[i][1] / photo.height * 100}%`; });
  };
  corners.forEach((_, i) => {
    const grip = make('button');
    grip.type = 'button';
    grip.ariaLabel = fill(words.scanCorner, i + 1);
    const to = (x, y) => { corners[i] = [Math.min(photo.width, Math.max(0, x)), Math.min(photo.height, Math.max(0, y))]; place(); };
    grip.onpointerdown = e => { grip.setPointerCapture(e.pointerId); e.preventDefault(); grip.focus(); };
    grip.onpointermove = e => {
      if (!grip.hasPointerCapture(e.pointerId)) return;
      const r = $('paper-photo').getBoundingClientRect();
      to((e.clientX - r.left) / r.width * photo.width, (e.clientY - r.top) / r.height * photo.height);
    };
    grip.onkeydown = e => {
      const by = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[e.key];
      if (!by) return;
      e.preventDefault();
      to(corners[i][0] + by[0] * photo.width / 100, corners[i][1] + by[1] * photo.width / 100);
    };
    box.append(grip);
  });
  place();
}

/** The sheet as it is now, behind those there are. False when the corners are crossed. */
async function keepSheet() {
  $('paper-say').textContent = words.scanWorks;
  await sleep(30);
  const { flatten } = await import('./scan.js');
  const flat = flatten(photo, corners, $('paper-white').checked);
  if (!flat) { $('paper-say').textContent = words.scanCrossed; return false; }
  const canvas = make('canvas');
  [canvas.width, canvas.height] = [flat.width, flat.height];
  canvas.getContext('2d').putImageData(flat, 0, 0);
  const blob = await new Promise(yes => canvas.toBlob(yes, 'image/jpeg', 0.82));
  sheets.push({ jpeg: new Uint8Array(await blob.arrayBuffer()), width: flat.width, height: flat.height });
  photo = null;
  return true;
}

$('paper-send').onclick = async () => {
  $('paper-send').disabled = true;
  try {
    if (photo && !await keepSheet()) return;
    const { pdf } = await import('./scan.js');
    const file = named(pdf(sheets), words.scanName, '.pdf');
    leavePaper();
    await sendFiles([file]);
  } catch { say(words.failed); } finally { $('paper-send').disabled = false; }
};
function leavePaper() { [sheets, photo] = [[], null]; $('paper-photo').width = 0; openMore('share'); }
$('paper-close').onclick = leavePaper;

/** A phone goes to sleep in the middle of a film. The PC keeps what it has for ten minutes. */
async function patiently(work) {
  const until = Date.now() + 9 * 60000;
  for (let wait = 500; ; wait = Math.min(wait * 1.6, 8000)) {
    try { return await work(); } catch (e) {
      if (!(e instanceof Lost) && !(e instanceof Refused && e.status === 503) || Date.now() > until) throw e;
      session = null;
      await sleep(wait);
    }
  }
}

/* ---- how fast the Wi-Fi is ---- */

$('run').onclick = async () => {
  $('run').disabled = true;
  $('speeds').replaceChildren();
  const add = (name, value) => $('speeds').append(make('dt', '', name), make('dd', '', value));
  const timed = async work => { const from = performance.now(); await work(); return performance.now() - from; };
  try {
    const trips = [];
    for (let i = 0; i < 12; i++) trips.push(await timed(() => ask('/files', {})));
    const trip = trips.slice(2).sort((a, b) => a - b)[5];
    add(words.delay, trip.toFixed(trip < 10 ? 1 : 0));

    const down = bytes => ask('/speed/down', { bytes }, { wait: 60000, replyHash: '-' });
    add(words.down, await fastest(down, trip, timed));

    const noise = new Uint8Array(32 * 1024 * 1024);
    for (let at = 0; at < noise.length; at += 65536) crypto.getRandomValues(noise.subarray(at, at + 65536));
    const up = bytes => ask('/speed/up', noise.subarray(0, bytes), { wait: 60000, bodyHash: '0'.repeat(64) });
    add(words.up, await fastest(up, trip, timed));
  } catch (e) { add(e instanceof Impostor ? words.impostor : words.failed, ''); }
  finally { $('run').disabled = false; }
};

/** Twice as much each time until it takes long enough to measure, and then twice more. */
async function fastest(work, trip, timed) {
  let bytes = 1024 * 1024;
  let took = await timed(() => work(bytes));
  while (took < 1200 && bytes < 32 * 1024 * 1024) {
    bytes *= 2;
    took = await timed(() => work(bytes));
  }
  for (let i = 0; i < 2; i++) took = Math.min(took, await timed(() => work(bytes)));
  const speed = bytes * 8 / Math.max(1, took - trip) / 1000;
  return speed.toFixed(speed < 10 ? 1 : 0);
}

/* ---- the screen ---- */

let lock = null;
let locking = false;
async function keepAwake() {
  const wanted = $('awake').checked && seen() && (shown === 'deck' || shown === 'more' || shown === 'touch');
  if (!('wakeLock' in navigator)) { $('awake').disabled = true; $('awake').checked = false; $('awake-say').textContent = words.awakeNo; return; }
  if (!wanted) { lock?.release(); lock = null; return; }
  if (locking || (lock && !lock.released)) return;
  locking = true;
  try {
    lock = await navigator.wakeLock.request('screen');
    $('awake-say').textContent = '';
  } catch { $('awake-say').textContent = words.awakeRefused; }
  finally { locking = false; }
}
$('awake').checked = localStorage.getItem('awake') !== 'no';
$('awake').onchange = () => { localStorage.setItem('awake', $('awake').checked ? 'yes' : 'no'); keepAwake(); };

// Some browsers want a touch first, and some let go of it now and then.
document.addEventListener('pointerup', () => keepAwake(), { passive: true });

if (document.documentElement.requestFullscreen) {
  $('whole').hidden = false;
  $('whole').onclick = () => {
    if (document.fullscreenElement) document.exitFullscreen();
    else document.documentElement.requestFullscreen({ navigationUI: 'hide' }).then(() => show('deck'), () => say(words.failed));
  };
}

/* ---- as an app ---- */

const isApple = /iPhone|iPad/.test(navigator.userAgent) || (/Macintosh/.test(navigator.userAgent) && navigator.maxTouchPoints > 1);
const isApp = navigator.standalone === true || matchMedia('(display-mode: standalone), (display-mode: fullscreen)').matches;
let offersApp = false;
let prompt = null;

/** Set once this page has handed itself over to the app on an iPhone's home screen. */
let gave = false;

addEventListener('beforeinstallprompt', e => { e.preventDefault(); prompt = e; steps(); });
addEventListener('appinstalled', () => { prompt = null; if (shown === 'install') show('deck'); });

function steps() {
  const isAndroid = /Android/.test(navigator.userAgent);
  $('app').hidden = !direct || isApp;
  $('app-install').hidden = !prompt;
  $('steps-ios').hidden = !isApple;
  $('copying').hidden = !isApple;
  $('steps-android').hidden = isApple || !isAndroid || !!prompt;
  $('steps-other').hidden = isApple || isAndroid || !!prompt;
}

async function offer() {
  steps();
  show('install');
  if (isApple) await givePass().catch(() => { });
}

$('app-show').onclick = () => offer();
$('app-later').onclick = () => show('deck');
$('app-install').onclick = async () => {
  const now = prompt;
  prompt = null;
  await now?.prompt();
  const { outcome } = await now?.userChoice ?? {};
  if (outcome === 'accepted') show('deck'); else steps();
};

/** What the app needs to be this phone, once: a pass from the PC in the place of a code. */
async function givePass() {
  const { pass } = await tell('/pass', {});
  const text = link.pack(place, pass);
  gave = true;
  await remember({ gave });
  await handOver(text).catch(() => { });
  return text;
}

$('copy').onclick = async () => {
  // The clipboard is given only to a touch, and asking the PC takes a moment. So it gets a promise.
  try {
    const text = givePass().then(t => new Blob([location.origin + location.pathname + '#' + t], { type: 'text/plain' }));
    await navigator.clipboard.write([new ClipboardItem({ 'text/plain': text })]);
    say(words.copied);
  } catch { say(words.failed); }
};

$('paste').onclick = async () => {
  let text = '';
  try { text = await navigator.clipboard.readText(); } catch { return; }
  if (!await invited(text.slice(text.indexOf('#') + 1).trim())) $('pair-say').textContent = words.pasteNot;
};

/** The frame that can see the cookie. Only once sw.js answers for it, so that nothing of it goes over the internet. */
let holding = null;
const hold = () => holding ??= (async () => {
  if (!navigator.serviceWorker) throw new Error('no worker');
  if (!navigator.serviceWorker.controller) {
    await Promise.race([new Promise(yes => navigator.serviceWorker.addEventListener('controllerchange', yes, { once: true })), sleep(8000)]);
    if (!navigator.serviceWorker.controller) throw new Error('no worker');
  }
  const frame = make('iframe');
  frame.hidden = true;
  frame.src = 'hold/';
  await new Promise((yes, no) => { frame.onload = yes; frame.onerror = no; document.body.append(frame); });
  return frame.contentDocument;
})().catch(e => { holding = null; throw e; });

/** Puts it where the app will find it, or takes it away again. */
async function handOver(text) {
  const box = await hold();
  box.cookie = `islet-deck=${text}; path=${new URL('hold/', location.href).pathname}; max-age=${text ? 86400 : 0}; secure; samesite=strict`;
}

async function handedOver() {
  return /(?:^|; )islet-deck=([\w-]+)/.exec((await hold()).cookie)?.[1] ?? '';
}

/* ---- two PCs ---- */

/** The keys of the other ones wait where this one's is. Only one PC is talked to at a time. */
async function drawPcs() {
  const others = await store.get('pcs').catch(() => null) ?? [];
  $('pcs').hidden = !direct || !others.length;
  $('pcs-list').replaceChildren(...others.map(other => {
    const row = make('li');
    const to = make('button', '', words.pcsUse);
    to.type = 'button';
    to.ariaLabel = `${words.pcsUse}: ${other.name}`;
    to.onclick = () => usePc(other);
    row.append(make('span', '', other.name), to);
    return row;
  }));
}

async function putAside(others, old = me) {
  if (old) others.push({ name: deck?.pc ?? words.anotherPc, me: old });
  await store.put('pcs', others);
}

async function usePc(other) {
  const others = (await store.get('pcs') ?? []).filter(o => o.me.id !== other.me.id);
  await putAside(others);
  leaveThis();
  me = other.me;
  ({ place = null, gave = false } = me);
  await store.put('me', me);
  start();
}

function leaveThis() {
  listening?.abort();
  link.hangUp();
  me = session = deck = place = away = null;
  gave = false;
  [version, layout, copiedTimes, may] = [0, 0, 0, {}];
  [folder, page] = [null, null];
  warned.clear();
}

/* ---- leaving ---- */

$('leave').onclick = async () => {
  if (!twice($('leave'))) return say(`${words.again}.`);
  try { await ask('/bye', {}); } catch { /* The PC can take the key away as well. Here it goes in any case. */ }
  leaveThis();
  await store.remove('me');
  const [next] = await store.get('pcs').catch(() => null) ?? [];
  if (next) usePc(next); else show('pair');
};

/* ---- beginning ---- */

if (!direct) $('connect').onclick = () => {
  const code = tidy($('code').value);
  if (code) pair(code); else $('code').focus();
};
$('code').onkeydown = e => { if (e.key === 'Enter') $('name').focus(); };
$('name').onkeydown = e => { if (e.key === 'Enter') $('connect').click(); };

/** The code comes after the # of the address, a part that browsers never send anywhere. */
function afterHash() {
  const text = location.hash.slice(1);
  if (text === 'shared') hasShared = true;
  if (location.hash) history.replaceState(null, '', location.pathname);
  return text;
}

/** The code of a picture that was scanned by a phone that has a key already, in case the PC does not know it any more. */
let codeLeft = '';

/** Somebody scanned the picture, or pasted what is in it. False when this is something else. */
async function invited(text) {
  if (!direct) {
    const code = tidy(text);
    if (code.length !== 12) return false;
    listening?.abort();
    $('code').value = code;
    show('pair');
    pair(code);
    return true;
  }
  const said = link.unpack(text);
  if (said === 'newer') { show('pair'); $('pair-say').textContent = words.newer; return true; }
  if (!said) return false;
  listening?.abort();
  link.hangUp();
  session = null;
  if (me?.place?.fingerprint === said.place.fingerprint) {
    // The same PC, at a new address perhaps. The key is as good as it was.
    place = { ...me.place, ...said.place, addresses: [...new Set([...said.place.addresses, ...me.place.addresses])].slice(0, 8) };
    await remember({ place });
    codeLeft = said.code;
    start();
  } else if (me) {
    // Anybody can make an address like this and send it. It must not take the deck away by itself.
    show('pair');
    $('pair-about').textContent = words.another;
    $('pair-form').hidden = false;
    $('connect').onclick = () => { place = said.place; pair(said.code); };
  } else {
    place = said.place;
    pair(said.code);
  }
  return true;
}

/** In the language of the phone until the PC has said in which it speaks. Words the PC does not have yet come from here. */
async function learnWords() {
  if (!direct) return (await fetch('words.json', { cache: 'no-store' })).json();
  const own = await (await fetch(/^hi\b/.test(navigator.language) ? 'words.hi.json' : 'words.en.json')).json();
  return withTheirs(own, await store.get('words').catch(() => undefined));
}

/** What the PC says goes first. One from before it kept a note of the calls is not said to have one. */
const withTheirs = (own, theirs) => theirs ? { ...own, lostSays: '', ...theirs } : own;

function label() {
  document.documentElement.lang = words.lang;
  for (const element of document.querySelectorAll('[data-w]')) element.textContent = words[element.dataset.w];
  $('back').ariaLabel = words.back;
  $('dots').ariaLabel = words.pages;
  $('menu').ariaLabel = words.menu;
  $('more-close').ariaLabel = $('touch-close').ariaLabel = $('paper-close').ariaLabel = words.close;
  $('pad').ariaLabel = words.handPad;
  $('what').ariaLabel = words.whatFor;
  $('list').ariaLabel = words.allPages;
  $('quick-open').ariaLabel = $('bar').ariaLabel = words.quick;
  $('tabs').ariaLabel = words.menu;
  drawLook();
  $('near-switch').ariaLabel = $('near-view').ariaLabel = words.near;
  $('near-less').ariaLabel = words.deskLess;
  $('near-more').ariaLabel = words.deskMore;
  $('hand-text').ariaLabel = $('hand-text').placeholder = $('desk-text').ariaLabel = $('desk-text').placeholder = words.handText;
  for (const [id, name] of [['close', words.close], ['keys', words.deskKeys], ['drag', words.deskDrag], ['up', words.deskUp], ['down', words.deskDown], ['less', words.deskLess], ['more', words.deskMore], ['next', words.deskNext], ['view', words.desk], ['bar', words.desk]]) document.getElementById('desk-' + id).ariaLabel = name;
  for (const [key, name] of [['left', words.keyLeft], ['up', words.keyUp], ['down', words.keyDown], ['right', words.keyRight]]) document.querySelector(`[data-key="${key}"]`).ariaLabel = name;
  $('pair-about').textContent = direct ? words.scanAbout : words.pairAbout;
}

async function begin() {
  if (!(look.theme in THEMES)) look.theme = 'night';
  if (!(look.text in TEXTS)) look.text = 'usual';
  dress();
  words = await learnWords();
  label();
  if (!globalThis.isSecureContext || !globalThis.crypto?.subtle) { $('wait').textContent = words.insecure; return; }

  $('name').value = await ownName();
  const text = afterHash();
  try { me = await store.get('me') ?? null; } catch { $('wait').textContent = words.noStore; return; }
  ({ place = null, gave = false } = me ?? {});
  if (direct) {
    $('code').hidden = $('code-label').hidden = true;
    $('pair-form').hidden = true;
    $('pasting').hidden = !isApple || !isApp || !navigator.clipboard?.readText;
    steps();
    navigator.serviceWorker?.register('sw.js').catch(() => { /* Then it needs the internet each time, and works all the same. */ });
  }
  if (text && !hasShared && await invited(text)) return;
  if (me) return start();

  // The first time as an app on an iPhone: Safari may have left word.
  if (direct && isApple && isApp) {
    $('wait').textContent = words.connecting;
    const left = await handedOver().catch(() => '');
    if (left && await invited(left)) return void handOver('').catch(() => { });
  }
  show('pair');
}

addEventListener('hashchange', () => { const text = afterHash(); if (hasShared) { if (shown === 'deck' || shown === 'more') takeShared(); } else if (text) invited(text); });
begin().catch(() => { $('wait').textContent = words.lost ?? 'The PC cannot be reached.'; setTimeout(() => location.reload(), 5000); });
