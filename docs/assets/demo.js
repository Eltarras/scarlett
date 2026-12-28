/* The small Scarlett on the home page (docs/index.html, #demo). It copies what Scarlett 0.2.9 does: Home with Quick
   Resume, a game's page, the Library, the in-game menu, Suspend, Switch to and the resume screen. The games are in
   demo-games.js, the looks in demo.css. No storage, no requests: closing the page forgets everything.

   It must never hold on to the page. Tab always moves on, Esc on Home or in a game lets go, Up and Down with nothing
   to do in the demo scroll the page, and a controller belongs to the page until someone presses A or a direction with
   the demo on screen. B on Home gives it back; the triggers and the right stick are always the page's. */
(() => {
  const demo = document.querySelector('#demo'), box = demo?.querySelector('.box');
  if (!box) return;
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  const games = GAMES.list, HEIGHT = GAMES.H, game = id => games.find(g => g.id === id);

  // ---------- What it remembers ----------
  const S = {
    view: 'home',            // home | page | library | none | game | menu | resume
    tab: 0, theme: '',
    picked: 'relay',         // the game the ring is on
    running: null,           // one game at a time
    suspended: [{ id: 'relay', at: Date.now() - 26 * 6e4 }],            // the last suspended first
    minutes: { trailbound: 11, buoys: 190, parcel: 1500 },              // since each was played
    save: { relay: game('relay').left() },                              // where each game stands
    began: { relay: Date.now() - 41 * 6e4 },                            // when it was started
    page: null, done: 0, left: null,
  };
  const state = id => S.running === id ? 'running' : S.suspended.some(s => s.id === id) ? 'suspended' : 'closed';
  // Quick Resume lists the running game first, then the last suspended; Jump back in has the rest, last played first.
  const quick = () => [S.running, ...S.suspended.map(s => s.id)].filter(Boolean);
  const rest = () => games.map(g => g.id).filter(id => !quick().includes(id)).sort((a, b) => S.minutes[a] - S.minutes[b]);
  const ago = m => m < 2 ? 'just now' : m < 60 ? Math.floor(m) + ' minutes ago' : m < 120 ? 'an hour ago' : m < 1440 ? Math.floor(m / 60) + ' hours ago' : 'yesterday';
  const since = at => Math.max(1, Math.floor((Date.now() - at) / 6e4)) + ' min'; // never less than a minute, as in Scarlett
  const verb = id => ({ running: 'Return to game', suspended: 'Resume', closed: 'Open' })[state(id)];
  const status = id => ({ running: 'Running in the background', suspended: 'Suspended · resumes right where you left off', closed: 'Last played ' + ago(S.minutes[id]) })[state(id)];

  // ---------- The screen ----------
  const scr = document.createElement('div');
  scr.className = 'scr'; scr.setAttribute('role', 'group'); scr.setAttribute('aria-label', 'A small Scarlett you can use, with invented games');
  const live = document.createElement('p');
  live.className = 'vh'; live.setAttribute('role', 'status');
  box.querySelector('img').hidden = true;
  box.append(scr, live);
  const say = text => live.textContent = text;
  const cc = demo.querySelector('#cc'), trys = [...demo.querySelectorAll('.trys li')];

  const icon = d => `<svg viewBox="0 0 24 24" aria-hidden="true">${d}</svg>`;
  const I = {
    home: icon('<path d="M4 11 12 4l8 7v9h-5v-6H9v6H4z"/>'),
    library: icon('<path d="M4 4h4v16H4zM8 4h4v16H8zM13 5l4-1 4 15-4 1z"/>'),
    store: icon('<path d="M5 8h14v12H5zM5 13h14M12 8v12M12 8C8 8 7 3 10 4s2 4 2 4 0-3 2-4 2 4-2 4"/>'),
    friends: icon('<circle cx="9" cy="8" r="3.4"/><path d="M3 20c0-8 12-8 12 0zM16 5a3 3 0 0 1 0 6M18 14c2 1 3 3 3 6"/>'),
    pause: icon('<path d="M7 4h3v16H7zM14 4h3v16h-3z"/>'),
    x: icon('<path d="m5 5 14 14M19 5 5 19"/>'),
    play: icon('<path d="m6 4 14 8-14 8z"/>'),
    star: icon('<path d="m12 3 2.7 6 6.3.6-4.8 4.3 1.4 6.3L12 17l-5.6 3.2 1.4-6.3L3 9.6 9.3 9z"/>'),
    gauge: icon('<path d="M4 17a8.5 8.5 0 1 1 16 0M12 15l4-6"/>'),
    pad: icon('<rect x="2" y="7" width="20" height="11" rx="5"/><path d="M7 10.5v4M5 12.5h4M16 11.5v.1M18 13.5v.1"/>'),
    power: icon('<path d="M12 3v9M7 6a8 8 0 1 0 10 0"/>'),
    sun: icon('<circle cx="12" cy="12" r="4"/><path d="M12 2v3M12 19v3M2 12h3M19 12h3"/>'),
    volume: icon('<path d="M4 9h4l5-4v14l-5-4H4zM17 9c2 2 2 4 0 6"/>'),
  };
  const TABS = [['home', 'Home'], ['library', 'Library'], ['game-pass', 'Game Pass'], ['store', 'Store'], ['friends', 'Friends']];
  const ABOUT = { 2: 'what is in Game Pass, to install from here', 3: 'games from Steam, Epic and Xbox, to look through and open', 4: 'your Steam, Epic and Xbox friends on one page' };
  const BLADES = [4, 1, 0, 2, 3]; // the order of the tabs under the Blades theme

  // "Press A to jump" is said in the words of whatever the visitor is using.
  const how = text => text.replace('Press A', document.documentElement.classList.contains('pad') ? 'Press A' : matchMedia('(hover:none)').matches ? 'Tap' : 'Click');

  // A picture of each game is drawn once, then copied wherever it is shown.
  const pics = {};
  function picture(id, wide) {
    const key = id + (wide ? ' wide' : '');
    if (!pics[key]) {
      const g = game(id), c = document.createElement('canvas'), w = wide ? 760 : 260, z = wide ? 1.6 : 1.5;
      c.width = w * z; c.height = HEIGHT * z;
      const x = c.getContext('2d'); x.scale(z, z);
      const s = { ...g.left(), taken: {}, on: id === 'buoys' ? { 2: 1, 3: 1 } : id === 'relay' };
      if (id === 'relay') { s.x = wide ? 2560 : 2620; delete s.abs; }
      if (id === 'parcel') s.x = wide ? 860 : 1010;
      if (id === 'buoys' && !wide) s.x = 640;
      g.draw(x, w, s, true); pics[key] = c;
    }
    const from = pics[key], c = document.createElement('canvas');
    c.width = from.width; c.height = from.height; c.getContext('2d').drawImage(from, 0, 0);
    return c;
  }

  // ---------- Its pages ----------
  const glyph = (t, square) => `<span class="gl${square ? ' sq' : ''}" aria-hidden="true">${t}</span>`;
  const hints = list => `<div class="hint">${list.map(([k, text, what]) => `<button type="button" tabindex="-1"${/A|B/.test(k) ? ' aria-hidden="true"' : ''} data-do="${what}">${glyph(k)}${text}</button>`).join('')}</div>`; // A and B only repeat a button that is there already
  const clock = '<div class="clock"><span>42%</span>11:58 AM</div>';
  function bar() {
    const tabs = TABS.map(([key, name], i) => `<button type="button" data-tab="${i}" aria-label="${name}"${S.tab === i ? ' class="on" aria-current="page"' : ''}>${I[key] || '<span class="gp">GAME<br>PASS</span>'}</button>`).join('');
    let html = `<div class="bar2"><div class="who"><i aria-hidden="true">D</i><span>DemoPlayer</span></div><div class="tb">${glyph('LB', 1)}${tabs}${glyph('RB', 1)}</div>${clock}</div>`;
    if (S.theme === 'blades') {
      const at = BLADES.indexOf(S.tab); // the tabs before the open one stack on the left, those after it on the right
      html += BLADES.map((i, n) => n === at ? '' : `<button type="button" class="blade ${n < at ? 'l' : 'r'}${Math.abs(n - at) === 1 ? ' by' : ''}" style="--n:${n < at ? n : 4 - n}" data-tab="${i}" aria-label="${TABS[i][1]}">${I[TABS[i][0]] || '<span class="gp">GP</span>'}<span aria-hidden="true">${TABS[i][1]}</span></button>`).join('');
    }
    return html;
  }
  function tile(id) {
    const g = game(id), s = state(id), name = s === 'running' ? 'Running' : 'Suspended';
    return `<button type="button" class="t2" data-id="${id}" style="--g:${g.glow}" aria-label="${g.name}, ${s === 'closed' ? 'not running' : s}. ${verb(id)}"><span class="c" data-pic="${id}" data-wide></span>`
      + (s === 'closed' ? '' : `<span class="s${s === 'running' ? ' r' : ''}"><i></i>${name}</span>`) + `<span class="n">${g.name}</span></button>`;
  }
  const PAGES = {
    home() {
      const q = quick(), r = rest();
      return `<div class="art"></div>${bar()}<div class="hero2"></div><div class="row2"><div class="lane">`
        + (q.length ? `<div class="grp q"><span>Quick Resume</span>${q.map(tile).join('')}</div>` : '')
        + (r.length ? `<div class="grp"><span>Jump back in</span>${r.map(tile).join('')}</div>` : '') + '</div></div><div class="hw"></div>';
    },
    page() {
      const g = game(S.page), rests = state(g.id) === 'suspended', go = rests ? 'Resume' : 'Play';
      return `<div class="art" data-pic="${g.id}" data-wide></div><div class="bar2"><button type="button" class="chip back" data-do="b">${glyph('B')} ${TABS[S.tab][1]}</button></div>`
        + `<div class="hero2"><span class="chip">Added by you · Installed</span><b>${g.name}</b><p>${rests ? 'Suspended with Quick Resume · picks up right where you left off' : 'Last played ' + ago(S.minutes[g.id])}</p><button type="button" class="go" data-do="play">${glyph('A')}${go}</button><p class="ab">${how(g.what)}</p></div>${hints([['A', go, 'play'], ['B', 'Back', 'b']])}`;
    },
    library: () => `${bar()}<div class="side"><span>Installed</span><p>${games.length} games · All stores</p></div><div class="grid2">`
      + games.map(g => `<button type="button" class="cv" data-id="${g.id}" style="--g:${g.glow}" aria-label="${g.name}. Open"><span class="c" data-pic="${g.id}"></span><span class="n">${g.name}</span></button>`).join('')
      + `</div>${hints([['A', 'Open', 'a'], ['B', 'Home', 'b']])}`,
    none: () => `${bar()}<b>${TABS[S.tab][1]}</b><p>This tab isn’t part of the demo. In Scarlett it shows ${ABOUT[S.tab]}.</p><button type="button" class="go" data-do="b">${glyph('B')}Home</button>`,
    game: () => `<canvas></canvas><span class="hud" aria-hidden="true"></span><span class="tip" aria-hidden="true">${how(game(S.running).what).split('. ').pop()}</span>`,
    menu() {
      const g = game(S.running), button = (what, pic, text) => `<button type="button" class="mb" data-do="${what}">${pic}${text}</button>`;
      return `<div class="bar2"><div class="who">${I.pause}<span>Paused</span></div><div class="tb" aria-hidden="true">${glyph('LB', 1)}<span class="on">${I.play}</span>${I.star}${I.gauge}${I.pad}${I.power}${glyph('RB', 1)}</div>${clock}</div>`
        + `<div class="lv" aria-hidden="true"><div>60<i style="--v:60%"></i>${I.sun}</div><div>45<i style="--v:45%"></i>${I.volume}</div></div>`
        + `<div class="mm"><span class="chip">Added by you</span><b>${g.name}</b><p>Paused · playing for ${since(S.began[g.id])}</p><div class="mg"><button type="button" class="mb w" data-do="b">${glyph('A')}Resume</button>${button('home', I.home, 'Home')}${button('suspend', I.pause, 'Suspend')}${button('close', I.x, 'Close game')}</div></div>`
        + '<div class="pw" aria-hidden="true"><small>Power</small>Performance · 17 W</div>'
        + (S.suspended.length ? `<div class="sws"><span>SWITCH TO</span><div>${S.suspended.map(s => `<button type="button" class="sw" data-switch="${s.id}" data-pic="${s.id}" data-wide aria-label="Switch to ${game(s.id).name}"><span>${game(s.id).name}<small>Suspended ${since(s.at)} ago</small></span></button>`).join('')}</div></div>` : '')
        + hints([['A', 'Select', 'a'], ['B', 'Resume', 'b']]);
    },
    resume: () => `<div class="art" data-pic="${S.running}" data-wide></div><div class="hero2"><b>${game(S.running).name}</b></div><div class="cor">QUICK RESUME<small>Picking up where you left off</small></div>`,
  };

  // items are the things the ring can be on; cur is the one it is on. entered: someone is using it with keys or a controller.
  let el, items = [], cur = 0, asking = null, canvas, ctx, drawn = '', returning = false;
  const inside = () => scr.contains(document.activeElement);
  const loose = () => !document.activeElement || document.activeElement === document.body;
  function show(view) {
    const had = inside() || returning && loose(); // keep the focus here only if it was here
    S.view = view; stop();
    el = document.createElement('div'); el.className = 'view v-' + view; el.innerHTML = PAGES[view]();
    if (S.theme === 'blades' && ['home', 'library', 'none'].includes(view)) { const at = BLADES.indexOf(S.tab); el.classList.add('between'); el.style.cssText = `--before:${at};--after:${4 - at}`; }
    el.querySelectorAll('[data-pic]').forEach(e => e.prepend(picture(e.dataset.pic, e.dataset.wide !== undefined)));
    if (view === 'menu') { scr.firstChild.inert = true; scr.firstChild.classList.add('covered'); scr.append(el); } else scr.replaceChildren(el);
    items = [...el.querySelectorAll('.t2,.go,.cv,.mb,.sw')];
    drawn = '';
    cur = view === 'home' || view === 'library' ? Math.max(0, items.findIndex(i => i.dataset.id === S.picked)) : 0;
    if (view === 'game') {
      const g = game(S.running); canvas = el.querySelector('canvas'); ctx = canvas.getContext('2d');
      canvas.tabIndex = 0; canvas.setAttribute('role', 'button'); canvas.setAttribute('aria-label', `${g.name}, a small game. ${g.what.replace('Press A', 'Press Enter')} M opens the menu.`);
      size(); paint(); start();
      if (had) canvas.focus({ preventScroll: true });
    }
    aim(cur, had);
    returning = had && view === 'resume';
    cc.disabled = view !== 'game';
    steps();
  }
  function aim(i, focus) {
    if (!items.length) return;
    cur = Math.max(0, Math.min(items.length - 1, i));
    items.forEach((e, j) => e.classList.toggle('f', j === cur));
    if (S.view === 'home') { S.picked = items[cur].dataset.id; hero(); slide(); } else if (S.view === 'library') S.picked = items[cur].dataset.id;
    if (focus) items[cur].focus({ preventScroll: true });
  }
  // The large words and the picture behind them follow the game that is picked.
  function hero() {
    const id = S.picked, s = state(id);
    if (drawn === id) return;
    const art = el.querySelector('.art'), c = picture(id, true);
    if (!calm && drawn) c.animate([{ opacity: 0 }, { opacity: 1 }], 220);
    art.append(c); setTimeout(() => { while (art.children.length > 1) art.firstChild.remove(); }, 230);
    drawn = id;
    el.querySelector('.hero2').innerHTML = `<span class="chip">Added by you</span><b>${game(id).name}</b><p>${status(id)}</p><button type="button" tabindex="-1" class="go" data-do="a">${glyph('A')}${verb(id)}</button>`;
    el.querySelector('.hw').innerHTML = hints([['A', verb(id), 'a'], ...(s === 'closed' ? [] : [['X', 'Close game', 'x']]), ...(s === 'running' ? [['Y', 'Suspend', 'y']] : [])]);
  }
  // The row moves only as far as the picked game needs.
  function slide() {
    requestAnimationFrame(() => {
      const lane = el.querySelector('.lane'); if (!lane) return;
      const w = scr.clientWidth, em = parseFloat(getComputedStyle(scr).fontSize), small = w < 640; let x = 0;
      for (let e = items[cur]; e && e !== lane; e = e.offsetParent) x += e.offsetLeft;
      const over = x + (small ? 17 : 24) * em + lane.offsetLeft + 2 * em - w + (S.theme === 'blades' ? (small ? 3 : 9) * em : 0);
      lane.style.transform = `translateX(${-Math.max(0, over)}px)`;
    });
  }

  // ---------- A game, while it is on screen and not paused ----------
  let raf = 0, last = 0, seen = true, fine = 1, slow = 0;
  function size() { const r = scr.getBoundingClientRect(), z = Math.min(devicePixelRatio || 1, 2, 1600 / r.width) * fine; canvas.width = r.width * z; canvas.height = r.height * z; }
  function paint() {
    const z = canvas.height / HEIGHT, g = game(S.running), s = S.save[S.running], hud = scr.querySelector('.hud'), text = g.hud(s);
    ctx.setTransform(z, 0, 0, z, 0, 0); g.draw(ctx, canvas.width / z, s);
    if (hud.textContent !== text) hud.textContent = text;
  }
  function frame(now) {
    const took = last ? now - last : 0; last = now;
    game(S.running).step(S.save[S.running], Math.min(.05, took / 1000));
    slow = Math.max(0, slow + (took > 24 ? 1 : -1)); // a device that can't keep up draws fewer pixels, down to about half as wide
    if (slow > 15 && fine > .6) { fine *= .75; slow = 0; size(); }
    paint(); raf = requestAnimationFrame(frame);
  }
  function stop() { cancelAnimationFrame(raf); raf = 0; }
  function start() { stop(); last = 0; if (S.view === 'game' && seen) raf = requestAnimationFrame(frame); }
  function tapGame() { game(S.running).tap(S.save[S.running]); const tip = scr.querySelector('.tip'); if (tip) setTimeout(() => tip.style.opacity = 0, 900); }

  // ---------- What Scarlett does ----------
  function suspend(id) {
    S.running = null; S.left = id; S.suspended.unshift({ id, at: Date.now() });
    if (S.done === 1) S.done = 2;
  }
  // Starts, resumes or returns to a game. The one you leave for it is suspended first.
  function enter(id) {
    const was = state(id);
    if (was === 'running') { show('game'); say('Back in ' + game(id).name); return; }
    if (S.running) suspend(S.running);
    S.suspended = S.suspended.filter(s => s.id !== id); S.running = id; S.minutes[id] = 0;
    if (was === 'suspended') {
      show('resume'); say('Quick Resume: ' + game(id).name);
      setTimeout(() => { if (S.view === 'resume') { show('game'); tried(); } }, 1100);
    } else { S.save[id] = game(id).fresh(); S.began[id] = Date.now(); show('game'); say(game(id).name + ' started'); tried(); }
  }
  function menu() {
    if (asking) return;
    if (S.view === 'game') { show('menu'); say('In-game menu. The game is paused.'); } else if (S.view === 'menu') back();
  }
  function home(id) { S.tab = 0; if (id) S.picked = id; show('home'); }
  function back() {
    if (S.view === 'menu') {
      const had = inside(); el.remove(); el = scr.firstChild; el.inert = false; el.classList.remove('covered');
      S.view = 'game'; items = []; cc.disabled = false; start(); steps();
      if (had) canvas.focus({ preventScroll: true });
    } else if (S.view === 'page') S.tab === 1 ? show('library') : home();
    else home();
  }
  function toast(text) {
    scr.querySelector('.toast')?.remove();
    const t = document.createElement('div'); t.className = 'toast'; t.setAttribute('aria-hidden', 'true'); t.textContent = text;
    scr.append(t); setTimeout(() => t.remove(), 2900); say(text);
  }
  // As in Scarlett, Close game is picked, so A closes at once. Home and the in-game menu each have their own words.
  function askToClose(id) {
    const d = document.createElement('div'), name = game(id).name, inMenu = S.view === 'menu';
    const title = inMenu ? `Close ${name}?` : 'Are you sure?', text = inMenu ? 'The game closes right away. Anything since your last save is lost, so save in the game first if you can.' : `Close ${name}? It closes right away; anything since your last save is lost.`;
    d.className = 'ask'; d.setAttribute('role', 'alertdialog'); d.setAttribute('aria-label', title + ' ' + text);
    d.innerHTML = `<div><b>${title}</b><p>${text}</p><button type="button" class="mb bad" data-do="closed">${glyph('A')}Close game</button><button type="button" class="mb" data-do="cancel">${glyph('B')}Cancel</button></div>`;
    const had = inside();
    asking = { id, items, cur }; [...el.children].forEach(e => e.inert = true); el.append(d);
    items = [...d.querySelectorAll('.mb')]; aimAnswer(0, had);
  }
  function aimAnswer(i, focus) { cur = i; items.forEach((e, j) => e.classList.toggle('f', j === i)); if (focus) items[i].focus({ preventScroll: true }); }
  function answer(close) {
    const { id } = asking, had = inside();
    if (close) {
      asking = null; S.suspended = S.suspended.filter(s => s.id !== id); if (S.running === id) S.running = null;
      delete S.save[id]; S.minutes[id] = 0; home(id); toast(game(id).name + ' closed'); return;
    }
    el.querySelector('.ask').remove(); [...el.children].forEach(e => e.inert = false);
    ({ items, cur } = asking); asking = null; if (had) items[cur].focus({ preventScroll: true });
  }
  function pickTab(i) { if (asking || !['home', 'library', 'none'].includes(S.view)) return false; S.tab = i; i === 0 ? home() : show(i === 1 ? 'library' : 'none'); say(TABS[i][1]); return true; }
  function stepTab(d) { const o = S.theme === 'blades' ? BLADES : [0, 1, 2, 3, 4]; return pickTab(o[(o.indexOf(S.tab) + d + 5) % 5]); }

  // The three things to try: resume a game, suspend it, come back to it.
  function tried() {
    if (S.done === 0) S.done = 1;
    if (S.done === 2 && S.left === S.running) S.done = 3;
    steps();
  }
  function steps() {
    trys.forEach((li, i) => { li.classList.toggle('ok', i < S.done); li.classList.toggle('now', i === S.done); li.querySelector('.vh').textContent = i < S.done ? ', done' : ''; });
    cc.classList.toggle('now', S.done === 1 && S.view === 'game');
  }

  // ---------- Buttons. Each answers whether it had something to do; what it didn't is the page's ----------
  function act(what) {
    if (asking) {
      if (what === 'a') what = items[cur].dataset.do;
      if (what === 'closed') answer(true); else if (what === 'cancel' || what === 'b') answer(false);
      return true;
    }
    const id = S.view === 'menu' ? S.running : S.picked, at = S.view;
    if (what === 'a') {
      if (at === 'home') { if (state(id) === 'closed') { S.page = id; show('page'); } else enter(id); }
      else if (at === 'library') { S.page = id; show('page'); }
      else if (at === 'page') enter(S.page);
      else if (at === 'none') back();
      else if (at === 'game') tapGame();
      else if (at === 'menu') items[cur].dataset.switch ? enter(items[cur].dataset.switch) : act(items[cur].dataset.do);
    } else if (what === 'play') enter(S.page);
    else if (what === 'b') { if (at === 'home' || at === 'game') return false; back(); }
    else if (what === 'home') home(id);
    else if (what === 'close' || what === 'x' && at === 'home' && state(id) !== 'closed') askToClose(id);
    else if (what === 'suspend' || what === 'y' && at === 'home' && state(id) === 'running') { suspend(id); home(id); toast(game(id).name + ' suspended'); }
    else return false;
    return true;
  }
  function move(d) {
    if (asking) { if (d === 'left' || d === 'right') aimAnswer(1 - cur, true); return true; }
    if (!items.length) return false;
    if (S.view === 'home') { if (d === 'up' || d === 'down') return false; aim(cur + (d === 'left' ? -1 : 1), true); return true; }
    const a = items[cur].getBoundingClientRect(); let best = -1, near = 1e9;
    items.forEach((e, i) => {
      if (i === cur) return;
      const r = e.getBoundingClientRect(), dx = r.left + r.width / 2 - a.left - a.width / 2, dy = r.top + r.height / 2 - a.top - a.height / 2, across = d === 'left' || d === 'right';
      const that = d === 'left' ? dx < -4 && Math.abs(dy) < a.height * .7 : d === 'right' ? dx > 4 && Math.abs(dy) < a.height * .7 : d === 'up' ? r.bottom <= a.top + 4 : r.top >= a.bottom - 4;
      const far = across ? Math.abs(dx) + Math.abs(dy) * 3 : Math.abs(dy) + Math.max(0, r.left - a.right, a.left - r.right) * 3; // what is in line comes first, the leftmost before the rest
      if (that && far < near) { near = far; best = i; }
    });
    if (best < 0) return d === 'left' || d === 'right';
    aim(best, true); return true;
  }
  function press(b) {
    if (S.view === 'resume') return !/up|down/.test(b);
    if (b === 'both') { if (S.view !== 'game' && S.view !== 'menu') return false; menu(); return true; }
    if (b === 'lb' || b === 'rb') return stepTab(b === 'lb' ? -1 : 1) || true;
    return /up|down|left|right/.test(b) ? move(b) : act(b);
  }
  const leave = () => { if (inside()) document.activeElement.blur(); returning = false; };

  // ---------- Mouse and touch: pointing at a game picks it and a click opens it; a finger's first tap picks, the next opens ----------
  let finger = false, acted = false; // the game answers on the way down; a screen reader's click comes with no press before it
  scr.addEventListener('pointerdown', e => { finger = e.pointerType !== 'mouse'; acted = S.view === 'game' && e.button === 0; if (acted) { e.preventDefault(); canvas.focus({ preventScroll: true }); tapGame(); } });
  scr.addEventListener('pointermove', e => {
    if (e.pointerType !== 'mouse' || !e.movementX && !e.movementY || asking) return;
    const i = items.indexOf(e.target.closest('.t2,.cv,.mb,.sw')); if (i >= 0 && i !== cur) aim(i);
  });
  scr.addEventListener('click', e => {
    const b = e.target.closest('button');
    if (!b) { if (e.target === canvas && !acted) tapGame(); acted = false; return; }
    if (b.dataset.tab !== undefined) return pickTab(+b.dataset.tab);
    if (b.dataset.switch) return enter(b.dataset.switch);
    if (b.dataset.do) return act(b.dataset.do);
    const i = items.indexOf(b); if (i < 0) return;
    if (i !== cur) { aim(i, true); if (finger) { finger = false; return; } }
    finger = false;
    act('a');
  });
  scr.addEventListener('focusin', e => { const i = items.indexOf(e.target); if (i >= 0 && i !== cur && e.target.matches(':focus-visible')) asking ? aimAnswer(i) : aim(i); });
  cc.addEventListener('click', () => { menu(); if (S.view === 'menu') aim(0, true); });
  demo.querySelectorAll('.looksel button').forEach((b, i, all) => b.addEventListener('click', () => {
    all.forEach(o => o.setAttribute('aria-pressed', o === b));
    S.theme = b.dataset.t; scr.className = 'scr ' + S.theme;
    if (!asking && ['home', 'library', 'none'].includes(S.view)) show(S.view);
    say(b.textContent + ' theme');
  }));

  // ---------- Keyboard, while the focus is in it ----------
  const KEYS = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down', escape: 'b', x: 'x', y: 'y', q: 'lb', e: 'rb', m: 'both' };
  scr.addEventListener('keydown', e => {
    if (e.altKey || e.metaKey || e.ctrlKey) return;
    const eat = () => { e.preventDefault(); e.stopPropagation(); };
    if (e.key === 'Enter' || e.key === ' ') {
      eat(); if (e.repeat) return;
      const at = document.activeElement; at.dataset?.tab ? pickTab(+at.dataset.tab) : at.classList?.contains('back') ? act('b') : press('a');
      return;
    }
    const b = KEYS[e.key] || KEYS[e.key.toLowerCase()]; if (!b) return;
    if (press(b)) eat(); else if (b === 'b') { eat(); leave(); }
  });

  // ---------- A controller, through the browser's Gamepad API ----------
  // Read once per frame, only while one is connected and the page is showing.
  const NAMES = { 0: 'a', 1: 'b', 2: 'x', 3: 'y', 4: 'lb', 5: 'rb', 6: 'lt', 7: 'rt', 12: 'up', 13: 'down', 14: 'left', 15: 'right' };
  const held = {}; let reading = false;
  const pads = () => { try { return [...navigator.getGamepads()].filter(Boolean); } catch { return []; } };
  function read(now) {
    const p = pads().find(p => p.mapping === 'standard') || pads()[0];
    if (!p || document.hidden) { reading = false; for (const k in held) delete held[k]; return; }
    const down = i => !!p.buttons[i]?.pressed, [x = 0, y = 0, , ry = 0] = p.axes;
    const stick = { left: x < -.55, right: x > .55, up: y < -.55, down: y > .55 };
    for (const i in NAMES) {
      const b = NAMES[i];
      if (!down(i) && !stick[b]) held[b] = 0;
      else if (!held[b]) { held[b] = now + 380; button(b, true); }
      else if (b in stick && now > held[b]) { held[b] = now + 110; button(b, false); }
    }
    if (down(8) && down(9)) { if (!held.both) { held.both = 1; button('both', true); } } else held.both = 0;
    if (Math.abs(ry) > .2) (openDialog() || window).scrollBy({ top: ry * 18, behavior: 'instant' });
    requestAnimationFrame(read);
  }
  const wake = () => { if (!reading && pads().length) { reading = true; document.documentElement.classList.add('pad'); requestAnimationFrame(read); } };
  addEventListener('gamepadconnected', wake); document.addEventListener('visibilitychange', wake); wake();

  const openDialog = () => document.querySelector('dialog[open]');
  let near = false; // more than half of it is on screen
  function button(b, first) {
    const scroll = top => (openDialog() || window).scrollBy({ top: top * innerHeight * .3, behavior: calm ? 'auto' : 'smooth' });
    const section = b => { if (first) document.querySelector(b[0] === 'l' ? '#lb' : '#rb').click(); };
    if (openDialog()) { if (b === 'b' && first) openDialog().close(); else if (b === 'up' || b === 'down') scroll(b === 'up' ? -1 : 1); return; }
    if (b === 'lt' || b === 'rt') return section(b);
    if (near && (inside() || returning)) { // in use: the demo's first, then the page's
      if (press(b)) return;
      if (b === 'b' && S.view === 'home') return leave();
    } else {
      if (b === 'lb' || b === 'rb') return section(b);
      if (near && first && /^(a|left|right|both)$/.test(b)) { (S.view === 'game' ? canvas : items[cur])?.focus({ preventScroll: true }); press(b); return; }
      if (b === 'a' && first && scrollY < innerHeight * .5) return demo.scrollIntoView();
    }
    if (b === 'up' || b === 'down') scroll(b === 'up' ? -1 : 1);
  }

  addEventListener('resize', () => { if (S.view === 'game' || S.view === 'menu') { size(); paint(); } else slide(); });
  new IntersectionObserver(all => {
    const e = all[all.length - 1]; near = e.intersectionRatio > .5;
    if (seen !== e.isIntersecting) { seen = e.isIntersecting; if (S.view === 'game') start(); }
  }, { threshold: [0, .51] }).observe(box);
  GAMES.ready.then(() => { show('home'); demo.classList.add('on'); });
  document.fonts?.ready.then(() => el && slide());
})();
