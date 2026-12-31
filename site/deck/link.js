// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. All rights reserved; see LICENSE in the repository root.

// The straight way to the PC: a WebRTC data channel over the home network, with no server
// between the two. Usually two pages introduce each other through one. Here the picture on the
// PC's screen has said all there is to say, so this page writes the PC's half of the
// introduction by itself. Direct/DirectDoor.cs is the other end.
//
// Away from home the picture's addresses lead nowhere. A phone that was allowed to then leaves a
// closed note for its PC with a go-between on the internet, and takes a closed one back. That is
// all the go-between does; Away/AwayNote.cs has the other end of the notes.

/** Where the go-between is, and '' while there is none. The same as in Away/AwayLine.cs, and in the connect-src of index.html. */
const HELPER = 'https://islet-deck.islet-app.workers.dev';

/**
 * No line to the PC. Why, as far as a browser lets a page know: 'offline' without a Wi-Fi,
 * 'silent' when nothing answered, 'half' when the PC heard this phone and there was no greeting.
 * From away also 'asleep' when the PC has no line to the go-between, and 'no' when it did not want to.
 */
export class Lost extends Error { constructor(why = '') { super(why); this.why = why; } }

const isOffline = () => navigator.onLine === false || ['none', 'cellular'].includes(navigator.connection?.type);

/** Where a PC is and how it is known: { addresses, port, fingerprint, word, name }. Never from a page, always from the picture or the PC. */

const KIND = 1;
const hex = bytes => Array.from(bytes, b => b.toString(16).padStart(2, '0')).join('');
const unhex = text => Uint8Array.from(text.match(/../g) ?? [], b => parseInt(b, 16));

/** Only a home network, and this computer itself for whoever tries the page on it. */
const isHome = ([a, b]) => a === 10 || (a === 172 && b >= 16 && b < 32) || (a === 192 && b === 168) || (a === 127 && ['localhost', '127.0.0.1'].includes(location.hostname));
export const isAddress = text => {
  const parts = /^\d{1,3}(\.\d{1,3}){3}$/.test(text) ? text.split('.').map(Number) : [];
  return parts.length === 4 && parts.every(p => p < 256) && isHome(parts);
};

/** What is after the "#": { place, code }, 'newer' when this page is too old for it, or null when it is something else. */
export function unpack(text) {
  let bytes;
  try { bytes = Uint8Array.from(atob(text.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0)); } catch { return null; }
  if (bytes.length < 60 || bytes.length > 200) return null;
  if (bytes[0] !== KIND) return bytes[0] < 16 ? 'newer' : null;
  const count = bytes[3];
  const at = 4 + 4 * count;
  if (count < 1 || count > 8 || bytes.length < at + 60) return null;
  const addresses = Array.from({ length: count }, (_, i) => [...bytes.subarray(4 + 4 * i, 8 + 4 * i)].join('.'));
  const code = String.fromCharCode(...bytes.subarray(at + 48));
  if (!addresses.every(isAddress) || !/^[0-9A-Z]{12,40}$/.test(code)) return null;
  return { place: { addresses, port: bytes[1] << 8 | bytes[2], fingerprint: hex(bytes.subarray(at, at + 32)), word: hex(bytes.subarray(at + 32, at + 48)) }, code };
}

/** The same the other way, for the app on an iPhone's home screen. */
export function pack({ addresses, port, fingerprint, word }, code) {
  const some = addresses.slice(0, 4);
  const bytes = [KIND, port >> 8, port & 255, some.length, ...some.flatMap(a => a.split('.').map(Number)), ...unhex(fingerprint), ...unhex(word), ...[...code].map(c => c.charCodeAt(0))];
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=/g, '');
}

/* ---- the PC's half of the introduction ---- */

// Messages, with the same numbers as in Direct/DirectPhone.cs: what kind, a number of four bytes, the rest.
const ASK = 1, BODY = 2, CANCEL = 3;
const PIECE = 16 * 1024;
const MOST_ANSWER = 64 * 1024 * 1024;

const random = count => hex(crypto.getRandomValues(new Uint8Array(count)));

/** @param doors Addresses with their ports. */
function introduce({ fingerprint, word }, doors, mid, name = random(12)) {
  // The PC knows this visit by its name, which means nothing. The word is what every knock is
  // signed with, and the fingerprint is what the PC has to prove: nobody in between can.
  return ['v=0', 'o=- 1 1 IN IP4 0.0.0.0', 's=-', 't=0 0', 'a=ice-lite', `a=group:BUNDLE ${mid}`,
    'm=application 9 UDP/DTLS/SCTP webrtc-datachannel', 'c=IN IP4 0.0.0.0', `a=mid:${mid}`, `a=ice-ufrag:${name}`, `a=ice-pwd:${word}`,
    `a=fingerprint:sha-256 ${fingerprint.toUpperCase().match(/../g).join(':')}`, 'a=setup:passive', 'a=sctp-port:5000', `a=max-message-size:${PIECE + 64}`,
    ...doors.map(([a, port], i) => `a=candidate:${i + 1} 1 udp ${2130706431 - i} ${a} ${port} typ host`), ''].join('\r\n');
}

/* ---- the notes for when it is not at home ---- */

const letters = bytes => btoa(String.fromCharCode(...new Uint8Array(bytes)));
const about = text => new TextEncoder().encode(text);

async function closeNote(key, what) {
  const iv = crypto.getRandomValues(new Uint8Array(12));
  const closed = new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv, additionalData: about('ring') }, key, about(JSON.stringify(what))));
  return letters([...iv, ...closed]);
}

async function openNote(key, note, asked) {
  const bytes = Uint8Array.from(atob(note), c => c.charCodeAt(0));
  return JSON.parse(new TextDecoder().decode(await crypto.subtle.decrypt({ name: 'AES-GCM', iv: bytes.subarray(0, 12), additionalData: about('answer ' + asked.slice(0, 16)) }, key, bytes.subarray(12))));
}

async function tellHelper(what, room, note, stop) {
  let answer;
  try { answer = await fetch(`${HELPER}/${what}/${room}`, { method: 'POST', body: note, signal: stop, cache: 'no-store', credentials: 'omit', referrerPolicy: 'no-referrer', redirect: 'error' }); } catch { throw new Lost('silent'); }
  if (answer.status !== 200) throw new Lost(answer.status === 404 ? 'asleep' : answer.status === 403 ? 'no' : 'silent');
  return answer;
}

/** "1.2.3.4:5" or "[2a00::1]:5", or null. */
const doorOf = text => /^\[?([0-9a-f.:]+?)\]?:(\d{1,5})$/i.exec(text)?.slice(1) ?? null;

/** One connection. It ends once, and whoever was waiting is told. */
class Line {
  #pc;
  #channels;
  #over = new AbortController();
  #waiting = new Map();
  #next = 1;
  #wasHeard = false;
  isOver = false;

  /** Whether something long is on its way, such as a file. */
  get isBusy() { return [...this.#waiting.values()].some(each => each.isLong); }

  /** @param ice Who can say what this phone looks like from outside, and where the detour is. At home nobody is asked. */
  constructor(ice) {
    this.isAway = !!ice;
    this.#pc = new RTCPeerConnection(ice ? { iceServers: ice } : undefined);
    this.#channels = [0, 1].map(id => this.#pc.createDataChannel('', { negotiated: true, id }));
    for (const channel of this.#channels) {
      channel.binaryType = 'arraybuffer';
      channel.bufferedAmountLowThreshold = 64 * 1024;
      channel.onmessage = e => this.#got(e.data);
      channel.onclose = channel.onerror = () => this.end();
    }
    this.#pc.oniceconnectionstatechange = () => { this.#wasHeard ||= ['connected', 'completed'].includes(this.#pc.iceConnectionState); };

    // Not reached for some seconds. Calling again takes less time than finding out whether it comes back.
    this.#pc.onconnectionstatechange = () => { if (['disconnected', 'failed', 'closed'].includes(this.#pc.connectionState)) this.end(); };
  }

  /** @param first How long until somebody has to have answered at all. At home that is a matter of moments. */
  async open(place, addresses, patience, first = patience) {
    const timers = [];

    // Beside the rest and not after it: a browser may never finish what it began on a line that was closed.
    const failed = new Promise((_, no) => {
      this.failed = () => no(new Lost());
      timers.push(setTimeout(this.failed, patience), setTimeout(() => { if (!this.#wasHeard) this.failed(); }, first));
    });
    try {
      await Promise.race([failed, this.isAway ? this.#ringAway(place, addresses) : this.#ring(place, addresses)]);
      return this;
    } catch (e) {
      this.end();
      throw e?.why ? e : new Lost(isOffline() ? 'offline' : this.#wasHeard ? 'half' : 'silent');
    } finally {
      timers.forEach(clearTimeout);
    }
  }

  async #ring(place, addresses) {
    await this.#pc.setLocalDescription(await this.#pc.createOffer());
    const mid = /^a=mid:([\w-]+)/m.exec(this.#pc.localDescription.sdp)?.[1] ?? '0';
    await this.#pc.setRemoteDescription({ type: 'answer', sdp: introduce(place, addresses.map(a => [a, place.port]), mid) });

    // Some phones can ask the network for the PC by its name, and then a new address does not
    // matter. An iPhone's browser refuses, and nothing is lost by that.
    if (/^[a-z0-9-]{1,63}\.local$/.test(place.name ?? ''))
      this.#pc.addIceCandidate({ candidate: `candidate:99 1 udp 1000 ${place.name} ${place.port} typ host`, sdpMid: mid }).catch(() => { });
    await this.#opened();
  }

  #opened() { return Promise.all(this.#channels.map(channel => new Promise(yes => { channel.addEventListener('open', yes); }))); }

  /** Through the go-between. What the phone found out about its own places goes into the note, and the PC's come back in one. */
  async #ringAway(place, { room, key }) {
    const opened = this.#opened();
    const found = this.#places();
    await this.#pc.setLocalDescription(await this.#pc.createOffer());
    const own = what => new RegExp(`^a=${what}:(\\S+)`, 'm').exec(this.#pc.localDescription.sdp)?.[1] ?? '';
    const [mid, knock, knockWord, name, word] = [own('mid') || '0', own('ice-ufrag'), own('ice-pwd'), random(12), random(16)];
    const note = await closeNote(key, { name, word, knock, knockWord, places: await found, at: Date.now() });
    const back = await (await tellHelper('ring', room, note, this.#over.signal)).text();
    const said = await openNote(key, back, note).catch(() => { throw new Lost('silent'); });
    if (said.why) throw new Lost(said.why);
    const doors = said.places.map(doorOf).filter(Boolean).slice(0, 8);
    await this.#pc.setRemoteDescription({ type: 'answer', sdp: introduce({ ...place, word }, doors, mid, name) });
    await opened;
  }

  /** Not all of them, which can take ten seconds: once there is the detour, or at least a way out, that is enough. */
  #places() {
    return new Promise(yes => {
      const all = [];
      const done = () => yes(all.slice(0, 12));
      setTimeout(done, 3000);
      this.#pc.onicecandidate = ({ candidate }) => {
        const [, , protocol, , address, port, , type] = (candidate?.candidate ?? '').split(' ');
        if (!candidate) return done();
        if (protocol?.toLowerCase() !== 'udp' || !/^[0-9a-f.:]+$/i.test(address)) return;
        all.push(address.includes(':') ? `[${address}]:${port}` : `${address}:${port}`);
        if (type === 'relay') setTimeout(done, 100);
        else if (type === 'srflx') setTimeout(done, 1200);
      };
    });
  }

  end() {
    if (this.isOver) return;
    this.isOver = true;
    this.#over.abort();
    this.#pc.close();
    this.failed?.();
    for (const each of this.#waiting.values()) each.no(new Lost());
    this.#waiting.clear();
  }

  #message(kind, id, length) {
    const bytes = new Uint8Array(5 + length);
    bytes[0] = kind;
    new DataView(bytes.buffer).setUint32(1, id);
    return bytes;
  }

  #got(data) {
    const view = new DataView(data);
    const each = this.#waiting.get(view.getUint32(1));
    if (!each) return;
    if (view.getUint8(0) === ASK) {
      each.status = view.getUint16(5);
      const length = view.getUint32(7);
      if (length > MOST_ANSWER) return this.end();
      each.bytes = new Uint8Array(length);
      each.sealed = new TextDecoder().decode(new Uint8Array(data, 11));
    } else {
      const some = new Uint8Array(data, 5);
      if (!each.bytes || each.have + some.length > each.bytes.length) return this.end();
      each.bytes.set(some, each.have);
      each.have += some.length;
    }
    if (each.have === each.bytes.length) each.yes({ status: each.status, sealed: each.sealed, bytes: each.bytes.buffer });
  }

  /** What fetch would do. Files and other long things go on a channel of their own, so that a touch does not stand behind them. */
  async ask(path, body, seal, { wait, stop, isLong }) {
    if (this.isOver || stop?.aborted) throw new Lost();
    const id = this.#next++;
    const channel = this.#channels[isLong ? 1 : 0];
    let timer, end;
    try {
      return await new Promise((yes, no) => {
        this.#waiting.set(id, { yes, no, have: 0, isLong });
        timer = setTimeout(() => { no(new Lost()); this.end(); }, wait);
        end = () => no(new Lost());
        stop?.addEventListener('abort', end);
        this.#send(channel, id, path, body, seal).catch(no);
      });
    } finally {
      clearTimeout(timer);
      stop?.removeEventListener('abort', end);

      // Nobody waits for it any more, so the PC need not go on with it either.
      if (this.#waiting.delete(id) && stop?.aborted && !this.isOver) channel.send(this.#message(CANCEL, id, 0));
    }
  }

  async #send(channel, id, path, body, seal) {
    const text = new TextEncoder().encode(path + seal);
    const head = this.#message(ASK, id, 5 + text.length);
    new DataView(head.buffer).setUint32(5, body.length);
    head[9] = path.length;
    head.set(text, 10);
    channel.send(head);
    for (let at = 0; at < body.length && this.#waiting.has(id); at += PIECE) {
      if (channel.bufferedAmount > 512 * 1024) await new Promise(yes => { channel.addEventListener('bufferedamountlow', yes, { once: true }); channel.addEventListener('close', yes, { once: true }); });
      if (this.isOver) throw new Lost();
      const some = body.subarray(at, at + PIECE);
      const message = this.#message(BODY, id, some.length);
      message.set(some, 5);
      channel.send(message);
    }
  }
}

/* ---- the one line there is ---- */

let line = null;
let opening = null;

/** The ones that are being opened now. Another list means that nobody waits for these any more. */
let ringing = [];

const sleep = ms => new Promise(yes => setTimeout(yes, ms));

/**
 * A pass for the detour is good for two hours, and there are only so many a day. So it is kept until
 * shortly before that, also while the page is closed.
 */
async function passFor(room) {
  try {
    const { of, until, ice } = JSON.parse(localStorage.getItem('pass'));
    if (of === room && until > Date.now() && until < Date.now() + 7200000) return ice;
  } catch { /* There is none, or nothing can be kept here. */ }
  const { ice, lasts } = await (await tellHelper('pass', room, '-', AbortSignal.timeout(6000))).json();
  try {
    if (lasts > 0) localStorage.setItem('pass', JSON.stringify({ of: room, until: Date.now() + Math.min(lasts, 7200) * 1000, ice }));
  } catch { /* Then the next time as well. */ }
  return ice;
}

/** The first that is open is the line there is, and the others go. */
function begin(how) {
  const mine = ringing = [];
  const isWanted = () => ringing === mine;
  const ring = (...how) => { const each = new Line(); mine.push(each); return each.open(...how); };
  ring.away = async (place, away) => {
    const ice = await passFor(away.room);
    if (!isWanted()) throw new Lost();
    const each = new Line(ice);
    mine.push(each);
    return each.open(place, away, 15000);
  };
  const now = opening = how(ring, isWanted).then(found => {
    if (ringing !== mine) { found.end(); throw new Lost(); }
    [line, opening, ringing] = [found, null, []];
    for (const each of mine) if (each !== found) each.end();
    if (found.isAway) void comeHome(found);
    return found;
  }).finally(() => { if (ringing === mine) { opening = null; ringing = []; } });
  return now;
}

/**
 * A phone that is unlocked at the door has its mobile network a moment before its Wi-Fi, and may
 * not do from away what it may at home. So while the line leads through the internet, the PC is rung at
 * home as well, at first soon and then every two minutes, and the shorter way is taken.
 */
async function comeHome(from) {
  for (let pause = 5000; ; pause = Math.min(pause * 3, 120000)) {
    await sleep(pause);
    if (line !== from || from.isOver) return;
    if (globalThis.document?.hidden || from.isBusy || !last?.addresses?.length) continue;
    const home = new Line();
    try { await home.open(last, last.addresses, 5000, 3500); } catch { continue; }
    if (line !== from || from.isOver) return home.end();
    if (from.isBusy) { home.end(); continue; }
    [line, wasAway] = [home, false];

    // What was asked a moment ago is still answered on the old one.
    return void setTimeout(() => from.end(), 1000);
  }
}

/** Where the PC is at home, as it was said last. */
let last = null;

/**
 * Rings at every address there is a reason to try, all at once. The first that proves to be the
 * PC is it. Whoever is not heard at all in the first seconds rings anew: a browser looks only once
 * for the networks there are, and the Wi-Fi may have come back after that.
 */
export const open = (place, { addresses = place.addresses, patience = 7000, first = 3500, away = null } = {}) =>
  (last = place) && line && !line.isOver ? Promise.resolve(line) : opening ?? begin((ring, isWanted) => either(ring, isWanted, ring(place, addresses, patience, first), place, away));

/** Whether the line there is, or the last there was, does not lead through the home. */
export const isAway = () => wasAway;
let wasAway = false;

/** @type {Record<string, number>} What says most about why nothing came of it. */
const TELLS = { half: 5, clock: 4, often: 4, no: 4, asleep: 3, offline: 2, silent: 1 };

/**
 * At home, and a moment later from away as well if this phone may: at home that moment is all it
 * takes, and then the go-between hears nothing. Whoever was away the last time does not wait for it.
 */
async function either(ring, isWanted, home, place, away) {
  if (!HELPER || !away) return home.then(found => { wasAway = false; return found; });
  const outside = async () => {
    const isHome = !wasAway && navigator.connection?.type !== 'cellular' && await Promise.race([sleep(1200), home.catch(() => { })]);
    if (isHome || !isWanted()) throw new Lost();
    return ring.away(place, away);
  };
  try {
    const found = await Promise.any([home, outside()]);
    if (isWanted()) wasAway = found.isAway;
    return found;
  } catch (e) {
    // "On no Wi-Fi" is nothing to complain about when it can also be reached without.
    const all = (e.errors ?? [e]).filter(one => one.why !== 'offline' || navigator.onLine === false);
    throw all.sort((a, b) => (TELLS[b.why] ?? 0) - (TELLS[a.why] ?? 0))[0] ?? new Lost('silent');
  }
}

/** Also what is only being opened: after a phone slept, or its Wi-Fi changed, nothing comes of that any more. */
export function hangUp() {
  line?.end();
  const mine = ringing;
  [line, opening, ringing] = [null, null, []];
  for (const each of mine) each.end();
}

/**
 * Every address of the networks it was last seen in. Seldom, and not at once: it knocks
 * on every door in the street. A browser tries one door at a time, so eight of them share it.
 * Meanwhile the one it had is rung again and again, for the PC that only slept.
 */
export function look(place, { patience = 30000, first = 3500, away = null } = {}) {
  hangUp();
  const streets = [...new Set(place.addresses.map(a => a.slice(0, a.lastIndexOf('.') + 1)))].slice(0, 2);
  const doors = streets.flatMap(s => Array.from({ length: 254 }, (_, i) => s + (i + 1)));
  const until = performance.now() + patience;
  return begin((ring, isWanted) => {
    const usual = async () => {
      while (true) {
        try { return await either(ring, isWanted, ring(place, place.addresses, 7000, first), place, away); } catch (e) {
          await sleep(300);
          if (!isWanted() || performance.now() > until) throw e;
        }
      }
    };
    return Promise.any([usual(), ...Array.from({ length: 8 }, (_, i) => ring(place, doors.filter((_, at) => at % 8 === i), patience))])
      .catch(e => { throw e.errors?.find(one => ['half', 'no', 'asleep'].includes(one.why)) ?? new Lost(isOffline() ? 'offline' : 'silent'); });
  });
}
