import { el } from '../dom.js';
import { ago, figures, plural } from '../format.js';
import { section, table } from '../parts.js';
import { exportButton, lockedLine } from './shared.js';

function people(label, none) {
  return table({
    label, none, keyOf: p => p.key,
    columns: [
      { name: 'Name', cell: p => el('a', { href: '#people/' + encodeURIComponent(p.key), text: p.name }) },
      { name: 'Visits', cell: p => figures(p.text) },
      { name: 'Last seen', cell: p => ago(p.lastSeenUtc) }
    ]
  });
}

export default function () {
  const regulars = people('Regulars', 'No regulars yet.');
  const almost = people('Almost regulars', 'No one yet.');
  const missing = people('Missing lately', 'No one.');
  const rule = el('p', { class: 'help' }), waiting = el('div');
  return {
    node: el('div', {}, section('Regulars', rule, regulars.node),
      section('Almost regulars', el('p', { class: 'help', text: 'A few streams away from being a regular.' }), almost.node),
      section('Missing lately', el('p', { class: 'help', text: 'Frequent viewers who missed your last 5 streams.' }), waiting, missing.node),
      exportButton('community')),
    path: () => 'stats/community',
    show(all) {
      rule.replaceChildren(figures(`Viewers who came to ${all.regularStreams} streams or more. `), el('a', { href: '#people/general.regularStreams', text: 'Change' }));
      regulars.show(all.regulars);
      almost.show(all.almostRegulars);
      waiting.replaceChildren(...all.missingLocked ? [lockedLine(all.missingLocked)] : []);
      missing.node.hidden = Boolean(all.missingLocked);
      missing.show(all.missingLately);
    }
  };
}
