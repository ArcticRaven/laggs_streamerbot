import { el } from '../dom.js';
import { date, figures, plural } from '../format.js';
import { empty, section } from '../parts.js';
import { ranges } from './charts.js';
import { elapsed, exportButton, fold, labelled, metricSelect, select, show, streamLinks } from './shared.js';

// Kept while the panel is open, so Back from a report returns to the same comparison.
const picked = { metric: 'typicalViewers', by: 'type' };

export function compare(page, stats) {
  const metric = metricSelect(stats, picked.metric), by = select(stats.lists.groupings.map(g => [g.key, g.label]), picked.by);
  metric.addEventListener('change', () => { picked.metric = metric.value; stats.load(); });
  by.addEventListener('change', () => { picked.by = by.value; stats.load(); });
  const body = el('div');
  return {
    node: el('div', {}, labelled('Number', metric), labelled('Grouped by', by), body, exportButton('compare', () => picked)),
    path: () => 'stats/compare?' + new URLSearchParams(picked),
    show: found => body.replaceChildren(...comparison(stats, found))
  };
}

function comparison(stats, { label, unit, streams, locked, groups, pairs }) {
  const ready = groups.filter(g => !g.locked), waiting = groups.filter(g => g.locked);
  const clear = pairs.filter(p => p.clear), close = pairs.filter(p => !p.clear);
  const verdicts = list => el('ul', { class: 'lines' }, list.map(p => el('li', {}, figures(p.text), ' ', el('strong', { text: p.verdict[0].toUpperCase() + p.verdict.slice(1) }), '.')));
  return [
    section(label,
      streams === 0 && empty('No streams to compare yet.'),
      streams > 0 && locked && el('p', { class: 'dim' }, 'Two groups need 5 streams each: ', figures(locked.text), '.'),
      ready.length > 0 && ranges(ready.map(g => ({ name: g.name, note: plural(g.streams, 'stream'), spread: g.spread, more: fold('Show streams', streamLinks(stats, g.streamIds)) })), unit)),
    waiting.length > 0 && section('Not enough streams yet', el('ul', { class: 'lines' }, waiting.map(g => el('li', {}, g.name + ': ', figures(g.locked.text))))),
    pairs.length > 0 && section('Side by side',
      clear.length > 0 ? verdicts(clear) : el('p', { class: 'dim', text: 'No clear differences.' }),
      close.length > 0 && fold('Too close to call', verdicts(close)))
  ].filter(Boolean);
}

export function moments() {
  const body = el('div');
  return {
    node: el('div', {}, el('h3', { text: 'Moments' }), el('p', { class: 'help', text: 'How viewers changed in the 10 minutes after each kind of moment.' }), body, exportButton('moments')),
    path: () => 'stats/moments',
    show(kinds) {
      const ready = kinds.filter(k => !k.locked), waiting = kinds.filter(k => k.locked);
      body.replaceChildren(...[
        kinds.length === 0 && empty('No moments yet. Title changes, raids, ads, breaks and scene changes show up here after a stream of 30 minutes or more.'),
        ready.length > 0 && section('Typical change', ranges(ready.map(k => ({
          name: k.label, note: plural(k.moments, 'time') + ' in ' + plural(k.streams, 'stream'), spread: k.change,
          more: el('div', {}, el('p', {}, figures(k.text)), fold('Show the latest', each(k.items)))
        })), 'count')),
        waiting.length > 0 && section('Not enough moments yet', el('ul', { class: 'lines' }, waiting.map(k => el('li', {}, k.label + ': ', figures(k.locked.text)))))
      ].filter(Boolean));
    }
  };
}

const each = items => el('ul', { class: 'plain-list' }, items.map(i => el('li', {},
  el('a', { href: '#stats/report-' + i.id, text: date(i.date + 'T12:00') + ' at ' + elapsed(i.minute) }), figures((i.change > 0 ? '+' : '') + show('count', i.change)))));
