(() => {
  'use strict';
  const S = window.Snow;
  const $ = id => document.getElementById(id);
  const esc = S.escape;
  const TEAM_COLORS = ['var(--accent)', 'var(--warn)', '#3FB6A8', '#A78BFA'];
  const narrow = matchMedia('(max-width: 760px)');

  const params = new URLSearchParams(location.search);
  const state = {
    game: S.GAMES[params.get('game')] ? params.get('game') : 'bf4',
    selected: (params.get('server') || '').toLowerCase() || null,
    servers: [],
    source: null,
    problems: [],
    snow: { running: false },
    filters: { players: true, free: false, open: false, favs: false, region: '', sort: 'players' },
    favourites: new Set(),
    loadId: 0,
  };

  try {
    const saved = JSON.parse(localStorage.getItem('snow-server-filters') || 'null');
    if (saved) Object.assign(state.filters, saved);
  } catch { }
  try {
    const saved = JSON.parse(localStorage.getItem('snow-server-favourites') || '[]');
    if (Array.isArray(saved)) state.favourites = new Set(saved.filter(k => typeof k === 'string'));
  } catch { }

  const favKey = s => `${s.game || state.game}:${String(s.guid).toLowerCase()}`;
  const isFav = s => state.favourites.has(favKey(s));

  function toggleFav(server) {
    const key = favKey(server);
    if (state.favourites.has(key)) state.favourites.delete(key);
    else state.favourites.add(key);
    try { localStorage.setItem('snow-server-favourites', JSON.stringify([...state.favourites])); } catch { }
  }

  const SORTS = {
    players: (a, b) => b.players - a.players || a.name.localeCompare(b.name),
    name: (a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' }),
    map: (a, b) => a.mapLabel.localeCompare(b.mapLabel, undefined, { sensitivity: 'base' }) || b.players - a.players,
  };

  const icon = {
    star: '<svg width="15" height="15" viewBox="0 0 24 24" fill="currentColor" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round" aria-hidden="true"><path d="M12 3.5l2.6 5.3 5.9.9-4.3 4.1 1 5.8L12 16.9l-5.2 2.7 1-5.8-4.3-4.1 5.9-.9z"/></svg>',
    play: '<svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M6 4l14 8-14 8z"/></svg>',
    eye: '<svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>',
    out: '<svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M14 4h6v6M20 4l-9 9M19 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1h5"/></svg>',
    link: '<svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/></svg>',
    back: '<svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M15 5l-7 7 7 7"/></svg>',
    lock: '<svg class="lock" width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" aria-label="Password" role="img"><rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/></svg>',
    check: '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5 12l5 5 9-10"/></svg>',
    info: '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="9"/><path d="M12 8v5M12 16h.01"/></svg>',
    crown: '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 18h16M5 18l-1-9 5 4 3-7 3 7 5-4-1 9"/></svg>',
  };

  function remember() {
    try { localStorage.setItem('snow-server-filters', JSON.stringify(state.filters)); } catch { }
  }

  function syncUrl() {
    const q = new URLSearchParams({ game: state.game });
    if (state.selected) q.set('server', state.selected);
    for (const key of ['snowport']) if (params.get(key)) q.set(key, params.get(key));
    history.replaceState(null, '', `${location.pathname}?${q}`);
  }

  function renderSource() {
    const bar = $('source');
    if (state.source === 'snow') {
      bar.className = 'source snow';
      bar.innerHTML = `${icon.check}<span class="grow">Connected to Snow on this PC${state.snow.version ? ` (version ${esc(state.snow.version)})` : ''}. You see every server, password-protected ones too, and Join starts the game.</span>`;
      return;
    }
    const via = state.source ? S.SOURCES[state.source] : null;
    const what = !via ? 'Loading the public server list.'
      : state.source === 'gametools' ? `Showing the list from <a href="${via.url}">gametools.network</a>, without players: bflist.io didn't answer.`
      : state.source === 'snapshot' ? 'Showing a saved copy of the bflist.io list: no live source answered.'
      : `Showing the public list from <a href="${via.url}">bflist.io</a>. Some password-protected servers are missing.`;
    bar.className = 'source public';
    bar.innerHTML = `${icon.info}<span class="grow">${what} Start Snow on this PC for the complete list; Join opens Snow if it's installed.</span>` +
      `<a class="btn small primary" href="./#download">Get Snow</a>`;
  }

  function visible() {
    const q = $('q').value.trim().toLowerCase();
    const f = state.filters;
    return state.servers.filter(s =>
      (!f.players || s.players > 0) &&
      (!f.free || s.players < s.maxPlayers) &&
      (!f.open || !s.password) &&
      (!f.favs || isFav(s)) &&
      (!f.region || s.region === f.region) &&
      (!q || `${s.name} ${s.mapLabel} ${s.mode}`.toLowerCase().includes(q)))
      .sort((a, b) => (isFav(b) - isFav(a)) || (SORTS[f.sort] || SORTS.players)(a, b));
  }

  function renderRegions() {
    const select = $('f-region');
    const regions = [...new Set(state.servers.map(s => s.region).filter(Boolean))].sort();
    const names = { EU: 'Europe', NAm: 'North America', US: 'North America', SAm: 'South America', Asia: 'Asia', OC: 'Oceania', AF: 'Africa' };
    select.innerHTML = '<option value="">All regions</option>' +
      regions.map(r => `<option value="${esc(r)}">${esc(names[r] || r)}</option>`).join('');
    select.value = regions.includes(state.filters.region) ? state.filters.region : '';
  }

  function renderList() {
    const list = visible();
    const total = state.servers.length;
    $('count').textContent = total ? `${list.length} of ${total} servers` : (state.loading ? 'Loading…' : 'No servers');
    if (!list.length) {
      $('rows').innerHTML = state.loading ? '' : state.filters.favs && !state.favourites.size
        ? '<li class="empty"><strong>No favourites yet.</strong>Tap the star next to a server to keep it here.</li>'
        : `<li class="empty"><strong>No servers match.</strong>Try fewer filters${state.filters.players ? ', or show empty servers' : ''}.</li>`;
      return list;
    }
    $('rows').innerHTML = list.map(s => {
      const full = s.players >= s.maxPlayers;
      const fill = s.maxPlayers ? Math.min(100, Math.round(100 * s.players / s.maxPlayers)) : 0;
      return `<li><button type="button" data-guid="${esc(s.guid)}" aria-current="${s.guid === state.selected}">
        <span class="info"><strong>${s.password ? icon.lock : ''}<span>${esc(s.name)}</span></strong>
        <span class="sub">${esc(s.mapLabel)} · ${esc(s.mode)}</span></span>
        <span class="pop${full ? ' full' : ''}"><b>${s.players}/${s.maxPlayers}${s.queue ? ` +${s.queue}` : ''}</b><i aria-hidden="true"><u style="width:${fill}%"></u></i></span>
      </button><button type="button" class="fav" data-fav="${esc(s.guid)}" aria-pressed="${isFav(s)}" aria-label="Favourite ${esc(s.name)}" title="Favourite">${icon.star}</button></li>`;
    }).join('');
    return list;
  }

  function selectedServer() {
    return state.servers.find(s => s.guid === state.selected) || null;
  }

  function playerRows(players) {
    return players.map(p => `<tr>
      <td>${p.rank ?? ''}</td>
      <td class="name">${esc(p.name)}${p.squad ? `<small>${esc(p.squad)}</small>` : ''}</td>
      <td>${p.score.toLocaleString('en-US')}</td>
      <td class="kd">${p.kills}</td>
      <td class="kd">${p.deaths}</td>
      <td class="${p.ping > 100 ? 'slow' : ''}">${p.ping ?? ''}</td>
    </tr>`).join('');
  }

  function renderBoard(server, detail) {
    if (!detail) {
      if (server.source === 'gametools') {
        return `<div class="note-box"><strong>No scoreboard from this source.</strong> gametools.network lists servers without their players. Start Snow on this PC, or try again when bflist.io answers.</div>`;
      }
      return '<p class="loading">Loading the scoreboard…</p>';
    }
    const total = detail.teams.reduce((n, t) => n + t.players.length + (t.commander ? 1 : 0), 0);
    if (!total && !detail.spectators.length && !detail.joining.length) {
      return `<div class="note-box"><strong>Nobody is playing right now.</strong> ${server.players ? 'The player list will show once the server reports it.' : 'Be the first one in.'}</div>`;
    }
    const most = Math.max(1, ...detail.teams.map(t => t.tickets || 0));
    const tickets = /conquest|rush|carrier|assault|bflag/i.test(server.mode) ? 'tickets' : 'points';
    const teams = detail.teams.map((t, i) => {
      const color = TEAM_COLORS[i % TEAM_COLORS.length];
      const count = t.players.length + (t.commander ? 1 : 0);
      return `<section class="team" aria-label="${esc(t.name)}">
        <header>
          <h2 style="color:${color}">${esc(t.name)}</h2>
          <span class="muted">${count} ${count === 1 ? 'player' : 'players'}</span>
          ${t.tickets != null ? `<span class="tickets">${t.tickets.toLocaleString('en-US')}</span><span class="muted">${tickets}</span>` : ''}
        </header>
        ${t.tickets != null ? `<div class="bar" aria-hidden="true"><i style="width:${Math.round(100 * t.tickets / most)}%;background:${color}"></i></div>` : ''}
        ${t.commander ? `<div class="commander"><span style="color:${color}">${icon.crown}</span><small>Commander</small><strong>${esc(t.commander.name)}</strong><span>${t.commander.score.toLocaleString('en-US')}</span></div>` : ''}
        <div class="scroll"><table class="players">
          <thead><tr><th scope="col">Rank</th><th scope="col">Player</th><th scope="col">Score</th><th scope="col">K</th><th scope="col">D</th><th scope="col">Ping</th></tr></thead>
          <tbody>${playerRows(t.players)}</tbody>
        </table></div>
      </section>`;
    }).join('');
    const spectators = detail.spectators.length ? `<section class="people" aria-label="Spectators"><h2>Spectators · ${detail.spectators.length}</h2><div>${
      detail.spectators.map(p => `<span class="pill">${icon.eye}${esc(p.name)}</span>`).join('')}</div></section>` : '';
    const joining = detail.joining.length ? `<section class="people" aria-label="Joining"><h2>Joining · ${detail.joining.length}</h2><div>${
      detail.joining.map(p => `<span class="pill dashed">${esc(p.name)}${p.ping != null ? `<small>${p.ping} ms</small>` : ''}</span>`).join('')}</div></section>` : '';
    const about = detail.description || detail.rotation.length ? `<section class="about">
      ${detail.description ? `<h2>About this server</h2><p>${esc(detail.description)}</p>` : ''}
      ${detail.rotation.length ? `<h2>Map rotation</h2><p>${detail.rotation.map(r => esc(`${r.map}${r.mode ? ` (${r.mode})` : ''}`)).join(', ')}</p>` : ''}
    </section>` : '';
    return `<div class="board">${teams}</div>${spectators}${joining}${about}`;
  }

  function renderDetail() {
    const server = selectedServer();
    const pane = $('detail');
    if (!server) {
      pane.innerHTML = state.loading ? '<p class="loading">Loading servers…</p>'
        : `<div class="note-box"><strong>${state.selected ? 'That server is not in the list right now.' : 'Pick a server.'}</strong> ${state.selected ? 'It may be offline, or empty with "With players" on.' : ''}</div>`;
      return;
    }
    const g = S.GAMES[server.game];
    const battlelog = S.battlelogLink(server.game, server.guid);
    const canSpectate = server.game === 'bf4' || server.game === 'bfh';
    const meta = [server.mode, server.mapLabel, `${server.players}/${server.maxPlayers} players${server.queue ? `, ${server.queue} waiting` : ''}`, S.regionLabel(server), server.password ? 'Password' : '']
      .filter(Boolean).map(m => `<span>${esc(m)}</span>`).join('');
    pane.innerHTML = `
      <section class="banner" aria-labelledby="server-name">
        <div class="art" id="art"></div>
        <div class="actions">
          <button type="button" class="btn ghost back" id="back">${icon.back}Servers</button>
          <a class="btn primary" id="join" href="${esc(S.joinLink(server.game, server.guid))}">${icon.play}Join with Snow</a>
          ${canSpectate ? `<a class="btn ghost" id="spectate" href="${esc(S.joinLink(server.game, server.guid, { role: 'spectator' }))}">${icon.eye}Spectate</a>` : ''}
          ${battlelog ? `<a class="btn ghost" href="${esc(battlelog)}" target="_blank" rel="noopener">Battlelog${icon.out}</a>` : ''}
          <button type="button" class="btn ghost" id="copy">${icon.link}Copy link</button>
          <button type="button" class="btn ghost fav-btn" id="fav" aria-pressed="${isFav(server)}">${icon.star}${isFav(server) ? 'Favourite' : 'Add to favourites'}</button>
        </div>
        <div>
          <h1 id="server-name">${esc(server.name)}</h1>
          <p class="meta"><span>${esc(g.name)}</span>${meta}</p>
        </div>
      </section>
      <form class="pw" id="pw" hidden>
        <label for="pw-input">This server has a password</label>
        <input id="pw-input" type="password" autocomplete="off" required>
        <button class="btn primary" type="submit">${icon.play}Join</button>
        <button class="btn" type="button" id="pw-cancel">Cancel</button>
      </form>
      <div id="board">${renderBoard(server, server.detail)}</div>`;

    if (server.image && /^https:\/\//.test(server.image)) $('art').style.backgroundImage = `url(${JSON.stringify(server.image)})`;
    if (server.password) {
      for (const id of ['join', 'spectate']) {
        const a = $(id);
        if (!a) continue;
        a.addEventListener('click', event => {
          event.preventDefault();
          $('pw').hidden = false;
          $('pw').dataset.role = id === 'spectate' ? 'spectator' : '';
          if (!$('pw-input').value) $('pw-input').value = S.savedPassword(server.game, server.guid);
          $('pw-input').focus();
        });
      }
      $('pw').addEventListener('submit', event => {
        event.preventDefault();
        const password = $('pw-input').value;
        if (!password) return;
        S.rememberPassword(server.game, server.guid, password);
        location.href = S.joinLink(server.game, server.guid, { password, role: $('pw').dataset.role || undefined });
      });
      $('pw-cancel').addEventListener('click', () => { $('pw').hidden = true; });
    }
    $('copy').addEventListener('click', () => copy(S.shareLink(server.game, server.guid, server.name)));
    $('fav').addEventListener('click', () => {
      toggleFav(server);
      $('fav').setAttribute('aria-pressed', String(isFav(server)));
      $('fav').innerHTML = `${icon.star}${isFav(server) ? 'Favourite' : 'Add to favourites'}`;
      renderList();
    });
    $('back').addEventListener('click', () => {
      document.body.classList.remove('picked');
      window.scrollTo(0, 0);
    });

    if (!server.detail && server.source === 'snow') {
      const guid = server.guid;
      S.serverDetail(server)
        .then(detail => { if (state.selected === guid && $('board')) $('board').innerHTML = renderBoard(server, detail); })
        .catch(error => {
          if (state.selected === guid && $('board')) $('board').innerHTML = `<div class="note-box"><strong>Snow couldn't load the players.</strong> ${esc(error.message)}</div>`;
        });
    }
  }

  async function copy(text) {
    let done = false;
    try { await navigator.clipboard.writeText(text); done = true; } catch { }
    toast(done ? 'Link copied' : text);
  }

  function toast(text) {
    const old = document.querySelector('.toast');
    if (old) old.remove();
    const t = document.createElement('div');
    t.className = 'toast';
    t.setAttribute('role', 'status');
    t.textContent = text;
    document.body.append(t);
    setTimeout(() => t.remove(), 2400);
  }

  function select(guid, { user } = {}) {
    state.selected = guid;
    syncUrl();
    for (const b of $('rows').querySelectorAll('button[data-guid]')) b.setAttribute('aria-current', String(b.dataset.guid === guid));
    renderDetail();
    if (user && narrow.matches) {
      document.body.classList.add('picked');
      window.scrollTo(0, 0);
    }
  }

  function renderAll({ keepDetail } = {}) {
    renderSource();
    renderRegions();
    const list = renderList();
    if (!state.selected && list.length && !narrow.matches) {
      state.selected = list[0].guid;
      syncUrl();
      renderList();
    }
    if (!keepDetail || !$('board')) renderDetail();
    else {
      const server = selectedServer();
      if (server && server.detail) $('board').innerHTML = renderBoard(server, server.detail);
      else if (server && server.source === 'snow') {
        S.serverDetail(server)
          .then(detail => { if (state.selected === server.guid && $('board')) $('board').innerHTML = renderBoard(server, detail); })
          .catch(() => { });
      }
    }
  }

  async function load({ fresh } = {}) {
    const id = ++state.loadId;
    const game = state.game;
    state.loading = true;
    if (!fresh) { state.servers = []; state.source = null; renderAll(); }
    state.snow = await S.snowStatus();
    try {
      const result = await S.listServers(game, {
        fresh,
        onProgress: ({ source, servers }) => {
          if (id !== state.loadId || fresh) return;
          state.source = source;
          state.servers = servers;
          renderAll({ keepDetail: true });
        },
      });
      if (id !== state.loadId) return;
      state.loading = false;
      state.source = result.source;
      state.servers = result.servers;
      state.problems = result.problems;
      renderAll({ keepDetail: fresh });
    } catch (error) {
      if (id !== state.loadId) return;
      state.loading = false;
      state.servers = [];
      renderAll();
      $('detail').innerHTML = `<div class="note-box"><strong>No server list could be loaded.</strong> ${esc(error.message)}. Try again in a minute.</div>`;
    }
  }

  function setGame(game) {
    if (game === state.game) return;
    state.game = game;
    state.selected = null;
    document.body.classList.remove('picked');
    for (const b of document.querySelectorAll('.games button')) b.setAttribute('aria-selected', String(b.dataset.game === game));
    syncUrl();
    load();
  }

  for (const b of document.querySelectorAll('.games button')) {
    b.setAttribute('aria-selected', String(b.dataset.game === state.game));
    b.addEventListener('click', () => setGame(b.dataset.game));
  }
  const chips = { 'f-players': 'players', 'f-free': 'free', 'f-open': 'open', 'f-favs': 'favs' };
  for (const [id, key] of Object.entries(chips)) {
    const chip = $(id);
    chip.setAttribute('aria-pressed', String(!!state.filters[key]));
    chip.addEventListener('click', () => {
      state.filters[key] = !state.filters[key];
      chip.setAttribute('aria-pressed', String(state.filters[key]));
      remember();
      renderList();
    });
  }
  $('f-region').addEventListener('change', event => { state.filters.region = event.target.value; remember(); renderList(); });
  $('f-sort').value = SORTS[state.filters.sort] ? state.filters.sort : 'players';
  $('f-sort').addEventListener('change', event => { state.filters.sort = event.target.value; remember(); renderList(); });
  $('q').addEventListener('input', () => renderList());
  $('rows').addEventListener('click', event => {
    const star = event.target.closest('button[data-fav]');
    if (star) {
      const server = state.servers.find(s => s.guid === star.dataset.fav);
      if (server) {
        toggleFav(server);
        renderList();
        if (server.guid === state.selected && $('fav')) {
          $('fav').setAttribute('aria-pressed', String(isFav(server)));
          $('fav').innerHTML = `${icon.star}${isFav(server) ? 'Favourite' : 'Add to favourites'}`;
        }
      }
      return;
    }
    const b = event.target.closest('button[data-guid]');
    if (b) select(b.dataset.guid, { user: true });
  });
  $('refresh').addEventListener('click', () => load({ fresh: true }));
  setInterval(() => { if (!document.hidden && !state.loading) load({ fresh: true }); }, 60_000);

  if (state.selected && narrow.matches) document.body.classList.add('picked');
  syncUrl();
  load();
})();
