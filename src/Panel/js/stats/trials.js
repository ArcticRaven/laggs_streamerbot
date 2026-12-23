import { post } from '../api.js';
import { el } from '../dom.js';
import { date, figures, plural } from '../format.js';
import { actions, button, confirm, empty, section } from '../parts.js';
import { settings } from '../store.js';
import { goalBar, ranges } from './charts.js';
import { dateInput, dayEnd, dayStart, editor, exportButton, fold, labelled, lockedLine, metricSelect, select, streamLinks } from './shared.js';

const text = (value, maxLength) => el('input', { type: 'text', value: value ?? '', maxLength, autocomplete: 'off' });

const removing = (title, path, id) => button('Remove', async () => {
  if (await confirm({ title, button: 'Remove', danger: true })) await post(path, { id });
}, { kind: 'quiet' });

export function experiments(page, stats) {
  const list = el('div');
  const form = editor('Add an experiment', (old = {}) => {
    const name = text(old.name, 80), change = text(old.change, 200), note = text(old.note, 500);
    const metric = metricSelect(stats, old.metric ?? 'typicalViewers');
    const start = dateInput(old.startUtc ?? Date.now()), end = dateInput(old.endUtc);
    const types = [...new Set([...settings.value('general.streamTypes'), old.compareType])].filter(Boolean);
    const type = select([['', 'All streams'], ...types.map(t => [t, t])], old.compareType ?? '');
    return {
      fields: [
        labelled('Name', name), labelled('What you changed', change), labelled('Number to watch', metric), labelled('Starts on', start),
        labelled('Ends on', end, 'Leave it empty while it’s still going.'), labelled('Look at', type), labelled('Note', note)
      ],
      read: () => ({
        id: old.id, name: name.value, change: change.value.trim(), metric: metric.value, startUtc: dayStart(start.value), endUtc: dayEnd(end.value), compareType: type.value, note: note.value.trim()
      })
    };
  }, item => post('stats/experiments/save', item));

  return {
    node: el('div', {}, el('p', { class: 'help', text: 'Change one thing, pick one number, and see your streams before and after.' }), form.node, list, exportButton('experiments')),
    path: () => 'stats/experiments',
    show: all => list.replaceChildren(...all.length ? all.map(e => experiment(stats, e, form.open)) : [empty('No experiments yet.')])
  };
}

function experiment(stats, { experiment: about, label, unit, before, after, streamsBefore, streamsAfter, beforeIds, afterIds, locked, verdict, text }, edit) {
  const when = 'Since ' + date(about.startUtc) + (about.endUtc ? ' until ' + date(about.endUtc) : '');
  return section(about.name,
    el('p', { class: 'dim', text: [label, when, about.compareType && about.compareType + ' streams'].filter(Boolean).join('. ') + '.' }),
    about.change && el('p', { text: about.change }),
    about.note && el('p', { class: 'dim', text: about.note }),
    locked
      ? el('div', {}, lockedLine(locked), el('p', { class: 'help' }, figures(plural(streamsBefore, 'stream') + ' before the change, ' + streamsAfter + ' since.')))
      : el('div', {}, el('p', {}, el('strong', { text: verdict[0].toUpperCase() + verdict.slice(1) }), '. ', figures(text)),
        ranges([
          { name: 'Before', note: plural(before.count, 'stream'), spread: before },
          { name: 'Since', note: plural(after.count, 'stream'), spread: after }
        ], unit)),
    streamsBefore + streamsAfter > 0 && fold('Show streams', el('h3', { text: 'Before' }), streamLinks(stats, beforeIds), el('h3', { text: 'Since' }), streamLinks(stats, afterIds)),
    actions(button('Edit', () => edit(about)), removing('Remove ' + about.name + '?', 'stats/experiments/remove', about.id)));
}

const scopes = [['stream', 'In one stream'], ['month', 'Each month'], ['total', 'In total']];

export function goals(page, stats) {
  const unitOf = key => stats.lists.metrics.find(m => m.key === key).unit;
  const list = el('div');
  const form = editor('Add a goal', (old = {}) => {
    const metric = metricSelect(stats, old.metric ?? 'follows'), scope = select(scopes, old.scope ?? 'month');
    const target = el('input', { type: 'number', class: 'number', min: 0, step: 'any', value: old.target ? unitOf(old.metric) === 'percent' ? Math.round(old.target * 100) : old.target : '' });
    const unit = el('span', { class: 'dim' });
    const start = dateInput(old.startUtc ?? Date.now()), end = dateInput(old.endUtc);
    const aim = labelled('Target', target);
    target.after(unit);
    const name = () => { unit.textContent = { percent: '%', minutes: 'minutes', count: '' }[unitOf(metric.value)]; };
    metric.addEventListener('change', name);
    name();
    return {
      fields: [labelled('Number', metric), aim, labelled('Counted', scope), labelled('Counts from', start), labelled('Ends on', end, 'Leave it empty for a goal without an end.')],
      read: () => ({
        id: old.id, metric: metric.value, scope: scope.value, target: Number(target.value) / (unitOf(metric.value) === 'percent' ? 100 : 1), startUtc: dayStart(start.value), endUtc: dayEnd(end.value)
      })
    };
  }, item => post('stats/goals/save', item));

  return {
    node: el('div', {}, el('p', { class: 'help', text: 'Only you see these. The bot never mentions a goal in chat.' }), form.node, list, exportButton('goals')),
    path: () => 'stats/goals',
    show: all => list.replaceChildren(...all.length ? all.map(g => section(g.label,
      el('p', {}, g.reached && el('strong', { text: 'Reached. ' }), figures(g.text)), goalBar(g.share, g.reached),
      g.goal.endUtc && el('p', { class: 'help', text: 'Ends ' + date(g.goal.endUtc) }),
      actions(button('Edit', () => form.open(g.goal)), removing('Remove this goal?', 'stats/goals/remove', g.goal.id)))) : [empty('No goals yet.')])
  };
}
