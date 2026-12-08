'use strict';

/* =====================================================================
   Ludo: interface. Conversa com o programa (C#) por mensagens do WebView2.
   ===================================================================== */

const host = window.chrome && window.chrome.webview;
const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const artUrl = f => f ? (host ? `https://dados.ludo/art/${encodeURIComponent(f)}` : f) : '';

const S = {
  games: [], settings: {}, running: null, pad: null, pads: 0, startup: false, gameBarGuideDisabled: false,
  defaultFolder: '', tab: 'recent', selectedId: null, input: 'keyboard', loaded: false,
};

/* ---------------- ponte com o programa ---------------- */

let seq = 0;
const pending = new Map();

function call(type, payload = {}) {
  if (!host) return demoCall(type, payload);
  return new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    host.postMessage({ type, id, ...payload });
  });
}

async function act(promise, okText) {
  try {
    const r = await promise;
    if (okText) toast(okText);
    return r;
  } catch (e) {
    toast(e.message || String(e));
    throw e;
  }
}

host?.addEventListener('message', e => {
  const m = e.data;
  if (m.replyTo) {
    const p = pending.get(m.replyTo);
    if (!p) return;
    pending.delete(m.replyTo);
    m.ok ? p.resolve(m.data) : p.reject(new Error(m.error || 'Algo deu errado.'));
    return;
  }
  switch (m.event) {
    case 'state': onState(m); break;
    case 'input': setInput(m.kind); onButton(m.button, m.repeat); break;
    case 'shown': onShown(); break;
    case 'toast': toast(m.text); break;
    case 'closing':
      while (layers.length) closeTop(true);
      focusSelected(true);
      toast(`Fechando ${m.title}…`);
      break;
  }
});

/* ---------------- estado ---------------- */

function onState(m) {
  const first = !S.loaded;
  Object.assign(S, {
    games: m.games || [], settings: m.settings || {}, running: m.running, pad: m.pad, pads: m.pads,
    startup: m.startup, gameBarGuideDisabled: m.gameBarGuideDisabled, defaultFolder: m.defaultFolder, loaded: true,
  });
  if (m.pad && S.input === 'keyboard' && first) S.input = m.pad;
  applyTheme();
  if (first && !S.games.some(g => g.lastPlayed)) S.tab = 'all';
  renderTopbar();
  renderShelf();
  for (const l of layers) l.refresh?.();
  if (first) focusSelected(true);
  renderHints();
}

function game(id) { return S.games.find(g => g.id === id); }
function selectedGame() { return game(S.selectedId); }

function applyTheme() {
  const root = document.documentElement;
  root.dataset.theme = S.settings.theme || 'noite';
  updateAccent();
}

function updateAccent() {
  const st = S.settings;
  const g = selectedGame();
  const color = st.adaptiveColor && g?.color ? g.color : (st.accent || '');
  const root = document.documentElement.style;
  if (color) {
    root.setProperty('--accent', color);
    root.setProperty('--accent-ink', luminance(color) > 0.5 ? '#16120a' : '#ffffff');
  } else {
    root.removeProperty('--accent');
    root.removeProperty('--accent-ink');
  }
}

function luminance(hex) {
  const n = parseInt(hex.slice(1), 16);
  const c = [(n >> 16) & 255, (n >> 8) & 255, n & 255].map(v => {
    v /= 255;
    return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
}

/* ---------------- barra superior ---------------- */

const PAD_ICON = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"><path d="M7 7h10a5 5 0 0 1 4.9 6l-.8 4a2.5 2.5 0 0 1-4.3 1.2L14.5 16h-5l-2.3 2.2A2.5 2.5 0 0 1 2.9 17l-.8-4A5 5 0 0 1 7 7z"/><path d="M7 10.5v3M5.5 12h3"/><circle cx="16" cy="11" r=".6" fill="currentColor"/><circle cx="17.8" cy="12.8" r=".6" fill="currentColor"/></svg>`;

function renderTopbar() {
  const chip = $('#running-chip');
  if (S.running) {
    chip.hidden = false;
    const combo = S.settings.closeCombo || 'back-start';
    chip.innerHTML = `<span class="live-dot"></span><span>Jogando <b>${esc(S.running.title)}</b></span>` +
      (combo !== 'off' ? `<span class="chip-hint">segure ${comboLabel(combo)} para fechar</span>` : '');
  } else chip.hidden = true;

  const pad = $('#pad-status');
  if (S.pads > 0) {
    const name = S.pad === 'playstation' ? 'PlayStation' : 'Xbox';
    pad.innerHTML = `${PAD_ICON}<span>${S.pads > 1 ? S.pads + ' controles' : name}</span>`;
  } else pad.innerHTML = '';
}

function tickClock() {
  $('#clock').textContent = new Date().toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });
}
setInterval(tickClock, 5000);
tickClock();

/* ---------------- prateleira ---------------- */

const time = d => d ? new Date(d).getTime() : 0;
const byTitle = (a, b) => a.title.localeCompare(b.title, 'pt-BR', { sensitivity: 'base' });

function visibleGames() {
  const list = S.games.slice();
  if (S.tab === 'fav') return list.filter(g => g.favorite).sort(byTitle);
  if (S.tab === 'all') return list.sort(byTitle);
  return list.sort((a, b) => (time(b.lastPlayed) - time(a.lastPlayed)) || (time(b.added) - time(a.added)));
}

function coverInner(g) {
  const art = g.cover
    ? `<img class="art" src="${artUrl(g.cover)}" alt="" decoding="async">`
    : genCover(g);
  let tag = '';
  if (S.running?.id === g.id) tag = '<span class="tag live">Jogando</span>';
  else if (g.status) tag = '<span class="tag busy">Identificando</span>';
  return `<div class="frame">${art}</div>${g.favorite ? '<span class="fav" aria-label="Favorito">★</span>' : ''}${tag}`;
}

function genCover(g) {
  return `<div class="gen" style="--c:${esc(g.color || '#3a4677')}">${g.icon ? `<img class="ico" src="${artUrl(g.icon)}" alt="">` : '<span></span>'}<span>${esc(g.title)}</span></div>`;
}

function coverSignature(g) {
  return [g.title, g.cover, g.icon, g.color, g.favorite, g.status, S.running?.id === g.id].join('|');
}

function renderShelf() {
  const track = $('#shelf-track');
  const list = visibleGames();
  const focusedId = document.activeElement?.closest?.('.cover')?.dataset.id;
  const existing = new Map($$('.cover', track).map(el => [el.dataset.id, el]));

  const els = list.map(g => {
    let el = existing.get(g.id);
    existing.delete(g.id);
    if (!el) {
      el = document.createElement('button');
      el.className = 'cover';
      el.dataset.id = g.id;
      el.dataset.nav = '';
      el.addEventListener('focus', () => selectGame(el.dataset.id, el));
      el.addEventListener('click', () => { focusEl(el); primaryAction(game(el.dataset.id)); });
    }
    const sig = coverSignature(g);
    if (el.dataset.sig !== sig) {
      el.dataset.sig = sig;
      el.innerHTML = coverInner(g);
      el.setAttribute('aria-label', g.title);
    }
    return el;
  });
  existing.forEach(el => el.remove());
  els.forEach((el, i) => { if (track.children[i] !== el) track.insertBefore(el, track.children[i] || null); });

  $$('.tab').forEach(t => t.classList.toggle('on', t.dataset.tab === S.tab));
  $('#tab-count').textContent = list.length ? `${list.length} ${list.length === 1 ? 'jogo' : 'jogos'}` : '';

  const empty = $('#shelf-empty');
  if (!S.games.length) {
    empty.hidden = true;
  } else if (!list.length) {
    empty.hidden = false;
    empty.innerHTML = S.tab === 'fav'
      ? `Nenhum favorito ainda. Escolha um jogo e aperte ${glyph('x')} para marcar.`
      : 'Nada aqui por enquanto.';
  } else empty.hidden = true;

  if (focusedId && !list.some(g => g.id === focusedId)) focusSelected();
  if (!list.length) renderHero(null);
  else if (!list.some(g => g.id === S.selectedId)) { S.selectedId = list[0].id; renderHero(list[0]); }
  else renderHero(selectedGame());
}

function selectGame(id, el) {
  const changed = S.selectedId !== id;
  S.selectedId = id;
  scrollShelf(el);
  if (changed) { renderHero(selectedGame()); updateAccent(); }
  renderHints();
}

function scrollShelf(el) {
  const track = $('#shelf-track');
  const pad = parseFloat(getComputedStyle(track).paddingLeft);
  const step = el.offsetWidth + parseFloat(getComputedStyle(track).columnGap || 0);
  const target = Math.max(0, el.offsetLeft - pad - step);
  if (Math.abs(track.scrollLeft - target) > 2) track.scrollTo({ left: target });
}

function switchTab(dir) {
  const tabs = ['recent', 'all', 'fav'];
  S.tab = tabs[(tabs.indexOf(S.tab) + dir + tabs.length) % tabs.length];
  $('#shelf-track').scrollLeft = 0;
  renderShelf();
  const first = $('#shelf-track .cover');
  if (first) focusEl(first);
  sfx('move');
}

$$('.tab').forEach(t => t.addEventListener('click', () => { S.tab = t.dataset.tab; renderShelf(); focusSelected(); }));

/* ---------------- destaque (hero) ---------------- */

function formatPlaytime(sec) {
  if (!sec) return 'Nunca jogado';
  if (sec < 3600) return `${Math.max(1, Math.round(sec / 60))} min`;
  const h = sec / 3600;
  return h < 10 ? `${h.toFixed(1).replace('.', ',')} h` : `${Math.round(h)} h`;
}

function formatLast(d) {
  if (!d) return 'Ainda não';
  const day = 864e5;
  const t = new Date(d);
  const today = new Date(); today.setHours(0, 0, 0, 0);
  const diff = Math.floor((today - new Date(t.getFullYear(), t.getMonth(), t.getDate())) / day);
  if (diff <= 0) return 'Hoje';
  if (diff === 1) return 'Ontem';
  if (diff < 7) return `Há ${diff} dias`;
  return t.toLocaleDateString('pt-BR', { day: 'numeric', month: 'short', year: t.getFullYear() === today.getFullYear() ? undefined : 'numeric' });
}

let heroKey = '';
function renderHero(g) {
  const title = $('#hero-title'), sub = $('#hero-sub'), meta = $('#hero-meta'), logo = $('#hero-logo'), actions = $('#hero-actions');

  if (!g) {
    const key = 'empty:' + S.games.length + S.tab;
    if (heroKey === key) return;
    heroKey = key;
    setBackdrop(null);
    logo.innerHTML = '';
    if (!S.games.length) {
      title.textContent = 'Sua estante está vazia';
      title.className = '';
      sub.innerHTML = 'Arraste jogos, atalhos ou ROMs para esta tela, ou coloque-os na pasta da biblioteca: o Ludo reconhece cada um e busca a capa sozinho.';
      meta.innerHTML = '';
      actions.innerHTML = `
        <button class="btn primary" data-nav data-act="add-files">${glyph('a')}Adicionar arquivos</button>
        <button class="btn plain" data-nav data-act="open-lib">Abrir a pasta da biblioteca</button>`;
    } else {
      title.textContent = S.tab === 'fav' ? 'Seus favoritos aparecem aqui' : 'Nada por aqui';
      sub.textContent = '';
      meta.innerHTML = '';
      actions.innerHTML = '';
    }
    return;
  }

  const running = S.running?.id === g.id;
  const key = [g.id, g.title, g.hero, g.cover, g.logo, g.playSeconds, g.lastPlayed, running, !!S.running, S.settings.showLogos, S.input].join('|');
  if (heroKey === key) return;
  heroKey = key;

  setBackdrop(g);
  const useLogo = S.settings.showLogos && g.logo;
  logo.innerHTML = useLogo ? `<img src="${artUrl(g.logo)}" alt="">` : '';
  title.textContent = g.title;
  title.className = useLogo ? 'sr-only' : (g.title.length > 28 ? 'small' : '');
  sub.textContent = '';
  meta.innerHTML = `
    <div><dt>Tempo de jogo</dt><dd>${formatPlaytime(g.playSeconds)}</dd></div>
    <div><dt>Última vez</dt><dd>${formatLast(g.lastPlayed)}</dd></div>`;

  actions.innerHTML = running
    ? `<button class="btn primary" data-nav data-act="resume">${glyph('a')}Voltar ao jogo</button>
       <button class="btn plain" data-nav data-act="stop">Fechar o jogo</button>
       <button class="btn plain" data-nav data-act="assoc">Associar</button>`
    : `<button class="btn primary" data-nav data-act="play">${glyph('a')}Jogar</button>
       <button class="btn plain" data-nav data-act="assoc">Associar</button>`;
  $('#hero')._last = $('.btn.primary', actions); // subindo da prateleira, cai em "Jogar"
}

$('#hero-actions').addEventListener('click', e => {
  const b = e.target.closest('[data-act]');
  if (!b) return;
  const g = selectedGame();
  switch (b.dataset.act) {
    case 'play': if (g) launch(g); break;
    case 'resume': call('resume'); break;
    case 'stop': if (g) confirmStop(g); break;
    case 'assoc': if (g) openAssoc(g.id); break;
    case 'add-files': call('pickFiles').catch(() => {}); break;
    case 'open-lib': call('openPath', { path: S.settings.libraryFolders?.[0] || S.defaultFolder }); break;
  }
});

let bdTimer, bdFront = 'a', bdUrl = '';
function setBackdrop(g) {
  clearTimeout(bdTimer);
  bdTimer = setTimeout(() => {
    const url = g ? artUrl(g.hero || g.cover) : '';
    const soft = !!(g && !g.hero);
    if (url === bdUrl) return;
    bdUrl = url;
    const back = bdFront === 'a' ? $('#bd-b') : $('#bd-a');
    const front = bdFront === 'a' ? $('#bd-a') : $('#bd-b');
    const show = () => {
      if (bdUrl !== url) return;
      back.style.backgroundImage = url ? `url("${url}")` : 'none';
      back.classList.toggle('soft', soft);
      back.classList.add('on');
      front.classList.remove('on');
      bdFront = bdFront === 'a' ? 'b' : 'a';
    };
    if (!url) return show();
    const img = new Image();
    img.onload = show;
    img.onerror = () => { if (bdUrl === url) { front.classList.remove('on'); } };
    img.src = url;
  }, 110);
}

function primaryAction(g) {
  if (!g) return;
  if (S.running?.id === g.id) call('resume');
  else launch(g);
}

async function launch(g) {
  sfx('ok');
  if (S.running && S.running.id !== g.id) {
    const ok = await confirmDialog(`Abrir ${g.title}?`, `${S.running.title} ainda está aberto. O Ludo deixa ele rodando e passa a acompanhar o novo jogo.`, 'Abrir mesmo assim');
    if (!ok) return;
  }
  act(call('launch', { gameId: g.id })).catch(() => {});
}

async function confirmStop(g) {
  const ok = await confirmDialog(`Fechar ${g.title}?`, 'O Ludo pede para o jogo fechar; se ele não responder em alguns segundos, é encerrado. Progresso não salvo será perdido.', 'Fechar o jogo');
  if (ok) act(call('stopGame'), 'Jogo fechado.').catch(() => {});
}

/* ---------------- navegação espacial ---------------- */

const layers = [];

function activeScope() { return layers.length ? layers[layers.length - 1].el : $('#home'); }

function isShown(el) {
  if (!el.isConnected || el.disabled) return false;
  const r = el.getBoundingClientRect();
  return r.width > 0 && r.height > 0;
}

function navigables(scope) { return $$('[data-nav]', scope).filter(isShown); }

function focusEl(el, instant) {
  if (!el) return;
  el.focus({ preventScroll: true });
  const scroller = el.closest('.sheet, .strip');
  if (scroller) el.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: instant ? 'auto' : 'smooth' });
  if (el.closest('.strip')) el.closest('.sheet')?.querySelector(':scope')?.scrollBy?.(0, 0);
}

function focusFirst(scope = activeScope()) {
  const el = scope.querySelector('[autofocus]') || navigables(scope)[0];
  if (el) focusEl(el, true);
}

function focusSelected(instant) {
  if (layers.length) return focusFirst();
  const el = $(`#shelf-track .cover[data-id="${CSS.escape(S.selectedId || '')}"]`) || $('#shelf-track .cover');
  if (el) { focusEl(el, instant); scrollShelf(el); }
  else focusFirst($('#home'));
}

document.addEventListener('focusin', e => {
  const g = e.target.closest?.('[data-nav-group]');
  if (g) g._last = e.target;
  renderHints();
});

function move(dir) {
  const scope = activeScope();
  const cur = document.activeElement;
  if (!cur || cur === document.body || !scope.contains(cur)) {
    layers.length ? focusFirst(scope) : focusSelected();
    return false;
  }

  const r = cur.getBoundingClientRect();
  const cx = r.left + r.width / 2, cy = r.top + r.height / 2;
  const horizontal = dir === 'left' || dir === 'right';
  let best = null, bestScore = Infinity;

  for (const el of navigables(scope)) {
    if (el === cur) continue;
    const b = el.getBoundingClientRect();
    const bx = b.left + b.width / 2, by = b.top + b.height / 2;
    const dx = bx - cx, dy = by - cy;
    const ok = { left: dx < -4, right: dx > 4, up: b.bottom <= r.top + 4, down: b.top >= r.bottom - 4 }[dir];
    if (!ok) continue;
    let along, across;
    if (horizontal) {
      // Esquerda/direita só andam dentro da mesma linha.
      const overlap = Math.min(r.bottom, b.bottom) - Math.max(r.top, b.top);
      if (overlap <= Math.min(r.height, b.height) * 0.3) continue;
      along = Math.abs(dx);
      across = 0;
    } else {
      along = Math.max(0, dir === 'up' ? r.top - b.bottom : b.top - r.bottom);
      const overlap = Math.min(r.right, b.right) - Math.max(r.left, b.left);
      across = overlap > 0 ? 0 : Math.min(Math.abs(b.left - r.left), Math.abs(dx));
    }
    const score = along + across * 2.2;
    if (score < bestScore) { bestScore = score; best = el; }
  }
  if (!best) return false;

  // Entrando num grupo (prateleira, faixa de imagens): volta para onde estava dentro dele.
  const g1 = cur.closest('[data-nav-group]'), g2 = best.closest('[data-nav-group]');
  if (g2 && g2 !== g1 && g2._last && g2.contains(g2._last) && isShown(g2._last)) best = g2._last;
  focusEl(best);
  return true;
}

/* ---------------- botões ---------------- */

function setInput(kind) {
  if (!kind || S.input === kind) return;
  S.input = kind;
  heroKey = '';
  renderHero(selectedGame());
  renderHints();
  if (!$('#shelf-empty').hidden) renderShelf();
}

function onButton(btn, repeat) {
  const top = layers[layers.length - 1];
  if (top?.onButton?.(btn)) return;
  const ae = document.activeElement;

  switch (btn) {
    case 'up': case 'down': case 'left': case 'right': {
      if (ae?.dataset.cycle !== undefined && (btn === 'left' || btn === 'right')) { ae.dispatchEvent(new CustomEvent('cycle', { detail: btn === 'left' ? -1 : 1 })); sfx('move'); return; }
      if (move(btn)) sfx('move');
      return;
    }
    case 'a': if (!repeat) activate(); return;
    case 'b': back(); return;
    case 'start': top?.kind === 'menu' ? closeTop() : openMenu(); return;
    case 'guide': while (layers.length) closeTop(true); focusSelected(); return;
    case 'back': if (!top) openSettings(); return;
  }
  if (top) return;
  const g = selectedGame();
  switch (btn) {
    case 'lb': case 'lt': switchTab(-1); break;
    case 'rb': case 'rt': switchTab(1); break;
    case 'y': if (g) openAssoc(g.id); break;
    case 'x': if (g) { sfx('ok'); call('toggleFavorite', { gameId: g.id }); } break;
  }
}

function activate() {
  const el = document.activeElement;
  if (!el || el === document.body) { focusSelected(); return; }
  if (el.matches('input')) {
    toast(S.input === 'keyboard' ? 'Digite e aperte Enter.' : 'Use um teclado para digitar (ou Win + Ctrl + O para o teclado virtual).');
    return;
  }
  sfx('ok');
  el.click();
}

function back() {
  if (layers.length) { closeTop(); return; }
  if (document.activeElement?.closest('#hero')) { focusSelected(); sfx('back'); }
}

const KEYMAP = { ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right', Enter: 'a', ' ': 'a', Escape: 'b', Backspace: 'b',
  i: 'y', I: 'y', f: 'x', F: 'x', m: 'start', M: 'start', q: 'lb', Q: 'lb', e: 'rb', E: 'rb' };

document.addEventListener('keydown', e => {
  if (e.key === 'F11') { e.preventDefault(); call('toggleFullscreen'); return; }
  if (e.key === 'F5') { e.preventDefault(); call('reload').catch(() => location.reload()); return; }
  if (e.altKey || e.ctrlKey || e.metaKey) return;
  setInput('keyboard');
  const typing = e.target.matches?.('input');
  if (typing) {
    if (e.key === 'Enter') { e.preventDefault(); e.target.dispatchEvent(new CustomEvent('submit-field')); return; }
    if (e.key === 'Escape') { e.preventDefault(); onButton('b'); return; }
    if (e.key === 'ArrowUp' || e.key === 'ArrowDown') { e.preventDefault(); onButton(KEYMAP[e.key]); }
    return;
  }
  const btn = KEYMAP[e.key];
  if (!btn) return;
  e.preventDefault();
  onButton(btn, e.repeat);
});

document.addEventListener('mousedown', () => setInput('keyboard'));

/* ---------------- dicas na parte de baixo ---------------- */

const PS = {
  a: '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><path d="M3 3l10 10M13 3L3 13"/></svg>',
  b: '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="2.2"><circle cx="8" cy="8" r="5.5"/></svg>',
  x: '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="2.2"><rect x="2.8" y="2.8" width="10.4" height="10.4"/></svg>',
  y: '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linejoin="round"><path d="M8 2.4l6 10.4H2z"/></svg>',
};

function glyph(btn) {
  const k = S.input;
  if (k === 'keyboard') {
    const keys = { a: 'Enter', b: 'Esc', x: 'F', y: 'I', start: 'M', lb: 'Q', rb: 'E', back: '' };
    return `<kbd class="key">${keys[btn] ?? btn}</kbd>`;
  }
  if (k === 'playstation') {
    if (PS[btn]) return `<span class="glyph ps ps-${btn}">${PS[btn]}</span>`;
    return `<span class="glyph pill">${{ start: 'Options', lb: 'L1', rb: 'R1', back: 'Create' }[btn] || btn}</span>`;
  }
  if ('abxy'.includes(btn) && btn.length === 1) return `<span class="glyph xb-${btn}">${btn.toUpperCase()}</span>`;
  return `<span class="glyph pill">${{ start: '☰', lb: 'LB', rb: 'RB', back: '⧉' }[btn] || btn}</span>`;
}

function renderHints() {
  const top = layers[layers.length - 1];
  const ae = document.activeElement;
  const items = [];
  if (top) {
    if (top.hints) items.push(...top.hints());
    else {
      items.push(['a', ae?.matches?.('input') ? 'Digitar' : 'Selecionar']);
      items.push(['b', top.kind === 'menu' ? 'Fechar' : 'Voltar']);
    }
  } else if (ae?.classList?.contains('cover')) {
    const g = selectedGame();
    if (g) {
      items.push(['a', S.running?.id === g.id ? 'Voltar ao jogo' : 'Jogar']);
      items.push(['y', 'Associar']);
      items.push(['x', g.favorite ? 'Desfavoritar' : 'Favoritar']);
    }
    items.push(['start', 'Menu']);
  } else {
    items.push(['a', 'Selecionar']);
    if (S.games.length) items.push(['b', 'Voltar']);
    items.push(['start', 'Menu']);
  }
  $('#hints').innerHTML = items.map(([b, t]) => `<span class="hint">${glyph(b)}${esc(t)}</span>`).join('');
  $$('[data-glyph]').forEach(el => { el.innerHTML = glyph(el.dataset.glyph); });
}

/* ---------------- camadas ---------------- */

function openLayer(opts) {
  const el = document.createElement('div');
  el.className = `layer ${opts.className || ''}`;
  el.innerHTML = opts.html;
  $('#layers').append(el);
  const layer = { ...opts, el, prevFocus: document.activeElement };
  layers.push(layer);
  el.addEventListener('click', e => { if (e.target === el || e.target.classList.contains('sheet')) closeTop(); });
  opts.init?.(el, layer);
  focusFirst(el);
  renderHints();
  return layer;
}

function closeTop(silent) {
  const l = layers.pop();
  if (!l) return;
  l.onClose?.();
  l.el.remove();
  if (l.prevFocus?.isConnected && activeScope().contains(l.prevFocus)) focusEl(l.prevFocus, true);
  else focusSelected(true);
  renderHints();
  if (!silent) sfx('back');
}

function closeLayer(layer) {
  while (layers.length && layers.includes(layer)) closeTop(true);
}

/* menu */

function openMenu() {
  sfx('ok');
  openLayer({
    kind: 'menu', className: 'menu',
    html: `<div class="panel">
      <div class="menu-title">Menu</div>
      <button class="menu-item" data-nav data-act="add-files">Adicionar arquivos</button>
      <button class="menu-item" data-nav data-act="add-folder">Adicionar pasta de jogo</button>
      <button class="menu-item" data-nav data-act="open-lib">Abrir a pasta da biblioteca</button>
      <button class="menu-item" data-nav data-act="settings">Configurações</button>
      <hr>
      <button class="menu-item" data-nav data-act="hide">Esconder o Ludo<small>${S.settings.guideOpens ? 'volta pelo botão do controle' : ''}</small></button>
      <button class="menu-item" data-nav data-act="sleep">Suspender o PC</button>
      <button class="menu-item" data-nav data-act="restart">Reiniciar o PC</button>
      <button class="menu-item" data-nav data-act="shutdown">Desligar o PC</button>
      <button class="menu-item" data-nav data-act="quit">Fechar o Ludo</button>
    </div>`,
    init(el, layer) {
      el.addEventListener('click', async e => {
        const b = e.target.closest('[data-act]');
        if (!b) return;
        switch (b.dataset.act) {
          case 'add-files': closeLayer(layer); call('pickFiles').catch(() => {}); break;
          case 'add-folder': closeLayer(layer); act(call('pickGameFolder')).catch(() => {}); break;
          case 'open-lib': closeLayer(layer); call('openPath', { path: S.settings.libraryFolders?.[0] || S.defaultFolder }); break;
          case 'settings': closeLayer(layer); openSettings(); break;
          case 'hide': closeLayer(layer); call('hide'); break;
          case 'sleep': if (await confirmDialog('Suspender o PC?', 'Os jogos abertos ficam pausados até você voltar.', 'Suspender')) { closeLayer(layer); call('power', { action: 'sleep' }); } break;
          case 'restart': if (await confirmDialog('Reiniciar o PC?', 'Tudo o que estiver aberto será fechado.', 'Reiniciar')) call('power', { action: 'restart' }); break;
          case 'shutdown': if (await confirmDialog('Desligar o PC?', 'Tudo o que estiver aberto será fechado.', 'Desligar')) call('power', { action: 'shutdown' }); break;
          case 'quit': if (await confirmDialog('Fechar o Ludo?', 'O botão do controle deixa de abrir o Ludo até você iniciá-lo de novo.', 'Fechar o Ludo')) call('quit'); break;
        }
      });
    },
  });
}

/* diálogo de confirmação */

function confirmDialog(title, text, okLabel) {
  return new Promise(resolve => {
    let done = false;
    const finish = v => { if (done) return; done = true; closeLayer(layer); resolve(v); };
    const layer = openLayer({
      kind: 'dialog', className: 'dialog',
      html: `<div class="dialog-box" role="dialog" aria-modal="true">
        <h2>${esc(title)}</h2><p>${esc(text)}</p>
        <div class="actions">
          <button class="btn plain" data-nav data-v="0">Cancelar</button>
          <button class="btn primary" data-nav data-v="1" autofocus>${esc(okLabel)}</button>
        </div></div>`,
      init(el) { el.addEventListener('click', e => { const b = e.target.closest('[data-v]'); if (b) finish(b.dataset.v === '1'); }); },
      onClose() { if (!done) { done = true; resolve(false); } },
    });
  });
}

/* ---------------- configurações ---------------- */

/* combinação de botões que fecha o jogo (segurada) */
const COMBOS = ['back-start', 'lb-rb-back-start', 'guide', 'off'];
function comboLabel(c) {
  const ps = (S.input === 'playstation') || (S.input === 'keyboard' && S.pad === 'playstation');
  const n = ps ? { back: 'Create', start: 'Options', lb: 'L1', rb: 'R1', guide: 'PS' } : { back: 'View', start: 'Menu', lb: 'LB', rb: 'RB', guide: 'Xbox' };
  return {
    'back-start': `${n.back} + ${n.start}`,
    'lb-rb-back-start': `${n.lb} + ${n.rb} + ${n.back} + ${n.start}`,
    'guide': `o botão ${n.guide}`,
    'off': 'Desligado',
  }[c] || c;
}

const THEMES = [['noite', 'Noite'], ['fliperama', 'Fliperama'], ['oled', 'Preto total (OLED)'], ['giz', 'Giz (claro)']];
const ACCENTS = ['#f2a93b', '#ff5fa2', '#4fd1c5', '#7c8cff', '#8bd450', '#ff6b4a'];

function toggleRow(key, title, desc, pressed) {
  return `<button class="row" data-nav data-toggle="${key}" aria-pressed="${!!pressed}">
    <span class="txt"><b>${title}</b>${desc ? `<small>${desc}</small>` : ''}</span><span class="switch"></span></button>`;
}

function openSettings() {
  sfx('ok');
  const st = S.settings;
  openLayer({
    kind: 'settings', className: 'settings',
    html: `<div class="sheet"><div class="sheet-inner">
      <h2>Configurações</h2>
      <p class="lead">Tudo aqui vale na hora. Para ir além das opções, edite o CSS personalizado.</p>

      <h3>Aparência</h3>
      <div class="row" data-nav data-cycle tabindex="0" id="theme-row">
        <span class="txt"><b>Tema</b><small>Use esquerda e direita para trocar</small></span>
        <span class="cycle"><span class="arrow">‹</span><span id="theme-name"></span><span class="arrow">›</span></span>
      </div>
      <div id="toggles-look"></div>
      <div class="row" id="accent-row">
        <span class="txt"><b>Cor de destaque</b><small>Usada quando a cor adaptativa está desligada ou o jogo não tem capa</small></span>
        <span class="swatches">${ACCENTS.map(c => `<button class="swatch" data-nav data-accent="${c}" style="--sw:${c}" aria-label="Cor ${c}"></button>`).join('')}</span>
      </div>
      <div class="actions">
        <button class="btn plain" data-nav data-act="css">Editar CSS personalizado</button>
        <button class="btn plain" data-nav data-act="reload">Recarregar a interface</button>
      </div>

      <h3>Controle e sistema</h3>
      <div class="row" data-nav data-cycle tabindex="0" id="combo-row">
        <span class="txt"><b>Fechar o jogo pelo controle</b><small id="combo-desc"></small></span>
        <span class="cycle"><span class="arrow">‹</span><span id="combo-name"></span><span class="arrow">›</span></span>
      </div>
      <div id="toggles-system"></div>

      <h3>Capas</h3>
      <div class="inline">
        <label class="field"><span>Chave da API do SteamGridDB, para capas de jogos que não estão na Steam (emuladores, ports, indies)</span>
          <input class="input" id="sgdb-key" data-nav type="password" autocomplete="off" spellcheck="false" placeholder="Cole a chave aqui"></label>
        <button class="btn plain" data-nav data-act="save-key">Salvar chave</button>
      </div>
      <p class="note">É de graça: entre em steamgriddb.com, abra Preferences e depois API, e gere uma chave.</p>
      <div class="actions">
        <button class="btn plain" data-nav data-act="sgdb-site">Abrir o SteamGridDB</button>
        <button class="btn plain" data-nav data-act="missing-art">Buscar capas que faltam</button>
      </div>

      <h3>Pastas da biblioteca</h3>
      <p class="note">Tudo o que você colocar nessas pastas aparece no Ludo: executáveis, atalhos, ROMs ou a pasta inteira de um jogo. Uma imagem com o mesmo nome do arquivo (Zelda.exe e Zelda.png) vira a capa.</p>
      <div id="folders" style="margin-top:1rem"></div>
      <div class="actions"><button class="btn plain" data-nav data-act="add-lib-folder">Adicionar pasta</button></div>

      <h3>Associações de arquivos</h3>
      <p class="note">Diga qual programa abre cada tipo de arquivo. Exemplo: arquivos .z64 abrem no Project64 ou no RetroArch.</p>
      <div id="assocs" style="margin-top:1rem"></div>
      <div class="actions"><button class="btn plain" data-nav data-act="new-assoc">Nova associação</button></div>
    </div></div>`,
    init(el, layer) {
      $('#sgdb-key', el).value = st.steamGridDbKey || '';
      $('#sgdb-key', el).addEventListener('submit-field', () => saveKey());
      $('#theme-row', el).addEventListener('cycle', e => {
        const i = THEMES.findIndex(t => t[0] === (S.settings.theme || 'noite'));
        const next = THEMES[(i + e.detail + THEMES.length) % THEMES.length][0];
        S.settings.theme = next; applyTheme(); layer.refresh();
        call('saveSettings', { settings: { theme: next } });
      });
      $('#theme-row', el).addEventListener('click', () => $('#theme-row', el).dispatchEvent(new CustomEvent('cycle', { detail: 1 })));
      $('#combo-row', el).addEventListener('cycle', e => {
        const i = COMBOS.indexOf(S.settings.closeCombo || 'back-start');
        const next = COMBOS[(i + e.detail + COMBOS.length) % COMBOS.length];
        S.settings.closeCombo = next; layer.refresh(); renderTopbar();
        call('saveSettings', { settings: { closeCombo: next } });
      });
      $('#combo-row', el).addEventListener('click', () => $('#combo-row', el).dispatchEvent(new CustomEvent('cycle', { detail: 1 })));

      const saveKey = () => act(call('saveSettings', { settings: { steamGridDbKey: $('#sgdb-key', el).value } }), 'Chave salva.').catch(() => {});

      el.addEventListener('click', async e => {
        const t = e.target.closest('[data-toggle]');
        if (t) {
          const key = t.dataset.toggle;
          const on = t.getAttribute('aria-pressed') !== 'true';
          t.setAttribute('aria-pressed', on);
          if (key === 'startup') act(call('setStartup', { on }), on ? 'O Ludo vai iniciar com o Windows.' : 'O Ludo não inicia mais com o Windows.').catch(() => {});
          else if (key === 'gameBar') act(call('setGameBarGuide', { disabled: on })).catch(() => {});
          else { S.settings[key] = on; applyTheme(); heroKey = ''; renderHero(selectedGame()); call('saveSettings', { settings: { [key]: on } }); }
          return;
        }
        const sw = e.target.closest('[data-accent]');
        if (sw) { S.settings.accent = sw.dataset.accent; updateAccent(); layer.refresh(); call('saveSettings', { settings: { accent: sw.dataset.accent } }); return; }
        const b = e.target.closest('[data-act]');
        if (!b) return;
        switch (b.dataset.act) {
          case 'css': call('openCustomCss'); break;
          case 'reload': call('reload'); break;
          case 'save-key': saveKey(); break;
          case 'sgdb-site': call('openUrl', { url: 'https://www.steamgriddb.com/profile/preferences/api' }); break;
          case 'missing-art': act(call('fetchMissingArt'), 'Buscando capas…').catch(() => {}); break;
          case 'add-lib-folder': act(call('addLibraryFolder')).catch(() => {}); break;
          case 'open-folder': call('openPath', { path: b.dataset.path }); break;
          case 'remove-folder':
            if (await confirmDialog('Tirar esta pasta da biblioteca?', 'Os jogos dela somem do Ludo. Nenhum arquivo é apagado.', 'Tirar pasta'))
              act(call('removeLibraryFolder', { path: b.dataset.path })).catch(() => {});
            break;
          case 'new-assoc': openAssocEditor(null); break;
          case 'edit-assoc': openAssocEditor(S.settings.associations.find(a => a.id === b.dataset.id)); break;
          case 'remove-assoc': act(call('removeAssociation', { associationId: b.dataset.id }), 'Associação removida.').catch(() => {}); break;
        }
      });
      layer.refresh();
    },
    refresh() {
      const el = this.el, st = S.settings;
      const focusKey = keyOf(document.activeElement);
      $('#theme-name', el).textContent = (THEMES.find(t => t[0] === (st.theme || 'noite')) || THEMES[0])[1];
      const combo = st.closeCombo || 'back-start';
      $('#combo-name', el).textContent = combo === 'guide' ? 'Segurar ' + comboLabel(combo) : comboLabel(combo);
      $('#combo-desc', el).textContent = combo === 'off'
        ? 'Desligado. Para fechar um jogo, use o menu do Ludo.'
        : combo === 'guide'
          ? 'Segure o botão central por um segundo: o Ludo aparece e o jogo é fechado. Bom para ports sem opção de sair.'
          : 'Segure juntos por um segundo e meio, em qualquer jogo aberto pelo Ludo. Ele fecha o jogo e volta para cá.';
      $('#toggles-look', el).innerHTML =
        toggleRow('adaptiveColor', 'Cor adaptativa', 'A interface assume a cor da capa do jogo selecionado', st.adaptiveColor) +
        toggleRow('showLogos', 'Mostrar logotipos', 'No destaque, usa o logotipo do jogo no lugar do nome quando houver', st.showLogos) +
        toggleRow('sounds', 'Sons da interface', 'Cliques curtos ao navegar', st.sounds);
      $('#toggles-system', el).innerHTML =
        toggleRow('guideOpens', 'Abrir com o botão Xbox ou PS', 'Aperte o botão central do controle a qualquer momento para trazer o Ludo', st.guideOpens) +
        toggleRow('gameBar', 'Botão Xbox não abre a Game Bar', 'Sem isso, a Xbox Game Bar aparece junto com o Ludo', S.gameBarGuideDisabled) +
        toggleRow('startup', 'Iniciar com o Windows', 'O Ludo fica esperando em segundo plano, perto do relógio', S.startup) +
        toggleRow('hideOnLaunch', 'Esconder o Ludo ao abrir um jogo', '', st.hideOnLaunch) +
        toggleRow('fullscreen', 'Tela cheia', 'Também alterna com F11', st.fullscreen);
      $$('[data-accent]', el).forEach(s => s.setAttribute('aria-pressed', s.dataset.accent === st.accent));
      const folders = st.libraryFolders || [];
      $('#folders', el).innerHTML = folders.length ? folders.map(f => `
        <div class="list-item"><span class="txt"><b>${esc(f.split('\\').filter(Boolean).pop())}</b><small>${esc(f)}</small></span>
          <button class="btn plain" data-nav data-act="open-folder" data-path="${esc(f)}">Abrir</button>
          <button class="btn plain" data-nav data-act="remove-folder" data-path="${esc(f)}">Tirar</button></div>`).join('')
        : '<p class="note">Nenhuma pasta. Adicione uma para o Ludo acompanhar.</p>';
      const assocs = st.associations || [];
      $('#assocs', el).innerHTML = assocs.length ? assocs.map(a => `
        <div class="list-item"><span class="txt"><b>${esc(a.name)}</b>
          <small>${a.extensions.split(/[\s,;]+/).filter(Boolean).map(x => `<span class="chip">${esc(x.startsWith('.') ? x : '.' + x)}</span>`).join('')} abrem com ${esc(a.program.split('\\').pop())}</small></span>
          <button class="btn plain" data-nav data-act="edit-assoc" data-id="${a.id}">Editar</button>
          <button class="btn plain" data-nav data-act="remove-assoc" data-id="${a.id}">Remover</button></div>`).join('')
        : '<p class="note">Nenhuma associação. Arquivos sem associação abrem com o programa padrão do Windows.</p>';
      restoreFocus(el, focusKey);
    },
  });
}

/* chave estável para recolocar o foco depois de redesenhar */
function keyOf(el) {
  if (!el || !el.dataset) return null;
  for (const k of ['toggle', 'accent', 'act', 'id', 'path', 'cand', 'url', 'v']) if (el.dataset[k]) return `${k}=${el.dataset[k]}|${el.dataset.act || ''}|${el.dataset.path || el.dataset.id || ''}`;
  return el.id ? '#' + el.id : null;
}
function restoreFocus(scope, key) {
  if (!key || (document.activeElement && scope.contains(document.activeElement) && document.activeElement.isConnected)) return;
  const el = navigables(scope).find(x => keyOf(x) === key);
  if (el) focusEl(el, true);
}

function openAssocEditor(a) {
  const draft = { ...(a || { name: '', extensions: '', program: '', arguments: '"{file}"' }) };
  openLayer({
    kind: 'dialog', className: 'dialog',
    html: `<div class="dialog-box">
      <h2>${a ? 'Editar associação' : 'Nova associação'}</h2>
      <p>Qual programa abre quais arquivos.</p>
      <label class="field"><span>Nome (ex.: Nintendo 64)</span><input class="input" data-nav id="as-name" value="${esc(draft.name)}"></label>
      <label class="field"><span>Extensões, separadas por espaço (ex.: .z64 .n64 .v64)</span><input class="input" data-nav id="as-ext" value="${esc(draft.extensions)}"></label>
      <div class="field"><span>Programa</span>
        <div class="inline"><input class="input" data-nav id="as-prog" value="${esc(draft.program)}" placeholder="Nenhum escolhido"><button class="btn plain" data-nav data-act="pick">Escolher</button></div></div>
      <label class="field"><span>Argumentos ({file} é o caminho do jogo)</span><input class="input" data-nav id="as-args" value="${esc(draft.arguments)}"></label>
      <div class="actions"><button class="btn plain" data-nav data-act="cancel">Cancelar</button><button class="btn primary" data-nav data-act="save">Salvar</button></div>
    </div>`,
    init(el, layer) {
      el.addEventListener('click', async e => {
        const b = e.target.closest('[data-act]');
        if (!b) return;
        if (b.dataset.act === 'cancel') closeLayer(layer);
        if (b.dataset.act === 'pick') {
          const p = await call('pickProgram', { title: 'Programa que abre esses arquivos' });
          if (p) $('#as-prog', el).value = p;
        }
        if (b.dataset.act === 'save') {
          const association = { id: a?.id, name: $('#as-name', el).value, extensions: $('#as-ext', el).value, program: $('#as-prog', el).value, arguments: $('#as-args', el).value };
          try { await act(call('saveAssociation', { association }), 'Associação salva.'); closeLayer(layer); } catch { }
        }
      });
    },
  });
}

/* ---------------- associação de um jogo ---------------- */

function openAssoc(gameId) {
  const g0 = game(gameId);
  if (!g0) return;
  sfx('ok');
  let options = null;

  openLayer({
    kind: 'assoc', className: 'assoc',
    hints() {
      const ae = document.activeElement;
      const list = [['a', ae?.matches?.('input') ? 'Digitar' : ae?.classList?.contains('result') ? 'Associar a este jogo' : ae?.classList?.contains('thumb') ? 'Usar esta imagem' : 'Selecionar'], ['b', 'Voltar']];
      return list;
    },
    html: `<div class="sheet"><div class="sheet-inner">
      <h2>Associar</h2>
      <p class="lead">Confirme qual jogo é este arquivo. Ao escolher um resultado, o Ludo baixa capa, fundo e logotipo; depois você pode trocar cada um.</p>
      <div class="assoc-grid">
        <aside class="assoc-side">
          <div class="assoc-cover" id="as-cover"></div>
          <dl class="facts" id="as-facts"></dl>
        </aside>
        <div class="assoc-main">
          <div class="inline">
            <label class="field"><span>Nome exibido</span><input class="input" data-nav id="g-title" spellcheck="false"></label>
            <button class="btn plain" data-nav data-act="save-title">Salvar nome</button>
          </div>

          <h3>Qual jogo é este?</h3>
          <div class="inline">
            <label class="field"><span>Buscar por</span><input class="input" data-nav id="g-term" spellcheck="false"></label>
            <button class="btn plain" data-nav data-act="search" autofocus>Buscar</button>
          </div>
          <div class="results" id="results" data-nav-group="results"></div>

          <h3>Capa</h3>
          <div class="strip" id="strip-cover" data-nav-group="covers"></div>
          <h3>Fundo</h3>
          <div class="strip" id="strip-hero" data-nav-group="heroes"></div>
          <h3>Logotipo</h3>
          <div class="strip" id="strip-logo" data-nav-group="logos"></div>
          <div class="actions">
            <button class="btn plain" data-nav data-act="file-cover">Usar imagem do PC como capa</button>
            <button class="btn plain" data-nav data-act="file-hero">Usar imagem do PC como fundo</button>
            <button class="btn plain" data-nav data-act="clear-logo">Sem logotipo</button>
          </div>

          <h3>Como abrir</h3>
          <div class="row"><span class="txt"><b id="run-mode"></b><small id="run-detail"></small></span></div>
          <div class="actions">
            <button class="btn plain" data-nav data-act="pick-program">Escolher programa</button>
            <button class="btn plain" data-nav data-act="default-program">Usar o padrão</button>
          </div>
          <div class="inline" style="margin-top:1rem">
            <label class="field"><span>Argumentos extras ({file} é o caminho do jogo)</span><input class="input" data-nav id="g-args" spellcheck="false"></label>
            <button class="btn plain" data-nav data-act="save-args">Salvar</button>
          </div>

          <h3>Arquivo</h3>
          <div class="actions">
            <button class="btn plain" data-nav data-act="reidentify">Identificar de novo</button>
            <button class="btn plain" data-nav data-act="reveal">Mostrar no Explorador</button>
            <button class="btn plain" data-nav data-act="remove">Tirar da biblioteca</button>
          </div>
        </div>
      </div>
    </div></div>`,

    init(el, layer) {
      const g = game(gameId);
      $('#g-title', el).value = g.title;
      $('#g-term', el).value = g.searchTerm || g.title;
      $('#g-args', el).value = g.arguments || '';

      const saveTitle = () => act(call('updateGame', { gameId, data: { title: $('#g-title', el).value } }), 'Nome salvo.').catch(() => {});
      const saveArgs = () => act(call('updateGame', { gameId, data: { arguments: $('#g-args', el).value } }), 'Argumentos salvos.').catch(() => {});
      $('#g-title', el).addEventListener('submit-field', saveTitle);
      $('#g-term', el).addEventListener('submit-field', () => search());
      $('#g-args', el).addEventListener('submit-field', saveArgs);

      const results = $('#results', el);
      const search = async () => {
        const term = $('#g-term', el).value.trim();
        if (!term) return;
        results.innerHTML = '<p class="note">Buscando…</p>';
        try {
          const list = await call('searchArt', { term });
          if (!list.length) {
            results.innerHTML = `<p class="note">Nada encontrado para “${esc(term)}”. Tente outro nome${S.settings.steamGridDbKey ? '' : ', ou adicione uma chave do SteamGridDB em Configurações para buscar jogos fora da Steam'}.</p>`;
            return;
          }
          results.innerHTML = list.map((c, i) => `<button class="result" data-nav data-cand="${i}">${esc(c.name)}<small>${c.source === 'steam' ? 'Steam' : 'SteamGridDB'}${c.year ? ', ' + c.year : ''}</small></button>`).join('');
          results._list = list;
          if (document.activeElement?.dataset.act === 'search') focusEl($('.result', results));
        } catch (e) {
          results.innerHTML = `<p class="note">${esc(e.message)}</p>`;
        }
      };

      const loadOptions = async (source, sourceId) => {
        ['cover', 'hero', 'logo'].forEach(k => { $('#strip-' + k, el).innerHTML = '<p class="strip-empty">Carregando…</p>'; });
        try {
          options = await call('artOptions', { source, sourceId });
          fillStrip('cover', options.covers, 'cover-t');
          fillStrip('hero', options.heroes, 'hero-t');
          fillStrip('logo', options.logos, 'logo-t');
        } catch (e) { toast(e.message); }
      };

      const fillStrip = (kind, list, cls) => {
        const strip = $('#strip-' + kind, el);
        strip.innerHTML = list?.length
          ? list.map(o => `<button class="thumb ${cls}" data-nav data-kind="${kind}" data-url="${esc(o.url)}" title="${esc(o.source)}"><img src="${esc(o.thumb)}" alt="" loading="lazy" onerror="this.parentElement.remove()"></button>`).join('')
          : `<p class="strip-empty">Nenhuma opção encontrada.</p>`;
      };
      layer.loadOptions = loadOptions;

      el.addEventListener('click', async e => {
        const cand = e.target.closest('[data-cand]');
        if (cand) {
          const c = results._list[+cand.dataset.cand];
          toast(`Associando a ${c.name}…`);
          try {
            await call('applyCandidate', { gameId, source: c.source, sourceId: c.id, name: c.name });
            $('#g-title', el).value = c.name;
            toast('Pronto: capa, fundo e logotipo atualizados.');
          } catch (err) { toast(err.message); }
          loadOptions(c.source, c.id);
          return;
        }
        const th = e.target.closest('.thumb');
        if (th) { act(call('setArtUrl', { gameId, kind: th.dataset.kind, url: th.dataset.url }), 'Imagem aplicada.').catch(() => {}); return; }
        const b = e.target.closest('[data-act]');
        if (!b) return;
        switch (b.dataset.act) {
          case 'save-title': saveTitle(); break;
          case 'search': search(); break;
          case 'save-args': saveArgs(); break;
          case 'file-cover': act(call('setArtFile', { gameId, kind: 'cover' })).catch(() => {}); break;
          case 'file-hero': act(call('setArtFile', { gameId, kind: 'hero' })).catch(() => {}); break;
          case 'clear-logo': act(call('clearArt', { gameId, kind: 'logo' }), 'Logotipo removido.').catch(() => {}); break;
          case 'pick-program': {
            const p = await call('pickProgram', { title: 'Programa que abre este jogo' });
            if (p) act(call('updateGame', { gameId, data: { program: p } }), 'Programa definido.').catch(() => {});
            break;
          }
          case 'default-program': act(call('updateGame', { gameId, data: { program: '' } }), 'Voltou ao padrão.').catch(() => {}); break;
          case 'reidentify':
            toast('Identificando…');
            act(call('identify', { gameId }), 'Identificação refeita.').then(() => {
              const g2 = game(gameId);
              if (g2) { $('#g-title', el).value = g2.title; $('#g-term', el).value = g2.searchTerm || g2.title; }
            }).catch(() => {});
            break;
          case 'reveal': call('openGameFolder', { gameId }); break;
          case 'remove':
            if (await confirmDialog(`Tirar ${game(gameId)?.title || 'este jogo'} da biblioteca?`, 'O arquivo continua no seu PC; só sai do Ludo.', 'Tirar da biblioteca')) {
              await act(call('removeGame', { gameId }), 'Jogo removido da biblioteca.').catch(() => {});
              closeLayer(layer);
            }
            break;
        }
      });

      layer.refresh();
      search();
      if (g.sgdbId) loadOptions('sgdb', g.sgdbId);
      else if (g.steamAppId) loadOptions('steam', g.steamAppId);
      else ['cover', 'hero', 'logo'].forEach(k => { $('#strip-' + k, el).innerHTML = '<p class="strip-empty">Escolha um resultado acima para ver as opções.</p>'; });
    },

    refresh() {
      const el = this.el;
      const g = game(gameId);
      if (!g) { closeLayer(this); return; }
      $('#as-cover', el).innerHTML = g.cover ? `<img class="art" src="${artUrl(g.cover)}" alt="">` : genCover(g);
      const assoc = (S.settings.associations || []).find(a => a.extensions.split(/[\s,;]+/).some(x => '.' + x.replace(/^\.*/, '').toLowerCase() === ext(g.path)));
      $('#as-facts', el).innerHTML = `
        <div><dt>Arquivo</dt><dd>${esc(g.origin || g.path)}</dd></div>
        ${g.origin && g.origin !== g.path ? `<div><dt>Abre</dt><dd>${esc(g.path)}</dd></div>` : ''}
        <div><dt>Como foi identificado</dt><dd>${esc(g.detectedBy || (g.status ? 'Identificando…' : 'Ainda não identificado'))}</dd></div>
        ${g.romTitle ? `<div><dt>Nome no cabeçalho da ROM</dt><dd>${esc(g.romTitle)}</dd></div>` : ''}
        <div><dt>Tempo de jogo</dt><dd>${formatPlaytime(g.playSeconds)}</dd></div>`;
      $('#run-mode', el).textContent = g.program ? 'Programa escolhido para este jogo' : assoc ? `Associação: ${assoc.name}` : 'Padrão do Windows';
      $('#run-detail', el).textContent = g.program ? g.program : assoc ? assoc.program : 'Abre do mesmo jeito que um clique duplo no arquivo';
    },
  });
}

const ext = p => { const m = /\.[^.\\/]+$/.exec(p || ''); return m ? m[0].toLowerCase() : ''; };

/* ---------------- avisos, sons, arrastar e soltar ---------------- */

function toast(text) {
  if (!text) return;
  const t = document.createElement('div');
  t.className = 'toast';
  t.textContent = text;
  $('#toasts').append(t);
  while ($('#toasts').children.length > 3) $('#toasts').firstChild.remove();
  setTimeout(() => t.remove(), 3600);
}

let actx;
function sfx(kind) {
  if (!S.settings.sounds) return;
  try {
    actx ??= new AudioContext();
    const t = actx.currentTime;
    const [f1, f2, d] = { move: [640, 600, 0.025], ok: [720, 980, 0.06], back: [520, 380, 0.06] }[kind];
    const o = actx.createOscillator(), g = actx.createGain();
    o.type = 'triangle';
    o.frequency.setValueAtTime(f1, t);
    o.frequency.exponentialRampToValueAtTime(f2, t + d);
    g.gain.setValueAtTime(0.0001, t);
    g.gain.exponentialRampToValueAtTime(kind === 'move' ? 0.025 : 0.045, t + 0.006);
    g.gain.exponentialRampToValueAtTime(0.0001, t + d + 0.05);
    o.connect(g).connect(actx.destination);
    o.start(t);
    o.stop(t + d + 0.06);
  } catch { }
}

let dragDepth = 0;
addEventListener('dragenter', e => {
  if (![...(e.dataTransfer?.types || [])].includes('Files')) return;
  e.preventDefault();
  dragDepth++;
  document.body.classList.add('dropping');
});
addEventListener('dragover', e => e.preventDefault());
addEventListener('dragleave', () => { if (--dragDepth <= 0) { dragDepth = 0; document.body.classList.remove('dropping'); } });
addEventListener('drop', e => {
  e.preventDefault();
  dragDepth = 0;
  document.body.classList.remove('dropping');
  const files = e.dataTransfer?.files;
  if (files?.length && host?.postMessageWithAdditionalObjects) host.postMessageWithAdditionalObjects({ type: 'dropFiles' }, files);
});

function onShown() {
  // Chamado pelo botão do controle: volta sempre para a prateleira, no jogo selecionado.
  if (!layers.length) focusSelected(true);
  renderHints();
}

/* capa quebrada vira capa gerada */
document.addEventListener('error', e => {
  const img = e.target;
  if (img.tagName !== 'IMG' || !img.classList.contains('art')) return;
  const cover = img.closest('.cover');
  const g = cover ? game(cover.dataset.id) : null;
  if (g) img.parentElement.innerHTML = genCover(g);
}, true);

/* ---------------- início ---------------- */

if (host) call('ready');
else startDemo();

/* ---------------- modo demonstração (aberto fora do Ludo, só para ver o visual) ---------------- */

function startDemo() {
  const svgCover = (a, b, t) => 'data:image/svg+xml;utf8,' + encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 600 900"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="${a}"/><stop offset="1" stop-color="${b}"/></linearGradient></defs><rect width="600" height="900" fill="url(#g)"/><circle cx="430" cy="260" r="170" fill="rgba(255,255,255,.12)"/><text x="40" y="820" font-family="Bahnschrift" font-size="64" font-weight="700" fill="#fff">${t}</text></svg>`);
  const svgHero = (a, b) => 'data:image/svg+xml;utf8,' + encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 620"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="${b}"/><stop offset="1" stop-color="${a}"/></linearGradient></defs><rect width="1920" height="620" fill="url(#g)"/><circle cx="1500" cy="200" r="300" fill="rgba(255,255,255,.1)"/><circle cx="1200" cy="520" r="200" fill="rgba(0,0,0,.15)"/></svg>`);
  const now = Date.now();
  const mk = (title, a, b, extra = {}) => ({ id: title, title, cover: svgCover(a, b, ''), hero: svgHero(a, b), color: a, playSeconds: 0, added: new Date(now).toISOString(), path: 'C:\\Jogos\\' + title + '.exe', ...extra });
  onState({
    games: [
      mk('The Legend of Zelda: Ocarina of Time', '#3f8f5a', '#13361f', { playSeconds: 45000, lastPlayed: new Date(now - 864e5).toISOString(), favorite: true, detectedBy: 'Pelo nome do executável; associado a "The Legend of Zelda: Ocarina of Time" (SteamGridDB)' }),
      mk('Hollow Knight', '#5a7bb5', '#141c33', { playSeconds: 98000, lastPlayed: new Date(now - 3 * 864e5).toISOString() }),
      mk('Celeste', '#c0587e', '#2b1030', { playSeconds: 12000, lastPlayed: new Date(now - 9 * 864e5).toISOString() }),
      mk('Hades', '#c8492f', '#2a0c08', { lastPlayed: new Date(now - 20 * 864e5).toISOString(), playSeconds: 30000 }),
      { id: 'soh', title: 'Ship of Harkinian', color: '#7d5cc7', playSeconds: 0, added: new Date(now - 1000).toISOString(), path: 'C:\\Jogos\\soh.exe' },
      mk('Stardew Valley', '#5fa04e', '#1d3317'),
      mk('Super Mario 64', '#d0453a', '#2a1a5c'),
      mk('Metroid Fusion', '#d4892f', '#331a08'),
      mk('Outer Wilds', '#e0913a', '#101a3a'),
    ],
    settings: { theme: 'noite', adaptiveColor: true, accent: '#f2a93b', showLogos: true, sounds: false, guideOpens: true, closeCombo: 'back-start', hideOnLaunch: true, fullscreen: true, libraryFolders: ['C:\\Users\\voce\\Documents\\Ludo\\Biblioteca'], associations: [{ id: '1', name: 'Nintendo 64', extensions: '.z64 .n64 .v64', program: 'C:\\Emuladores\\Project64\\Project64.exe', arguments: '"{file}"' }] },
    running: null, pad: 'xbox', pads: 1, startup: true, gameBarGuideDisabled: false, defaultFolder: '',
  });
}

function demoCall(type) {
  if (type === 'searchArt') return Promise.resolve([{ source: 'sgdb', id: 1, name: 'The Legend of Zelda: Ocarina of Time', year: '1998' }, { source: 'sgdb', id: 2, name: 'The Legend of Zelda: Ocarina of Time 3D', year: '2011' }]);
  if (type === 'artOptions') return Promise.resolve({ covers: [], heroes: [], logos: [] });
  if (type === 'toggleFavorite') return Promise.resolve();
  return Promise.resolve(null);
}
