(() => {
  'use strict';
  const BASE = 'https://github.com/Snow-Launcher/Snow/releases/latest/download/';
  const ua = navigator.userAgent;
  const platform = (navigator.userAgentData && navigator.userAgentData.platform) || navigator.platform || '';
  const os = /Win/i.test(platform) || /Windows/i.test(ua) ? 'windows'
    : /Linux/i.test(platform) && !/Android/i.test(ua) ? 'linux'
    : null;

  const main = document.getElementById('main-download');
  const text = document.getElementById('main-download-text');
  if (os === 'windows') {
    main.href = BASE + 'snow-app-win-x64.exe';
    text.textContent = 'Download for Windows';
  } else if (os === 'linux') {
    main.href = '#download';
    text.textContent = 'Download for Linux';
  }

  if (os) {
    const card = document.querySelector(`.platform[data-os="${os}"]`);
    card.classList.add('mine');
    const tag = document.createElement('span');
    tag.className = 'tag';
    tag.textContent = 'Your system';
    card.querySelector('h3').append(tag);
    card.parentElement.prepend(card);
  }

  const size = bytes => bytes >= 1e6 ? `${(bytes / 1e6).toFixed(0)} MB` : `${Math.max(1, Math.round(bytes / 1e3))} kB`;

  fetch('https://api.github.com/repos/Snow-Launcher/Snow/releases/latest', { headers: { Accept: 'application/vnd.github+json' } })
    .then(r => (r.ok ? r.json() : null))
    .then(release => {
      if (!release || !release.tag_name) return;
      const date = new Date(release.published_at).toLocaleDateString(undefined, { day: 'numeric', month: 'long', year: 'numeric' });
      document.getElementById('release-note').textContent =
        `Version ${release.tag_name.replace(/^v/, '')}, released ${date}.`;
      for (const asset of release.assets || []) {
        const label = document.querySelector(`[data-size="${CSS.escape(asset.name)}"]`);
        if (label) label.textContent = `${asset.name}, ${size(asset.size)}`;
        const link = document.querySelector(`[data-asset="${CSS.escape(asset.name)}"]`);
        if (link) link.href = asset.browser_download_url;
      }
    })
    .catch(() => {});
})();
