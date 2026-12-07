(() => {
  'use strict';
  const S = window.Snow;
  const $ = id => document.getElementById(id);
  const p = new URLSearchParams(location.search);
  const game = (p.get('game') || '').toLowerCase();
  const guid = (p.get('server') || '').toLowerCase();
  const squad = /^\d+$/.test(p.get('squad') || '') ? p.get('squad') : null;
  const role = p.get('role') === 'spectator' ? 'spectator' : null;
  const name = (p.get('name') || '').slice(0, 120);
  const given = new URLSearchParams(location.hash.slice(1)).get('pw') || '';

  if (!S.GAMES[game] || !S.GUID.test(guid)) {
    $('title').textContent = 'This link is broken';
    $('game').textContent = 'Snow';
    $('status').textContent = "It doesn't name a game and a server Snow can join.";
    $('act').hidden = true;
    $('help').innerHTML = '<span><a class="btn primary" href="servers.html">Find a server</a></span>';
    return;
  }

  const g = S.GAMES[game];
  document.title = `Join ${name || 'a server'} · Snow`;
  $('game').textContent = g.name;
  $('title').textContent = name || (squad ? "Your friend's server" : 'A server');
  $('open-text').textContent = squad ? 'Join the squad in Snow' : role ? 'Spectate in Snow' : 'Join in Snow';
  $('see').href = `servers.html?game=${game}&server=${guid}`;
  const battlelog = S.battlelogLink(game, guid);
  if (battlelog) { $('battlelog').href = battlelog; $('battlelog').hidden = false; }

  let needsPassword = false;
  let opened = false;

  function open() {
    const password = needsPassword ? $('pw').value : given;
    if (needsPassword && !password) { $('pw').focus(); return; }
    S.rememberPassword(game, guid, password);
    opened = true;
    location.href = S.joinLink(game, guid, { password, role, squad });
    $('status').textContent = 'Opening Snow…';
  }

  $('act').addEventListener('submit', event => { event.preventDefault(); open(); });

  function show(server, source) {
    $('title').textContent = server.name;
    document.title = `Join ${server.name} · Snow`;
    if (server.image && /^https:\/\//.test(server.image)) $('art').style.backgroundImage = `url(${JSON.stringify(server.image)})`;
    const facts = [
      ['Map', server.mapLabel], ['Mode', server.mode],
      ['Players', `${server.players}/${server.maxPlayers}${server.queue ? ` +${server.queue}` : ''}`],
      ['Region', S.regionLabel(server)],
    ].filter(f => f[1]);
    $('facts').innerHTML = facts.map(([k, v]) => `<div><dt>${S.escape(k)}</dt><dd title="${S.escape(v)}">${S.escape(v)}</dd></div>`).join('');
    $('facts').hidden = false;
    $('status').textContent = `Server details via ${S.SOURCES[source].label}.`;
    if (server.password) {
      needsPassword = true;
      $('pw').hidden = false;
      if (!$('pw').value) $('pw').value = given || S.savedPassword(game, guid);
    }
  }

  const lookup = S.findServer(game, guid).then(found => {
    if (found.server) show(found.server, found.source);
    return found.server;
  }).catch(() => null);

  Promise.race([lookup, new Promise(resolve => setTimeout(() => resolve(undefined), 2500))]).then(server => {
    if (opened) return;
    if (server && server.password && !given) {
      $('status').textContent = $('pw').value ? 'This server has a password. The one you used last time is filled in.' : 'This server has a password. Type it, then join.';
      $('pw').focus();
      return;
    }
    open();
  });
})();
