// Islet. Copyright (c) 2026 Sahil Nahar. All rights reserved; see LICENSE in the repository root.
// Points the button straight at the newest installer. Without this, or when GitHub does not
// answer, the button opens the release page, which has the same file.
(async () => {
  try {
    const answer = await fetch('https://api.github.com/repos/sahilxnahar/Islet/releases/latest');
    if (!answer.ok) return;
    const release = await answer.json();
    const setup = release.assets.find(a => /^Islet-Setup-[\d.]+\.exe$/.test(a.name));
    if (!setup || !setup.browser_download_url.startsWith('https://github.com/sahilxnahar/Islet/')) return;
    document.getElementById('download').href = setup.browser_download_url;
    document.getElementById('version').textContent =
      `Version ${release.tag_name.replace(/^v/, '')}, ${Math.round(setup.size / 1048576)} MB. Free. For 64-bit Windows 10 and 11.`;
  } catch { /* the release page it is */ }
})();
