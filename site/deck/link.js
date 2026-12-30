// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. All rights reserved; see LICENSE in the repository root.

// The straight way to the PC: a WebRTC data channel over the home network, with no server
// between the two. Usually two pages introduce each other through one. Here the picture on the
// PC's screen has said all there is to say, so this page writes the PC's half of the
// introduction by itself. Direct/DirectDoor.cs is the other end.

/**
 * No line to the PC. Why, as far as a browser lets a page know: 'offline' without a Wi-Fi,
 * 'silent' when nothing answered, 'half' when the PC heard this phone and there was no greeting.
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

function introduce(place, addresses, mid) {
  // The PC knows this visit by the first name, which means nothing. The second is what every
  // knock is signed with, and the fingerprint is what the PC has to prove: nobody in between can.
  const name = hex(crypto.getRandomValues(new Uint8Array(12)));
  return ['v=0', 'o=- 1 1 IN IP4 0.0.0.0', 's=-', 't=0 0', 'a=ice-lite', `a=group:BUNDLE ${mid}`,
    'm=application 9 UDP/DTLS/SCTP webrtc-datachannel', 'c=IN IP4 0.0.0.0', `a=mid:${mid}`, `a=ice-ufrag:${name}`, `a=ice-pwd:${place.word}`,
    `a=fingerprint:sha-256 ${place.fingerprint.toUpperCase().match(/../g).join(':')}`, 'a=setup:passive', 'a=sctp-port:5000', `a=max-message-size:${PIECE + 64}`,
    ...addresses.map((a, i) => `a=candidate:${i + 1} 1 udp ${2130706431 - i} ${a} ${place.port} typ host`), ''].join('\r\n');
}

/** One connection. It ends once, and whoever was waiting is told. */
class Line {
  #pc = new RTCPeerConnection();
  #channels;
  #waiting = new Map();
  #next = 1;
  #wasHeard = false;
  isOver = false;

  constructor() {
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
      await Promise.race([failed, this.#ring(place, addresses)]);
      return this;
    } catch {
      this.end();
      throw new Lost(isOffline() ? 'offline' : this.#wasHeard ? 'half' : 'silent');
    } finally {
      timers.forEach(clearTimeout);
    }
  }

  async #ring(place, addresses) {
    await this.#pc.setLocalDescription(await this.#pc.createOffer());
    const mid = /^a=mid:([\w-]+)/m.exec(this.#pc.localDescription.sdp)?.[1] ?? '0';
    await this.#pc.setRemoteDescription({ type: 'answer', sdp: introduce(place, addresses, mid) });

    // Some phones can ask the network for the PC by its name, and then a new address does not
    // matter. An iPhone's browser refuses, and nothing is lost by that.
    if (/^[a-z0-9-]{1,63}\.local$/.test(place.name ?? ''))
      this.#pc.addIceCandidate({ candidate: `candidate:99 1 udp 1000 ${place.name} ${place.port} typ host`, sdpMid: mid }).catch(() => { });
    await Promise.all(this.#channels.map(channel => new Promise(yes => { channel.addEventListener('open', yes); })));
  }

  end() {
    if (this.isOver) return;
    this.isOver = true;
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
        this.#waiting.set(id, { yes, no, have: 0 });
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

/** The first that is open is the line there is, and the others go. */
function begin(how) {
  const mine = ringing = [];
  const ring = (...how) => { const each = new Line(); mine.push(each); return each.open(...how); };
  const now = opening = how(ring, () => ringing === mine).then(found => {
    if (ringing !== mine) { found.end(); throw new Lost(); }
    [line, opening, ringing] = [found, null, []];
    for (const each of mine) if (each !== found) each.end();
    return found;
  }).finally(() => { if (ringing === mine) { opening = null; ringing = []; } });
  return now;
}

/**
 * Rings at every address there is a reason to try, all at once. The first that proves to be the
 * PC is it. Whoever is not heard at all in the first seconds rings anew: a browser looks only once
 * for the networks there are, and the Wi-Fi may have come back after that.
 */
export const open = (place, { addresses = place.addresses, patience = 7000, first = 3500 } = {}) =>
  line && !line.isOver ? Promise.resolve(line) : opening ?? begin(ring => ring(place, addresses, patience, first));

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
export function look(place, { patience = 30000, first = 3500 } = {}) {
  hangUp();
  const streets = [...new Set(place.addresses.map(a => a.slice(0, a.lastIndexOf('.') + 1)))].slice(0, 2);
  const doors = streets.flatMap(s => Array.from({ length: 254 }, (_, i) => s + (i + 1)));
  const until = performance.now() + patience;
  return begin((ring, isWanted) => {
    const usual = async () => {
      while (true) {
        try { return await ring(place, place.addresses, 7000, first); } catch (e) {
          await sleep(300);
          if (!isWanted() || performance.now() > until) throw e;
        }
      }
    };
    return Promise.any([usual(), ...Array.from({ length: 8 }, (_, i) => ring(place, doors.filter((_, at) => at % 8 === i), patience))])
      .catch(e => { throw e.errors?.find(one => one.why === 'half') ?? new Lost(isOffline() ? 'offline' : 'silent'); });
  });
}
