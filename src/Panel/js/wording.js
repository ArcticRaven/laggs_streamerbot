// Wording: a list of variants with preview and placeholders, and the full editor for one of the bot's messages.
import { post } from './api.js';
import { el, icon, same, setText } from './dom.js';
import { live, messages } from './store.js';
import { button, field, switchControl } from './parts.js';

const twitchLength = 480;
const youTubeLength = 200;
const placeholder = /\{(\w+)\}/g;

export function fillSample(text) {
  return text.replace(placeholder, (whole, name) => messages.samples[name] ?? whole);
}

// Sample values in place, and anything the bot wouldn't fill in underlined.
function preview(text, known) {
  const parts = [];
  let from = 0;
  for (const found of text.matchAll(placeholder)) {
    parts.push(text.slice(from, found.index));
    parts.push(known.includes(found[1])
      ? messages.samples[found[1]] ?? found[0]
      : el('span', { class: 'unknown', title: 'This message can’t fill in ' + found[0], text: found[0] }));
    from = found.index + found[0].length;
  }
  return [...parts, text.slice(from)];
}

// Only she sees these, so they are never sent to chat and have no YouTube version.
const notChat = ['Pop-ups', 'Alerts'];

const startsCommand = text => text.startsWith('/') || text.startsWith('.');

// Texts to pick from at random. save(list) returns a promise and may refuse.
// Returns { node, show(list), current() }.
export function variants({ label, placeholders, max = twitchLength, save }) {
  let stored = [], active;
  const rows = el('div', { class: 'variants' });
  const error = el('p', { class: 'error', role: 'alert', hidden: true });
  const inserts = el('div', { class: 'inserts', role: 'group', 'aria-label': 'Insert a placeholder' },
    placeholders.map(name => el('button', {
      type: 'button', text: '{' + name + '}', title: messages.samples[name] ? 'For example ' + messages.samples[name] : null,
      on: { mousedown: e => e.preventDefault(), click: () => insert('{' + name + '}') }
    })));

  const areas = () => [...rows.querySelectorAll('textarea')];
  const read = () => areas().map(a => a.value.trim()).filter(Boolean);

  async function keep() {
    const list = read();
    if (list.some(startsCommand)) return fail('A message can’t start with / or a dot. Not saved.');
    fail('');
    if (same(list, stored)) return;
    // Set first, so the bot's answer doesn't redraw a box she is already typing in.
    const before = stored;
    stored = list;
    try { await save(list); }
    catch (e) { stored = before; fail(e.message + ' Not saved.'); }
  }

  function fail(text) {
    setText(error, text);
    error.hidden = !text;
  }

  function insert(text) {
    const area = active?.isConnected ? active : areas()[0] ?? add('');
    area.focus();
    area.setRangeText(text, area.selectionStart, area.selectionEnd, 'end');
    area.dispatchEvent(new Event('input'));
    // The browser reports no change for text a script puts in.
    keep();
  }

  function add(text) {
    const area = el('textarea', { rows: 1, value: text, maxLength: 1000, spellcheck: true, 'aria-label': label });
    const shown = el('p', { class: 'preview' });
    const length = el('span', { class: 'length' });
    const row = el('div', { class: 'variant' }, area,
      el('button', { type: 'button', class: 'plain', title: 'Remove', 'aria-label': 'Remove this wording', on: { click: () => { row.remove(); keep(); } } }, icon('close')),
      el('div', { class: 'under' }, shown, length));
    const redraw = () => {
      area.style.height = 'auto';
      area.style.height = area.scrollHeight + 2 + 'px';
      shown.replaceChildren(...(area.value.includes('{') ? preview(area.value, placeholders) : []));
      const count = fillSample(area.value).length;
      setText(length, count + ' / ' + max);
      length.classList.toggle('over', count > max);
      length.title = count > max ? 'The end will be cut off' : '';
    };
    area.addEventListener('input', redraw);
    area.addEventListener('focus', () => { active = area; });
    area.addEventListener('change', () => {
      if (!area.value.trim()) row.remove();
      keep();
    });
    area.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); area.blur(); } });
    rows.append(row);
    // The height can only be measured once the row is on the page.
    requestAnimationFrame(redraw);
    return area;
  }

  return {
    node: el('div', { class: 'wording' }, rows, error, el('div', { class: 'under-variants' },
      button('Add variant', () => add('').focus(), { kind: 'quiet' }), placeholders.length > 0 && inserts)),
    show(list) {
      const unchanged = same(list, stored);
      stored = list;
      if (unchanged && rows.contains(document.activeElement)) return;
      if (same(read(), list)) return;
      rows.replaceChildren();
      list.forEach(add);
    },
    current: () => (active?.isConnected ? active : areas()[0])?.value.trim() ?? ''
  };
}

// Her own wording stays in use. Saving it or resetting takes the mark away.
function newDefault(item) {
  const list = el('ul', { class: 'plain-list', hidden: true }, item.defaults.map(line => el('li', { text: line })));
  const view = button('View', () => { list.hidden = !list.hidden; }, { kind: 'quiet' });
  const text = 'The default wording has changed since you wrote yours.';
  return [el('div', { class: 'actions' }, el('span', { text }), view), list];
}

export function messageEditor(page, key) {
  const first = messages.items.get(key);
  const change = part => messages.set(key, { ...messages.items.get(key), ...part });
  const fresh = el('div');
  const main = variants({ label: first.name, placeholders: first.placeholders, save: list => change({ variants: list }) });
  const youTube = variants({ label: first.name + ' on YouTube', placeholders: first.placeholders, max: youTubeLength, save: list => change({ youTube: list }) });
  const separate = el('input', { type: 'checkbox' });
  const inChat = !notChat.includes(first.group);
  const note = el('p', { class: 'dim' });
  const said = el('p', { class: 'said', role: 'status' });
  const reset = button('Reset to default', () => messages.reset(key), { kind: 'quiet' });
  const test = button('Send test', async () => {
    const reply = await post('messages/test', { key, text: main.current() });
    said.replaceChildren(reply.sent ? 'Sent to chat: ' : reply.reason + ' ', el('q', { text: reply.text }));
  }, { kind: 'quiet' });

  separate.addEventListener('change', () => {
    youTube.node.hidden = !separate.checked;
    if (!separate.checked && messages.items.get(key).youTube.length) change({ youTube: [] });
  });

  page.keep(messages.watch(key, item => {
    main.show(item.variants);
    youTube.show(item.youTube);
    if (item.youTube.length) separate.checked = true;
    youTube.node.hidden = !separate.checked;
    reset.hidden = !item.changed;
    note.hidden = item.variants.length > 0;
    fresh.hidden = !item.defaultUpdated;
    fresh.replaceChildren(...(item.defaultUpdated ? newDefault(item) : []));
  }));
  page.keep(live.watch(now => setText(test, now.isLive || !inChat ? 'Preview' : 'Send test')));
  setText(note, 'No wording, so this stays silent.');

  return el('div', { class: 'message-editor' }, fresh, main.node, note,
    inChat && el('label', { class: 'choice' }, separate, el('span', { text: 'Different wording on YouTube' })), youTube.node,
    el('div', { class: 'actions' }, test, reset), said);
}

// One message as a row that opens: name, switch, dot, first line.
export function messageRow(page, key) {
  const item = messages.items.get(key);
  const more = el('div', { hidden: true });
  const updated = el('span', { class: 'mark', text: 'default updated' });
  const opener = el('button', { type: 'button', class: 'opener', 'aria-expanded': 'false' }, icon('open'), el('span', { text: item.name }), updated);
  const line = el('span', { class: 'line' });
  const toggle = field({ label: item.name + ' on', bare: true, control: switchControl(), save: on => messages.set(key, { ...messages.items.get(key), on }) });
  const node = el('div', { class: 'message', data: { target: key } },
    el('div', { class: 'message-head' }, opener, line, toggle.node), more);

  const open = () => {
    if (!more.firstChild) more.append(messageEditor(page, key));
    more.hidden = !more.hidden;
    opener.setAttribute('aria-expanded', String(!more.hidden));
    node.classList.toggle('opened', !more.hidden);
  };
  opener.addEventListener('click', open);
  page.keep(messages.watch(key, now => {
    toggle.show(now.on, now.changed);
    updated.hidden = !now.defaultUpdated;
    setText(line, now.variants[0] ?? 'No wording');
    node.classList.toggle('silent', !now.on || now.variants.length === 0);
    node.dataset.words = [now.name, now.group, ...now.variants].join(' ');
  }));
  return { node, open: () => { if (more.hidden) open(); } };
}
