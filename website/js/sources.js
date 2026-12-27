(() => {
  'use strict';

  const GAMES = {
    bf3: { name: 'Battlefield 3', short: 'BF3', battlelog: true, gametools: true },
    bf4: { name: 'Battlefield 4', short: 'BF4', battlelog: true, gametools: true },
    bfh: { name: 'Battlefield Hardline', short: 'BFH', battlelog: true, gametools: true },
    vu: { name: 'Venice Unleashed', short: 'VU', battlelog: false, gametools: false },
  };

  const SOURCES = {
    snow: { label: 'your Snow app', url: null },
    bflist: { label: 'bflist.io', url: 'https://bflist.io' },
    gametools: { label: 'gametools.network', url: 'https://gametools.network' },
    snapshot: { label: 'a saved bflist.io snapshot', url: 'https://bflist.io' },
  };

  const RELEASES = 'https://github.com/Snow-Launcher/Snow/releases';
  const port = (() => {
    const p = new URLSearchParams(location.search).get('snowport');
    return /^\d{2,5}$/.test(p || '') ? p : '3215';
  })();
  const SNOW = `http://127.0.0.1:${port}/snow/`;
  const BFLIST = 'https://api.bflist.io/v2/';
  const GAMETOOLS = 'https://api.gametools.network/';
  const KEEP_MS = 60_000;
  const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$|^[0-9a-f]{32}$/;

  const MODES = {
    conquestlarge: 'Conquest Large', conquestsmall: 'Conquest', conquest: 'Conquest',
    conquestassaultlarge: 'Conquest Assault Large', conquestassaultsmall: 'Conquest Assault',
    rushlarge: 'Rush', rush: 'Rush', squadrush: 'Squad Rush',
    teamdeathmatch: 'Team Deathmatch', teamdeathmatchc: 'TDM Close Quarters', squaddeathmatch: 'Squad Deathmatch',
    gunmaster: 'Gun Master', airsuperiority: 'Air Superiority', domination: 'Domination', scavenger: 'Scavenger',
    capturetheflag: 'Capture the Flag', obliteration: 'Obliteration', defuse: 'Defuse', elimination: 'Defuse',
    chainlink: 'Chain Link', carrierassaultlarge: 'Carrier Assault Large', carrierassault: 'Carrier Assault',
    tanksuperiority: 'Tank Superiority', bloodmoney: 'Blood Money', heist: 'Heist', squadheist: 'Squad Heist',
    hotwire: 'Hotwire', turfwarlarge: 'Team Deathmatch', turfwarsmall: 'Team Deathmatch', hostage: 'Rescue',
    bountyhunter: 'Crosshair', skirmishstd: 'Skirmish', advanceandsecurestd: 'Advance and Secure',
    trainingstd: 'Training', bflag: 'Conquest',
  };

  const REGIONS = { EU: 'Europe', NAm: 'North America', NA: 'North America', US: 'North America', SAm: 'South America', SA: 'South America',
    Asia: 'Asia', AS: 'Asia', OC: 'Oceania', AF: 'Africa', Afr: 'Africa', AC: 'Antarctica' };

  const MAP_CDN = 'https://cdn.battlelog.com/bl-cdn/cdnprefix/develop-20260605/public/base';
  const HARDLINE_CDN = 'https://eaassets-a.akamaihd.net/battlelog/bb/bfh/gamedata/levels/imagelargewide';
  const HARDLINE = {
    mp_bank: '06130410', mp_bloodout: '6a47c962', mp_desert05: '3cb14f45', mp_downtown: '390dc575',
    mp_eastside: '5d477a12', mp_glades: 'a8ffeed3', mp_growhouse: '8c96f664', mp_hills: '2915d285',
    mp_offshore: 'bcd002a2', xp1_mallcops: 'd2dcbb77', xp1_nights: 'cf4ba4cc', xp1_projects: '62430d9d',
    xp1_sawmill: '91cbb0cd', xp25_bank: '861ba571', xp25_sawmill: 'da395225', xp2_cargoship: '2986c968',
    xp2_coastal: '4c1ad3b6', xp2_museum02: '6206eb72', xp2_precinct7: '2338d59a', xp3_border: '81be02e7',
    xp3_cistern02: '0d354c8b', xp3_highway: 'aba82cfc', xp3_traindodge: 'b9eb5f82', xp4_alcatraz: '00d5aa99',
    xp4_cemetery: '26030a6b', xp4_chinatown: '99552ec1', xp4_snowcrash: '38fc1815',
  };

  const words = s => String(s || '').replace(/([a-z])([A-Z])/g, '$1 $2');
  const modeLabel = m => MODES[String(m || '').toLowerCase().replace(/[^a-z]/g, '')] || words(m);
  const num = v => (Number.isFinite(+v) ? Math.round(+v) : 0);

  function mapImage(game, map) {
    const code = String(map || '').trim().toLowerCase();
    if (!code || !/^[a-z0-9_]+$/.test(code)) return null;
    if (game === 'bf3' || game === 'vu') return `${MAP_CDN}/bf3/map_images/992x164/${code}.jpg`;
    if (game === 'bf4') return `${MAP_CDN}/bf4/map_images/992x164/${code}.jpg`;
    if (game === 'bfh' && HARDLINE[code]) return `${HARDLINE_CDN}/${code}-${HARDLINE[code]}.png`;
    return null;
  }

  async function getJson(url, ms = 20_000) {
    const abort = new AbortController();
    const timer = setTimeout(() => abort.abort(), ms);
    try {
      const response = await fetch(url, { signal: abort.signal, credentials: 'omit', cache: 'no-store' });
      if (!response.ok) throw new Error(`${new URL(url).host} answered ${response.status}`);
      return await response.json();
    } catch (error) {
      if (error.name === 'AbortError') throw new Error(`${new URL(url).host} took too long`);
      throw error;
    } finally {
      clearTimeout(timer);
    }
  }

  let snowProbe = null;
  function snowStatus() {
    snowProbe ??= getJson(SNOW + 'status', 2000)
      .then(s => ({ running: true, version: s.snow || null, signedIn: !!s.signedIn }))
      .catch(() => ({ running: false }));
    return snowProbe;
  }

  function teamName(game, index, count) {
    if (count > 2) return ['Alpha', 'Bravo', 'Charlie', 'Delta'][index - 1] || `Team ${index}`;
    if (game === 'bf3' || game === 'vu') return index === 1 ? 'US' : 'RU';
    return `Team ${index}`;
  }

  function buildDetail(game, tickets, players, extra = {}) {
    const highest = players.reduce((m, p) => Math.max(m, p.team), 0);
    const count = Math.min(4, Math.max(2, highest));
    const teams = [];
    for (let i = 1; i <= count; i++) {
      const mine = players.filter(p => p.team === i && p.role !== 'spectator' && p.role !== 'joining');
      teams.push({
        index: i,
        name: teamName(game, i, count),
        tickets: tickets[i - 1] == null ? null : num(tickets[i - 1]),
        commander: mine.find(p => p.role === 'commander') || null,
        players: mine.filter(p => p.role !== 'commander').sort((a, b) => (!!a.bot - !!b.bot) || b.score - a.score),
      });
    }
    return {
      teams,
      spectators: players.filter(p => p.role === 'spectator'),
      joining: players.filter(p => p.role === 'joining'),
      description: extra.description || null,
      rotation: extra.rotation || [],
    };
  }

  function bflistRole(p) {
    if (p.type === 1) return 'spectator';
    if (p.type === 2 || p.type === 3) return 'commander';
    return p.team === 0 ? 'joining' : 'player';
  }

  const isBot = (game, p) => game === 'vu' && p.ping === 65535 && p.team > 0;

  function fromBflist(game, s) {
    const players = (s.players || []).map(p => ({
      name: String(p.name || ''), team: num(p.team), squad: p.squadLabel && p.squadLabel !== 'No squad' ? p.squadLabel : null, score: num(p.score),
      kills: num(p.kills), deaths: num(p.deaths), ping: p.ping >= 0 && p.ping < 65535 ? num(p.ping) : null,
      rank: p.rank == null ? null : num(p.rank), role: bflistRole(p), bot: isBot(game, p),
    }));
    return {
      game, source: 'bflist', guid: String(s.guid || '').toLowerCase(), name: String(s.name || '').trim() || 'Unnamed server',
      players: num(s.numPlayers), bots: players.filter(p => p.bot).length, maxPlayers: num(s.maxPlayers), queue: null, map: s.map || null,
      mapLabel: s.mapLabel || words(s.map), mode: modeLabel(s.gameType), region: s.region || null,
      country: s.country || null, password: !!s.password, image: mapImage(game, s.map),
      detail: buildDetail(game, (s.teams || []).map(t => t && t.tickets), players),
    };
  }

  function fromSnow(game, s) {
    return {
      game, source: 'snow', guid: String(s.guid || '').toLowerCase(), name: String(s.name || '').trim() || 'Unnamed server',
      players: num(s.players), bots: s.bots == null ? null : num(s.bots), maxPlayers: num(s.maxPlayers), queue: s.queue ? num(s.queue) : null, map: s.map || null,
      mapLabel: s.mapLabel || words(s.map), mode: modeLabel(s.modeLabel || s.mode), region: s.region || null,
      country: s.country || null, password: !!s.password, image: mapImage(game, s.map), detail: null,
    };
  }

  function snowDetail(game, d) {
    const players = (d.players || []).map(p => ({
      name: String(p.name || ''), team: num(p.team), squad: p.squad && p.squad !== 'No squad' ? p.squad : null, score: num(p.score), kills: num(p.kills),
      deaths: num(p.deaths), ping: p.ping == null ? null : num(p.ping), rank: p.rank ? num(p.rank) : null, bot: !!p.bot,
      role: ['spectator', 'commander', 'joining'].includes(p.role) ? p.role : 'player',
    }));
    return buildDetail(game, [], players, {
      description: d.description || d.message || null,
      rotation: (d.rotation || []).map(r => ({ map: r.map, mode: modeLabel(r.mode) })),
    });
  }

  function fromGametools(game, s) {
    const guid = String(s.serverId || s.battlelogId || s.gameId || '').toLowerCase();
    return {
      game, source: 'gametools', guid, name: String(s.prefix || s.server || '').trim() || 'Unnamed server',
      players: num(s.playerAmount), bots: null, maxPlayers: num(s.maxPlayers), queue: num(s.inQue ?? s.inQueue) || null,
      map: null, mapLabel: s.currentMap || s.map || '', mode: modeLabel(s.mode), region: s.region || null,
      country: s.country || null, password: null, image: s.url || null, detail: null,
    };
  }

  async function listFromSnow(game) {
    const data = await getJson(`${SNOW}servers?game=${game}`, 45_000);
    return { servers: (data.servers || []).map(s => fromSnow(game, s)), problems: data.problems || [] };
  }

  async function listFromBflist(game, onProgress) {
    const all = [];
    let cursor = null, after = null;
    for (let page = 0; page < 30; page++) {
      const url = `${BFLIST}${game}/servers?perPage=100` +
        (cursor ? `&cursor=${encodeURIComponent(cursor)}&after=${encodeURIComponent(after)}` : '');
      const data = await getJson(url);
      const batch = data.servers || [];
      if (!batch.length) break;
      all.push(...batch.map(s => fromBflist(game, s)));
      if (onProgress) onProgress(all.slice());
      if (!data.hasMore || !data.cursor) break;
      cursor = data.cursor;
      after = `${batch[batch.length - 1].ip}:${batch[batch.length - 1].port}`;
    }
    return { servers: all, problems: [] };
  }

  async function listFromGametools(game) {
    const data = await getJson(`${GAMETOOLS}${game}/servers/?name=&region=all&platform=pc&limit=250&lang=en-us`);
    return { servers: (data.servers || []).map(s => fromGametools(game, s)), problems: [] };
  }

  const kept = new Map();

  async function listServers(game, { onProgress, fresh } = {}) {
    const hit = kept.get(game);
    if (hit && !fresh && Date.now() - hit.at < KEEP_MS) return hit.result;
    const problems = [];
    const tries = [];
    if ((await snowStatus()).running) tries.push(['snow', () => listFromSnow(game)]);
    tries.push(['bflist', () => listFromBflist(game, list => onProgress && onProgress({ source: 'bflist', servers: list, partial: true }))]);
    if (GAMES[game].gametools) tries.push(['gametools', () => listFromGametools(game)]);
    for (const [source, run] of tries) {
      try {
        const got = await run();
        const servers = got.servers.filter(s => GUID.test(s.guid));
        if (!servers.length && source !== tries[tries.length - 1][0]) {
          problems.push(`${SOURCES[source].label} had no servers`);
          continue;
        }
        const result = { source, servers, problems: problems.concat(got.problems) };
        kept.set(game, { at: Date.now(), result });
        return result;
      } catch (error) {
        problems.push(`${SOURCES[source].label}: ${error.message}`);
      }
    }
    const saved = window.SNOW_SNAPSHOT && window.SNOW_SNAPSHOT[game];
    if (saved) return { source: 'snapshot', servers: saved.servers.map(s => fromBflist(game, s)), problems, takenAt: saved.at };
    const error = new Error(problems.join('; ') || 'No source answered');
    error.problems = problems;
    throw error;
  }

  async function serverDetail(server) {
    if (server.detail) return server.detail;
    if (server.source !== 'snow') return null;
    const d = await getJson(`${SNOW}server?game=${server.game}&guid=${encodeURIComponent(server.guid)}`, 30_000);
    server.detail = snowDetail(server.game, d);
    return server.detail;
  }

  async function findServer(game, guid) {
    const result = await listServers(game);
    return { source: result.source, server: result.servers.find(s => s.guid === guid) || null };
  }

  function joinLink(game, guid, { password, role, squad } = {}) {
    const q = new URLSearchParams();
    if (password) q.set('pw', password);
    if (role && role !== 'soldier') q.set('role', role);
    if (squad && /^\d+$/.test(squad)) q.set('squad', squad);
    const query = q.toString();
    return `snow://${game}/join/${guid}${query ? '?' + query : ''}`;
  }

  const PASSWORDS = 'snow-server-passwords';

  function passwordKey(game, guid) {
    return `${game}:${String(guid).toLowerCase()}`;
  }

  function savedPassword(game, guid) {
    try { return (JSON.parse(localStorage.getItem(PASSWORDS) || '{}') || {})[passwordKey(game, guid)] || ''; } catch { return ''; }
  }

  function rememberPassword(game, guid, password) {
    if (!password) return;
    try {
      const all = JSON.parse(localStorage.getItem(PASSWORDS) || '{}') || {};
      all[passwordKey(game, guid)] = password;
      localStorage.setItem(PASSWORDS, JSON.stringify(all));
    } catch { }
  }

  function battlelogLink(game, guid) {
    return GAMES[game] && GAMES[game].battlelog ? `https://battlelog.battlefield.com/${game}/servers/show/pc/${guid}/` : null;
  }

  function shareLink(game, guid, name) {
    const url = new URL('join.html', location.href);
    url.search = new URLSearchParams(name ? { game, server: guid, name } : { game, server: guid }).toString();
    url.hash = '';
    return url.href;
  }

  const regionName = region => REGIONS[region] || region || '';

  function regionLabel(s) {
    return [regionName(s.region), s.country].filter(Boolean).join(' · ');
  }

  function escape(text) {
    return String(text ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  window.Snow = {
    GAMES, SOURCES, RELEASES, GUID, snowStatus, listServers, serverDetail, findServer, joinLink, battlelogLink, shareLink,
    savedPassword, rememberPassword,
    regionName, regionLabel, mapImage, modeLabel, escape,
    normalize: { fromBflist, fromSnow, fromGametools, snowDetail },
  };
})();
