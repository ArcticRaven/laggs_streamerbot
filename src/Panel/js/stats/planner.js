import { post } from '../api.js';
import { el } from '../dom.js';
import { figures, span, time } from '../format.js';
import { actions, button, fieldsOf, numberControl, section, selectControl, textControl } from '../parts.js';
import { listRows } from '../list-rows.js';
import { choiceName } from '../options.js';
import { settings } from '../store.js';
import { days, weekGrid } from './charts.js';
import { exportButton, fold, lockedLine, streamLinks } from './shared.js';

const halfHours = Array.from({ length: 48 }, (_, i) => i * 30);
const clockTime = minute => time(new Date(2000, 0, 1, 0, minute));

export default function (page, stats) {
  const suggestions = el('div');
  return {
    node: el('div', {}, el('div', { class: 'halves' }, week(page), section('Suggestions', suggestions)), exportButton('suggestions', undefined, 'Save the suggestions as a spreadsheet')),
    path: () => 'stats/planner',
    show: found => suggestions.replaceChildren(...suggested(stats, found.suggestions))
  };
}

function suggested(stats, { streams, locked, note, items }) {
  if (locked) return [
    el('p', { class: 'dim', text: 'Suggestions come from streams that already happened. They start once two groups have 8 streams each.' }),
    lockedLine(locked)
  ];
  if (note) return [el('p', { class: 'dim' }, figures(note))];
  return items.map(s => el('div', { class: 'suggestion' }, el('p', {}, figures(s.text)),
    fold('Show streams', el('h3', { text: s.group }), streamLinks(stats, s.streamIds), el('h3', { text: 'Other streams' }), streamLinks(stats, s.otherStreamIds)),
    actions(button('Don’t show this again', () => post('stats/suggestions/dismiss', { id: s.id }), { kind: 'quiet' }))));
}

function week(page) {
  const add = (day, startMinute) => list.add({ day, startMinute, lengthMinutes: 180, type: '', note: '' });
  const problem = el('p', { class: 'error', role: 'alert' });
  const grid = weekGrid({
    hourName: hour => settings.value('panel.clock24') ? hour + ':00' : (hour % 12 || 12) + (hour < 12 ? ' AM' : ' PM'),
    nameOf: s => [s.type || 'Any type', clockTime(s.startMinute), span(s.lengthMinutes)].join(', '),
    add: (day, minute) => add(day, minute).then(() => { problem.textContent = ''; }, e => { problem.textContent = e.message; }),
    open: id => { list.rows.open(id); list.rows.node.querySelector(`[data-target="${id}"]`).scrollIntoView({ block: 'center' }); }
  });
  const list = listRows(page, 'stats.plan', {
    label: 'Planned streams', none: 'Nothing planned. Click a time in the week to add a stream.',
    columns: [
      { name: 'When', cell: r => choiceName(r.day) + ', ' + clockTime(r.startMinute) },
      { name: 'Length', cell: r => span(r.lengthMinutes) },
      { name: 'Type', cell: r => r.type || el('span', { class: 'dim', text: 'any' }) },
      { name: 'Note', cell: r => r.note }
    ],
    sort: (a, b) => days.indexOf(a.day) - days.indexOf(b.day) || a.startMinute - b.startMinute,
    drawn: grid.show,
    editor(change, remove, stream) {
      const part = fieldsOf(change);
      const starts = [...new Set([...halfHours, stream.startMinute])].sort((a, b) => a - b);
      const types = [...new Set([...settings.value('general.streamTypes'), stream.type])].filter(Boolean);
      const parts = [
        part('Day', 'day', selectControl(days.map(d => [d, choiceName(d)]))),
        part('Starts at', 'startMinute', selectControl(starts.map(m => [String(m), clockTime(m)])), { read: Number, write: String }),
        part('Length', 'lengthMinutes', numberControl({ ...settings.limit('stats.plan.*.lengthMinutes'), unit: 'minutes' })),
        part('Stream type', 'type', selectControl([['', 'Any'], ...types.map(t => [t, t])])),
        part('Note', 'note', textControl({ max: 200 }))
      ];
      return { nodes: [...parts.map(p => p.node), actions(button('Remove from the plan', remove, { kind: 'danger' }))], show: s => parts.forEach(p => p.show(s)) };
    }
  });
  return section('Your week', el('p', { class: 'help', text: 'Only for you. Nothing is posted or scheduled from here.' }), grid.node, problem, list.rows.node,
    actions(button('Add a stream', () => add('monday', 18 * 60))));
}
