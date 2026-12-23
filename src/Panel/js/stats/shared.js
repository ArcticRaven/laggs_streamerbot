import { post } from '../api.js';
import { el, newId } from '../dom.js';
import { count, date, figures, plural } from '../format.js';
import { actions, button, saveButton } from '../parts.js';

export const lockedLine = locked => el('p', { class: 'dim' }, figures(locked.text[0].toUpperCase() + locked.text.slice(1)));
export const elapsed = minute => Math.floor(minute / 60) + ':' + String(minute % 60).padStart(2, '0');

// The same rounding the bot uses in its sentences.
export function show(unit, value) {
  if (unit === 'percent') return Math.round(value * 100) + '%';
  if (unit === 'minutes') return plural(Math.round(value), 'minute');
  if (Math.abs(value) < 1) return count(Number(value.toFixed(2)));
  return count(Math.abs(value) < 10 ? Number(value.toFixed(1)) : Math.round(value));
}

export const fold = (title, ...inside) => el('details', {}, el('summary', { text: title }), ...inside);

// Links to the report of each stream. label splits them when there are two groups.
export const streamLinks = (stats, ids) => el('ul', { class: 'names' }, ids.map(id =>
  el('li', { class: 'tag' }, el('a', { href: '#stats/report-' + id, text: stats.streams.has(id) ? date(stats.streams.get(id).startUtc) : 'Stream ' + id }))));

export const exportButton = (table, choices = () => ({}), text = 'Save as a spreadsheet') =>
  saveButton(text, () => post('stats/export', { table, ...choices() }));

export const metricSelect = (stats, value) => select(stats.lists.metrics.map(m => [m.key, m.label]), value);

export function select(choices, value) {
  const node = el('select', {}, choices.map(([value, text]) => el('option', { value, text })));
  if (value !== undefined) node.value = value;
  return node;
}

export function labelled(label, input, help) {
  input.id = newId();
  const wide = input.matches('[type="text"]') || input.length > 10;
  return el('div', { class: 'field' + (wide ? ' wide' : '') }, el('div', { class: 'name' }, el('label', { for: input.id, text: label })), el('div', { class: 'control' }, input), help && el('p', { class: 'help', text: help }));
}

// A form that stays closed until it is needed. fill(item) returns { fields, read } for a new or an existing item.
export function editor(addText, fill, save) {
  const node = el('form', { class: 'editor', hidden: true });
  const add = button(addText, () => open());
  let read;
  const close = () => { node.hidden = true; add.hidden = false; };
  const keep = button('Save', async () => { await save(read()); close(); }, { kind: 'main' });
  node.addEventListener('submit', e => { e.preventDefault(); keep.click(); });
  function open(item) {
    const made = fill(item);
    read = made.read;
    node.replaceChildren(...made.fields, actions(keep, button('Cancel', close)));
    node.hidden = false;
    add.hidden = true;
    node.querySelector('input, select').focus();
  }
  return { node: el('div', {}, actions(add), node), open };
}

export const dateInput = when => {
  const day = when && new Date(when), two = n => String(n).padStart(2, '0');
  return el('input', { type: 'date', value: day ? day.getFullYear() + '-' + two(day.getMonth() + 1) + '-' + two(day.getDate()) : '' });
};
export const dayStart = text => text ? new Date(text + 'T00:00').toISOString() : undefined;
export const dayEnd = text => text ? new Date(text + 'T23:59:59').toISOString() : null;
