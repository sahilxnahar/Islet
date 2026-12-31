// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. All rights reserved; see LICENSE in the repository root.

// Keeps the page on the phone, so that the deck opens at once and without the internet. The
// browser itself looks for a new sw.js now and then; another mark in it brings the new files.
// The mark is made from the files by "deck harness: stamp", and a check says when it is old.
const MARK = 'c2239f2ba2591840';
const NAME = 'islet-deck-' + MARK;
const FILES = ['./', 'deck.js', 'link.js', 'scan.js', 'deck.css', 'deck.webmanifest', 'icon.png', 'icon-512.png', 'words.en.json', 'words.hi.json', 'hold/'];
const HOLD = new URL('hold/', registration.scope).href;

addEventListener('install', event => event.waitUntil((async () => {
  // Past what the browser kept, or half of the files could be old ones. And without cookies:
  // on an iPhone the app has the one for hold/ before it has this worker.
  await (await caches.open(NAME)).addAll(FILES.map(file => new Request(file, { cache: 'reload', credentials: 'omit' })));
  await skipWaiting();
})()));

addEventListener('activate', event => event.waitUntil((async () => {
  for (const name of await caches.keys()) if (name.startsWith('islet-deck-') && name !== NAME) await caches.delete(name);
  await clients.claim();
})()));

/**
 * Something was shared with the deck in the phone's own menu. It stays on the phone until the
 * page has asked whether it is to go to the PC: any website can send something here as well.
 */
const SHARE = new URL('share/', registration.scope).href;
async function keepShared(request) {
  await caches.delete('islet-shared');
  try {
    const form = await request.formData();
    const box = await caches.open('islet-shared');
    let at = 0;
    for (const file of form.getAll('files').slice(0, 200)) if (file instanceof File) await box.put(`share/${at++}`, new Response(file, { headers: { 'x-name': encodeURIComponent(file.name) } }));
    const text = ['title', 'text', 'url'].map(name => form.get(name)).filter(said => typeof said === 'string' && said).join('\n');
    if (text && !at) await box.put('share/text', new Response(text));
  } catch { /* Too large for this phone, or no form. Then the page opens as always. */ }
  return Response.redirect('./#shared', 303);
}

addEventListener('fetch', event => {
  const url = new URL(event.request.url);
  if (event.request.method === 'POST' && url.href === SHARE) return void event.respondWith(keepShared(event.request));
  if (event.request.method !== 'GET' || !url.href.startsWith(registration.scope)) return;
  event.respondWith((async () => {
    const kept = await (await caches.open(NAME)).match(event.request, { ignoreSearch: true });
    if (kept) return kept;

    // Never over the internet: see hold/index.html.
    if (url.href.startsWith(HOLD)) return Response.error();
    return fetch(event.request);
  })());
});
