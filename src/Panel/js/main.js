import { get, listen, Locked, NoKey, onPosted, post, takeKey, unlock } from './api.js';
import { el, icon, setText } from './dom.js';
import { emit, Page } from './page.js';
import { moved, pages } from './pages.js';
import { button, keyed } from './parts.js';
import { searchBox } from './search.js';
import * as store from './store.js';

const retry = 1500;
const wait = time => new Promise(done => setTimeout(done, time));

const heading = el('h1', { tabIndex: -1 });
const place = el('main', {});
const menu = el('nav', { id: 'menu', tabIndex: -1, 'aria-label': 'Pages' });
const menuButton = el('button', { type: 'button', class: 'menu-button', 'aria-controls': 'menu', 'aria-expanded': 'false', on: { click: () => openMenu(!app.classList.contains('menu-open')) } }, icon('menu'), 'Menu');
const coverText = el('p', { text: 'Back in a moment' });
const cover = el('div', { class: 'cover', role: 'status', hidden: true }, coverText);
const app = el('div', { class: 'app' });
let page, opened;

// Only a narrow dock hides the menu.
function openMenu(on) {
  app.classList.toggle('menu-open', on);
  menuButton.setAttribute('aria-expanded', String(on));
  // The menu comes before its button, so Tab would skip it.
  if (on) menu.focus();
}

function buildShell() {
  const undo = button('Undo', stepBack, { name: 'undo', label: 'Undo the last change' });
  undo.hidden = true;
  store.undoCount.watch(count => { undo.hidden = count === 0; });

  const notices = el('div', { class: 'notices' });
  const showNotices = keyed(notices, n => n.id, () => {
    const node = el('p', { role: 'alert' });
    return { node, show: n => setText(node, n.text) };
  });
  store.notices.watch(all => showNotices(Object.entries(all).map(([id, text]) => ({ id, text }))));
  store.settings.watch('panel.hideNumbers', on => document.body.classList.toggle('hide-numbers', on));

  const number = el('span');
  store.version.watch(version => setText(number, 'Version ' + version));
  menu.append(searchBox(go), el('div', { class: 'links' },
    pages.map(p => el('a', { href: '#' + p.id, on: { click: () => openMenu(false) } }, icon(p.id), el('span', { text: p.name })))),
    el('p', { class: 'made' }, 'Stitched together for Laggieo', number));
  menuButton.addEventListener('keydown', e => { if (e.key === 'Escape') openMenu(false); });
  menu.addEventListener('keydown', e => { if (e.key === 'Escape' && !e.defaultPrevented && !e.target.value) { openMenu(false); menuButton.focus(); } });
  store.updates.watch(({ available }) => {
    const waiting = Boolean(available?.later && !available.skipped);
    menu.querySelector('[href="#settings"]').classList.toggle('waiting', waiting);
    menuButton.classList.toggle('waiting', waiting);
  });
  app.append(
    menu, el('div', { class: 'content' }, el('header', {}, menuButton, heading, undo), notices, place));
}

const stepBack = () => post('undo');

function go(id, target) {
  const address = '#' + id + (target ? '/' + encodeURIComponent(target) : '');
  if (location.hash === address) openPage();
  else location.hash = address;
}

async function openPage() {
  const [first, ...rest] = location.hash.slice(1).split('/');
  const [id, part] = moved[first] ?? [first];
  const target = rest.join('/') || part;
  const wanted = pages.find(p => p.id === id) ?? pages[0];
  page?.close();
  opened = wanted.id;
  openMenu(false);
  setText(heading, wanted.name);
  document.title = wanted.name;
  for (const link of menu.querySelectorAll('a')) {
    if (link.hash === '#' + opened) link.setAttribute('aria-current', 'page');
    else link.removeAttribute('aria-current');
  }

  const body = el('div', { class: 'page page-' + opened });
  const mine = page = new Page(body, target && decodeURIComponent(target));
  place.replaceChildren(body);
  try { await (await wanted.load()).default(mine); }
  catch (e) { if (!mine.closed) body.append(el('p', { class: 'error', text: e.message })); }
  if (mine.closed) return;
  const found = mine.target && [...body.querySelectorAll('[data-target]')].find(n => n.dataset.target === mine.target);
  if (!found) { place.scrollTop = 0; return; }
  for (let part = found.closest('details'); part; part = part.parentElement.closest('details')) part.open = true;
  found.scrollIntoView({ block: 'center' });
  // A drawer gets the focus on its own row. Anything else is outlined until she leaves it.
  if (found.matches('details')) return found.firstChild.focus({ preventScroll: true });
  found.querySelector('input:not([disabled]), select, textarea, button')?.focus({ preventScroll: true });
  found.classList.add('found');
  found.addEventListener('focusout', () => found.classList.remove('found'), { once: true });
}

const onEvent = {
  live: data => store.live.set(data),
  chat: data => store.chat.set(data),
  popups: data => store.popups.set(data),
  notices: data => store.notices.set(data),
  lights: data => store.lights.set(data),
  updates: data => store.updates.set(data),
  customCommands: data => store.customCommands.set(data),
  settings: () => once('settings', () => store.settings.load()),
  messages: () => once('messages', () => store.messages.load()),
  restarting: () => away()
};

// Several changes in a row need only one read.
const due = new Set();
function once(name, read) {
  if (due.has(name)) return;
  due.add(name);
  setTimeout(() => {
    due.delete(name);
    Promise.all([read(), store.readUndo()]).catch(() => {});
  }, 50);
}

function away() {
  cover.hidden = false;
  app.inert = true;
}

function back() {
  cover.hidden = true;
  setText(coverText, 'Back in a moment');
  app.inert = false;
}

const load = () => Promise.all([
  get('state').then(store.takeState), store.settings.load(), store.messages.load(), store.loadCommands(),
  get('updates').then(all => store.updates.set(all))
]);

// Stays connected for as long as the page is open. The first line of the stream means the bot is up.
async function follow() {
  let shown = store.version.value, tries = 0;
  for (;;) {
    try {
      await listen(async ({ name, data }) => {
        if (name !== 'hello') { onEvent[name]?.(data); emit(name, data); return; }
        tries = 0;
        const running = (await get('state')).version;
        if (running !== shown) { location.reload(); return; }
        if (cover.hidden) return;
        await load();
        back();
        openPage();
      });
    } catch (e) {
      if (e instanceof Locked) return;
      if (e instanceof NoKey) { showOnly('The panel’s key has changed. Close this and open the panel in OBS again.'); return; }
    }
    away();
    if (++tries === 40) setText(coverText, 'The bot has been away for a while. If Streamer.bot is open, close this panel in OBS and open it again.');
    await wait(retry);
  }
}

function showOnly(...content) {
  document.body.replaceChildren(el('div', { class: 'alone' }, ...content));
}

function askPassword() {
  const input = el('input', { type: 'password', id: 'password', autocomplete: 'current-password', required: true });
  const error = el('p', { class: 'error', role: 'alert' });
  const form = el('form', {}, el('label', { for: 'password', text: 'Panel password' }), input, el('button', { type: 'submit', class: 'main', text: 'Unlock' }), error);
  form.addEventListener('submit', async e => {
    e.preventDefault();
    setText(error, '');
    try {
      if (await unlock(input.value)) { location.reload(); return; }
      setText(error, 'That isn’t it.');
    } catch { setText(error, 'The bot isn’t answering right now.'); }
    input.select();
  });
  showOnly(form);
  input.focus();
}

async function start() {
  takeKey();
  addEventListener('locked', askPassword);
  try { await load(); }
  catch (e) {
    if (e instanceof Locked) return;
    if (e instanceof NoKey) { showOnly('Open the panel from OBS. This address needs the key that OBS has.'); return; }
    showOnly('Back in a moment');
    await wait(retry);
    location.reload();
    return;
  }
  // A game with a page of its own gets a place in the menu.
  for (const { page: id, name } of await get('games')) if (id) pages.push({ id, name, load: () => import('./pages/' + id + '.js') });
  document.body.replaceChildren(app, cover);
  buildShell();
  onPosted(() => { store.readUndo().catch(() => {}); });
  addEventListener('hashchange', openPage);
  openPage();
  follow();
}

start();
