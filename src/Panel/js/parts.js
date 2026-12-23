// The pieces every page is built from. Each takes the page first when it has to stop watching something later.
import { el, icon, newId, same, setText } from './dom.js';
import { settings, lights } from './store.js';
import { choiceName, describe, roleNames } from './options.js';

// A control has node, read(), write(value) and onSave(run). check() returns a problem or nothing.
// keepsTyped ones leave a refused value in place so she can fix it; the others go back.

function typed(input, more) {
  let stored = input.value;
  input.addEventListener('keydown', e => {
    if (e.key !== 'Escape' || input.value === stored) return;
    e.stopPropagation();
    input.value = stored;
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  return {
    node: input,
    input,
    keepsTyped: true,
    read: () => input.value.trim(),
    write: value => { stored = String(value); if (input.value !== stored) input.value = stored; },
    onSave: run => input.addEventListener('change', run),
    ...more
  };
}

export const textControl = ({ max, placeholder, check } = {}) => {
  const input = el('input', { type: 'text', maxLength: max ?? 500, placeholder: placeholder ?? '', autocomplete: 'off', spellcheck: false });
  return typed(input, { wide: true, check: check && (() => check(input.value.trim())) });
};

export function numberControl({ min, max, unit } = {}) {
  const input = el('input', { type: 'number', step: 1, min, max, class: 'number' });
  return typed(input, {
    node: unit ? el('span', { class: 'with-unit' }, input, el('span', { class: 'dim', text: unit })) : input,
    read: () => Number(input.value),
    check() {
      const value = Number(input.value);
      if (input.value !== '' && Number.isInteger(value) && value >= min && value <= max) return null;
      return `Use a whole number from ${min} to ${max}.`;
    }
  });
}

export function switchControl() {
  const input = el('input', { type: 'checkbox', class: 'switch', role: 'switch' });
  return { node: input, input, read: () => input.checked, write: value => { input.checked = value; }, onSave: run => input.addEventListener('change', run) };
}

// choices: [[value, name], ...]
export function selectControl(choices) {
  const input = el('select');
  const offer = list => {
    const { value } = input;
    input.replaceChildren(...list.map(([value, name]) => el('option', { value, text: name })));
    input.value = value;
  };
  offer(choices);
  if (choices.length) input.value = choices[0][0];
  return { offer, node: input, input, read: () => input.value, write: value => { input.value = value; }, onSave: run => input.addEventListener('change', run) };
}

// Laggieo is always allowed, so she isn't in the list. Everyone makes the other boxes pointless.
export function roleControl(roles = ['everyone', 'sub', 'vip', 'regular', 'mod', 'editor']) {
  const boxes = roles.map(role => el('input', { type: 'checkbox', value: role }));
  const node = el('div', { class: 'choices', role: 'group' },
    boxes.map(box => el('label', { class: 'choice' }, box, el('span', { text: roleNames[box.value] }))));
  const settle = () => {
    const everyone = boxes[0].value === 'everyone' && boxes[0].checked;
    boxes.forEach((box, i) => { if (i > 0) box.disabled = everyone; });
  };
  return {
    node,
    wide: true,
    read: () => boxes.filter(b => b.checked && !b.disabled).map(b => b.value),
    write: value => { boxes.forEach(b => { b.checked = value.includes(b.value); }); settle(); },
    onSave: run => node.addEventListener('change', () => { settle(); run(); })
  };
}

// A box that looks something up while she types. find(text) returns a promise of [{ name, ... }].
// Picking saves the whole item. With free, a text that isn't in the list is saved as { name }.
export function lookupControl({ find, placeholder, free = false }) {
  let stored = '', save, picked, found = [], at = -1, waiting, asked = 0;
  const listId = newId();
  const list = el('ul', { id: listId, class: 'results', role: 'listbox', hidden: true });
  const input = el('input', { type: 'text', placeholder, autocomplete: 'off', spellcheck: false, role: 'combobox', 'aria-expanded': 'false', 'aria-controls': listId, 'aria-autocomplete': 'list' });
  const node = el('div', { class: 'lookup' }, input, list);

  const open = on => {
    list.hidden = !on;
    input.setAttribute('aria-expanded', String(on));
    if (!on) { at = -1; input.removeAttribute('aria-activedescendant'); }
  };
  const pick = item => {
    clearTimeout(waiting);
    asked++;
    open(false);
    input.value = item.name;
    picked = item;
    save();
  };
  const mark = index => {
    at = index;
    [...list.children].forEach((row, i) => row.setAttribute('aria-selected', String(i === at)));
    list.children[at].scrollIntoView({ block: 'nearest' });
    input.setAttribute('aria-activedescendant', list.children[at].id);
  };
  async function look() {
    const mine = ++asked;
    let items, problem;
    try { items = await find(input.value.trim()); }
    catch (e) { items = []; problem = e.message; }
    if (mine !== asked || document.activeElement !== input) return;
    found = items;
    at = -1;
    input.removeAttribute('aria-activedescendant');
    list.replaceChildren(...found.map(item => el('li', { role: 'option', id: newId(), text: item.name, on: { mousedown: e => { e.preventDefault(); pick(item); } } })));
    if (!found.length) list.append(el('li', { class: 'dim', text: problem ?? 'Nothing found' }));
    open(true);
  }

  input.addEventListener('input', () => {
    clearTimeout(waiting);
    asked++;
    if (input.value.trim()) waiting = setTimeout(look, 300);
    else open(false);
  });
  input.addEventListener('keydown', e => {
    if (e.key === 'Escape' && input.value !== stored) { e.stopPropagation(); input.value = stored; open(false); }
    if (e.key === 'Enter') {
      e.preventDefault();
      if (at >= 0) pick(found[at]);
      else if (free) input.blur();
    }
    if (list.hidden || !found.length) return;
    if (e.key === 'ArrowDown') { e.preventDefault(); mark((at + 1) % found.length); }
    if (e.key === 'ArrowUp') { e.preventDefault(); mark((at + found.length - 1 + (at < 0)) % found.length); }
  });
  input.addEventListener('blur', () => {
    clearTimeout(waiting);
    asked++;
    open(false);
    const typed = input.value.trim();
    if (typed === stored || picked?.name === typed) return;
    if (typed === '' || free) pick({ name: typed });
    else input.value = stored;
  });
  return {
    node, input, wide: true,
    read: () => picked ?? { name: stored },
    write: item => {
      const typing = document.activeElement === input && input.value.trim() !== stored && input.value !== picked?.name;
      stored = item.name;
      if (typing) return;
      picked = undefined;
      if (input.value !== stored) input.value = stored;
    },
    onSave: run => { save = run; }
  };
}

// A list of short texts. Enter or a comma adds what is typed.
export function tagControl({ placeholder = 'Add', prefix = '', max = 60, clean = text => text } = {}) {
  let tags = [], save;
  const input = el('input', { type: 'text', placeholder, autocomplete: 'off', spellcheck: false });
  const node = el('div', { class: 'tags', role: 'group' }, input);

  const put = next => { write(next); save(); };
  const add = () => {
    const fresh = input.value.split(',').map(t => clean(t.trim()).slice(0, max)).filter(t => t && !tags.includes(t));
    input.value = '';
    if (fresh.length) put([...tags, ...fresh]);
  };
  function write(value) {
    tags = [...value];
    node.querySelectorAll('.tag').forEach(tag => tag.remove());
    input.before(...tags.map(tag => el('span', { class: 'tag' }, prefix + tag,
      el('button', { type: 'button', 'aria-label': 'Remove ' + prefix + tag, on: { click: () => { put(tags.filter(t => t !== tag)); input.focus(); } } }, icon('close')))));
  }

  input.addEventListener('keydown', e => {
    if (e.key === 'Enter' || e.key === ',') { e.preventDefault(); add(); }
    else if (e.key === 'Backspace' && !input.value && tags.length) put(tags.slice(0, -1));
  });
  input.addEventListener('change', add);
  return { node, input, wide: true, read: () => tags, write, onSave: run => { save = run; } };
}

// A save returns this when she backed out, so no Saved tick shows.
export const cancelled = Symbol('cancelled');

// A control with its name, help, error, Saved tick, changed dot and reset.

// bare hides the name, for fields in a table or a row that already says it.
export function field({ label, help, control, save, reset, bare = false, wide = control.wide && !bare }) {
  const labelId = newId(), helpId = newId(), errorId = newId();
  const dot = el('span', { class: 'dot', title: 'Changed from the default', hidden: true }, el('span', { class: 'sr', text: 'changed' }));
  const saved = el('span', { class: 'saved', role: 'status' });
  const error = el('p', { class: 'error', id: errorId, hidden: true, role: 'alert' });
  const back = reset && el('button', { type: 'button', class: 'plain', title: 'Reset to default', 'aria-label': 'Reset ' + label + ' to default', hidden: true, on: { click: () => attempt(reset) } }, icon('reset'));
  const target = control.input ?? control.node;
  let stored, tick;

  if (control.input) control.input.id = control.input.id || newId();
  else control.node.setAttribute('aria-labelledby', labelId);
  if (help) target.setAttribute('aria-describedby', helpId);

  const node = el('div', { class: 'field' + (wide ? ' wide' : '') + (bare ? ' bare' : '') },
    el('div', { class: 'name' }, el('label', { id: labelId, text: label, for: control.input?.id }), dot, saved),
    el('div', { class: 'control' }, control.node, back),
    help && el('p', { class: 'help', id: helpId, text: help }),
    error);

  function fail(text) {
    error.hidden = !text;
    setText(error, text ?? '');
    if (text) setText(saved, '');
    target.setAttribute('aria-invalid', String(Boolean(text)));
    if (text) target.setAttribute('aria-errormessage', errorId);
    else target.removeAttribute('aria-errormessage');
  }

  async function attempt(run) {
    try {
      const result = await run();
      fail(null);
      if (result === cancelled) return;
      setText(saved, 'Saved');
      clearTimeout(tick);
      tick = setTimeout(() => setText(saved, ''), 2000);
    } catch (e) {
      if (!control.keepsTyped) control.write(stored);
      fail(control.keepsTyped ? e.message + ' Not saved.' : e.message);
    }
  }

  if (control.check) control.input.addEventListener('input', () => fail(control.check()));
  control.onSave(() => {
    const problem = control.check?.();
    if (problem) return fail(problem + ' Not saved.');
    const value = control.read();
    if (same(value, stored)) return fail(null);
    return attempt(() => save(value));
  });

  return {
    node,
    control,
    // Shows a value from the bot, unless she is in the middle of typing.
    show(value, changed = false) {
      const typing = control.keepsTyped && document.activeElement === control.input && !same(control.read(), stored);
      stored = value;
      if (!typing) control.write(value);
      dot.hidden = !changed;
      if (back) back.hidden = !changed;
    }
  };
}

// A field for one option. The right control follows from its value, limits and choices.
export function option(page, path, more = {}) {
  const about = { ...(path.startsWith('commands.') ? {} : describe(path)), ...more };
  const made = field({
    label: about.name,
    help: about.help,
    wide: about.wide,
    bare: about.bare,
    control: about.control ?? controlFor(path, about),
    save: value => settings.set(path, value),
    reset: () => settings.reset(path)
  });
  made.node.dataset.target = path;
  page.keep(settings.watch(path, value => made.show(value, settings.isChanged(path))));
  return made.node;
}

function controlFor(path, { unit, placeholder }) {
  const value = settings.value(path), limit = settings.limit(path), choices = settings.choices(path);
  if (typeof value === 'boolean') return switchControl();
  if (limit) return numberControl({ ...limit, unit });
  if (choices && Array.isArray(value)) return roleControl(choices.filter(c => c !== 'streamer'));
  if (choices) return selectControl(choices.map(c => [c, choiceName(c)]));
  if (Array.isArray(value)) return tagControl({ placeholder });
  return textControl({ placeholder });
}

// Fields that each change one key of a record.
export const fieldsOf = change => (label, key, control, { help, read = v => v, write = v => v } = {}) => {
  const made = field({ label, help, control, save: value => change({ [key]: read(value) }) });
  return { node: made.node, show: record => made.show(write(record[key])) };
};

// Dragging and arrow keys for rows that have a button.handle and their number in data-target. Nothing goes above first().
export function reorder(node, row, ids, save, first = () => 0) {
  let dragged = null;
  const rowOf = e => e.target.closest(row);
  const idOf = one => Number(one.dataset.target);
  const clear = () => node.querySelector('.drop')?.classList.remove('drop');
  // The new place is counted in the list without the moved one.
  async function move(id, to) {
    const now = ids();
    if (to < first() || to >= now.length || now[to] === id) return;
    const next = now.filter(i => i !== id);
    next.splice(to, 0, id);
    await save(next);
  }
  node.addEventListener('mousedown', e => { if (e.target.closest('button.handle')) rowOf(e).draggable = true; });
  node.addEventListener('mouseup', e => { const one = rowOf(e); if (one) one.draggable = false; });
  node.addEventListener('dragstart', e => { dragged = idOf(rowOf(e)); e.dataTransfer.effectAllowed = 'move'; });
  node.addEventListener('dragover', e => {
    const one = rowOf(e);
    clear();
    if (dragged === null || !one || idOf(one) === dragged || !one.querySelector('button.handle')) return;
    e.preventDefault();
    one.classList.add('drop');
  });
  node.addEventListener('dragleave', e => { if (!node.contains(e.relatedTarget)) clear(); });
  node.addEventListener('drop', e => {
    e.preventDefault();
    move(dragged, ids().indexOf(idOf(rowOf(e))));
  });
  node.addEventListener('dragend', e => { rowOf(e).draggable = false; dragged = null; clear(); });
  node.addEventListener('keydown', async e => {
    if (!e.target.closest('button.handle') || e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return;
    e.preventDefault();
    const id = idOf(rowOf(e));
    await move(id, ids().indexOf(id) + (e.key === 'ArrowUp' ? -1 : 1));
    node.querySelector('[data-target="' + id + '"] button.handle').focus();
  });
}

export const section = (title, ...children) => el('section', {}, el('h2', { text: title }), ...children);

// A row that stays closed until she wants it. A search result inside opens it. about is the first line inside.
export const drawer = (title, about, ...children) => el('details', { class: 'drawer' },
  el('summary', {}, el('h2', { text: title }), icon('open')), el('div', { class: 'inside' }, about && el('p', { class: 'help', text: about }), ...children));

// Gives a node the name that links and search results go to.
export const anchor = (target, node) => { node.dataset.target = target; return node; };

// A drawer that is only built the first time it opens. build() returns its nodes.
export function lazyDrawer(title, build) {
  const node = drawer(title, null);
  node.addEventListener('toggle', () => { if (node.open) node.lastChild.append(...build()); }, { once: true });
  return node;
}

// Drawers that share one card, with a small name above.
export const group = (name, ...rows) => el('div', { class: 'group' }, name && el('p', { class: 'group-name', text: name }), el('div', { class: 'rows' }, ...rows));

// { kind: 'main' | 'quiet' | 'danger' }. The button waits for run, and a refusal is shown beside it.
export function button(text, run, { kind = '', label, name } = {}) {
  let problem, busy = false;
  const node = el('button', { type: 'button', class: kind, 'aria-label': label, title: name ? label : null }, name ? icon(name) : null, text);
  node.addEventListener('click', async () => {
    if (busy) return;
    busy = true;
    problem?.remove();
    try { await run(); }
    catch (e) {
      problem = el('p', { class: 'error', role: 'alert', text: e.message });
      (node.closest('.actions, .add-row, .category-row') ?? node).after(problem);
    }
    busy = false;
  });
  return node;
}

export const actions = (...buttons) => el('div', { class: 'actions' }, ...buttons);

// A button for something the bot saves as a file. run() returns where it went, or nothing when she changed her mind.
export function saveButton(text, run) {
  const saved = el('p', { class: 'help', role: 'status' });
  return el('div', { class: 'export' }, actions(button(text, async () => {
    setText(saved, '');
    const made = await run();
    if (made) setText(saved, 'Saved ' + made.files.join(', ') + ' in ' + made.folder);
  }, { kind: 'quiet' })), saved);
}

export const empty = (text, ...more) => el('div', { class: 'empty' }, el('p', { text }), ...more);

// Shows children only while a connection is there, otherwise one line saying what to connect.
export function needs(page, light, text, ...children) {
  const note = el('p', { class: 'dim', text });
  const inside = el('div', {}, ...children);
  page.keep(lights.watch(all => {
    note.hidden = all[light].state === 'good';
    inside.hidden = !note.hidden;
  }));
  return el('div', {}, note, inside);
}

// Keeps one node per item and touches only the ones that changed.
// make(item) returns { node, show(item) }. Returns the function that shows a new list.
export function keyed(parent, keyOf, make) {
  const rows = new Map();
  return items => {
    const keys = new Set(items.map(keyOf));
    for (const [key, row] of rows) if (!keys.has(key)) { row.node.remove(); rows.delete(key); }
    let place = parent.firstChild;
    for (const item of items) {
      const key = keyOf(item);
      let row = rows.get(key);
      if (!row) rows.set(key, row = make(item));
      if (!same(row.item, item)) { row.item = item; row.show?.(item); }
      if (row.node === place) place = place.nextSibling;
      else parent.insertBefore(row.node, place);
    }
  };
}

// columns: [{ name, cell(row) returns text or a node, of(row) is what the cell depends on, number: true }].
// Becomes stacked cards when narrow.
// details(row) makes rows open; it is called the first time one does. Returns { node, show(rows), open(key) }.
// plain rows are one line each, with no column names to read.
export function table({ label, columns, keyOf, details, none = 'Nothing here yet.', plain = false }) {
  const body = el('tbody', { role: 'rowgroup' });
  const node = el('table', { role: 'table', 'aria-label': label },
    el('thead', { role: 'rowgroup' }, el('tr', { role: 'row' },
      columns.map(c => el('th', { scope: 'col', role: 'columnheader', text: c.name, class: c.number ? 'right' : '' })))), body);
  const nothing = empty(none);
  const toggles = new Map();

  function rowOf(row) {
    const cells = columns.map(c => el('td', { role: 'cell', 'data-name': c.name, class: c.number ? 'right' : '' }));
    const tr = el('tr', { role: 'row', data: { target: keyOf(row) } }, cells);
    const shown = [];
    let button, more;
    const flip = () => {
      const open = button.getAttribute('aria-expanded') !== 'true';
      if (!more) {
        more = el('tr', { class: 'more', role: 'row' }, el('td', { colSpan: columns.length, role: 'cell' }, details(row)));
        tr.after(more);
      }
      more.hidden = !open;
      tr.classList.toggle('opened', open);
      button.setAttribute('aria-expanded', String(open));
    };
    if (details) {
      button = el('button', { type: 'button', class: 'opener', 'aria-expanded': 'false', on: { click: flip } });
      toggles.set(keyOf(row), () => { if (button.getAttribute('aria-expanded') !== 'true') flip(); });
    }
    return {
      node: tr,
      get below() { return more; },
      show(row) {
        columns.forEach((column, i) => {
          const needed = column.of ? column.of(row) : row;
          if (i in shown && same(shown[i], needed)) return;
          shown[i] = needed;
          const cell = cells[i], focused = cell.contains(document.activeElement), inside = column.cell(row);
          if (i > 0 || !button) cell.replaceChildren(inside);
          else { button.replaceChildren(icon('open'), inside); cell.replaceChildren(button); }
          if (focused) cell.querySelector('input, button, select')?.focus();
        });
      }
    };
  }

  const rows = new Map();
  return {
    node: el('div', { class: plain ? 'table plain-table' : 'table' }, node, nothing),
    show(list) {
      const keys = new Set(list.map(keyOf));
      for (const [key, made] of rows) if (!keys.has(key)) { made.below?.remove(); made.node.remove(); rows.delete(key); toggles.delete(key); }
      let place = body.firstChild;
      for (const row of list) {
        const key = keyOf(row);
        let made = rows.get(key);
        if (!made) rows.set(key, made = rowOf(row));
        if (!same(made.row, row)) { made.row = row; made.show(row); }
        if (made.node !== place) {
          body.insertBefore(made.node, place);
          if (made.below) made.node.after(made.below);
        }
        place = (made.below ?? made.node).nextSibling;
      }
      node.hidden = list.length === 0;
      nothing.hidden = list.length > 0;
    },
    open(key) { toggles.get(key)?.(); }
  };
}

// Hides the rows of a page that don't contain every word typed. rows() returns their nodes.
export function filterBox(label, rows) {
  const input = el('input', { type: 'search', placeholder: label, 'aria-label': label, class: 'filter' });
  input.addEventListener('input', () => {
    const words = input.value.toLowerCase().split(/\s+/).filter(Boolean);
    for (const row of rows()) {
      const text = (row.dataset.words ?? row.textContent).toLowerCase();
      row.classList.toggle('filtered', !words.every(w => text.includes(w)));
    }
    for (const part of new Set(rows().map(r => r.closest('.drawer, section')))) {
      part.hidden = words.length > 0 && !part.querySelector('tbody > tr:not(.more, .filtered), .message:not(.filtered)');
      if (part.classList.contains('drawer')) part.open = words.length > 0;
    }
  });
  return input;
}

// Asks before something that can't be taken back. With type, she has to write that word first.
export function confirm({ title, text, button: yes, danger = false, type, more }) {
  return new Promise(done => {
    const go = el('button', { type: 'submit', class: danger ? 'danger' : 'main', text: yes, disabled: Boolean(type) });
    const word = type && el('input', { type: 'text', autocomplete: 'off', spellcheck: false, id: newId() });
    word?.addEventListener('input', () => { go.disabled = word.value.trim().toLowerCase() !== type.toLowerCase(); });
    const titleId = newId();
    let answer = false;
    const dialog = el('dialog', { 'aria-labelledby': titleId },
      el('form', { method: 'dialog', on: { submit: () => { answer = true; } } },
        el('h2', { id: titleId, text: title }),
        text && el('p', { text }),
        more,
        type && el('label', { for: word.id, text: 'Type ' + type + ' to confirm' }), word,
        actions(go, el('button', { type: 'button', text: 'Cancel', on: { click: () => dialog.close() } }))));
    dialog.addEventListener('close', () => { dialog.remove(); done(answer); });
    document.body.append(dialog);
    dialog.showModal();
  });
}
