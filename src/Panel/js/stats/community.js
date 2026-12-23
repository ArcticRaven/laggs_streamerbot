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
  const almost = people('Almost regulars', 'Nobody is close right now.');
  const missing = people('Missing lately', 'Nobody is missing.');
  const rule = el('p', { class: 'help' }), waiting = el('div');
  return {
    node: el('div', {}, section('Regulars', rule, regulars.node),
      section('Almost regulars', el('p', { class: 'help', text: 'A few streams short, and here in the last 30 days.' }), almost.node),
      section('Missing lately', el('p', { class: 'help', text: 'People who came often and missed your last 5 streams.' }), waiting, missing.node),
      exportButton('community')),
    path: () => 'stats/community',
    show(all) {
      rule.replaceChildren(figures(`People who came to ${all.regularStreams} streams or more. Counted over ${plural(all.streams, 'stream')} so far. `), el('a', { href: '#people/general.regularStreams', text: 'Change the rule' }));
      regulars.show(all.regulars);
      almost.show(all.almostRegulars);
      waiting.replaceChildren(...all.missingLocked ? [lockedLine(all.missingLocked)] : []);
      missing.node.hidden = Boolean(all.missingLocked);
      missing.show(all.missingLately);
    }
  };
}
