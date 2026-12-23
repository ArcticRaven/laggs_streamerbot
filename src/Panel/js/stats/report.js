import { post } from '../api.js';
import { el } from '../dom.js';
import { dateTime, figures, span } from '../format.js';
import { drawer, empty, field, group, section, switchControl, table, textControl } from '../parts.js';
import { live } from '../store.js';
import { viewerChart } from './charts.js';
import { elapsed, exportButton, fold, select, show } from './shared.js';

const groups = {
  'Viewers': ['typicalViewers', 'peakViewers', 'knownViewers', 'firstTimeViewers', 'returningViewers'],
  'Staying and coming back': ['minutesInChat', 'stay5', 'stay15', 'stay30', 'stay60', 'cameBack', 'newViewerReturn'],
  'Chat': ['chatters', 'messagesPerMinute', 'chatShare'],
  'Follows and support': ['follows', 'followerChange', 'followsPerNewViewer', 'followersReturn', 'subs', 'resubs', 'giftSubs', 'bits'],
  'Raids and ads': ['raidArrivals', 'raidStay', 'raidReturn', 'adDip']
};
const tags = { above: 'Above your usual', within: 'Within your usual', below: 'Below your usual' };

export default function (page, stats) {
  let id = stats.streamId, report;
  const picker = select([]);
  picker.setAttribute('aria-label', 'Which stream');
  picker.addEventListener('change', () => { id = picker.value; stats.load(); });
  const body = el('div');
  const none = empty('No streams yet. The first report shows up while you’re live.');

  const note = field({ label: 'Note to yourself', control: textControl({ placeholder: 'Only you see this' }), save: text => post('stats/stream', { id: report.id, note: text }) });
  const exclude = field({
    label: 'Leave this stream out', help: 'It stays here but isn’t used in comparisons or return rates.', control: switchControl(),
    save: on => post('stats/stream', { id: report.id, exclude: on })
  });
  const about = drawer('About this stream', null, note.node, exclude.node, exportButton('report', () => ({ id: report.id })));
  const more = group(null);

  return {
    node: el('div', {}, picker, none, body, more),
    path: () => 'stats/report' + (id ? '?id=' + id : ''),
    show(next) {
      report = next;
      const choices = [...stats.streams.values()].map(s => [String(s.id), [dateTime(s.startUtc), s.type || s.category].filter(Boolean).join(', ')]);
      if (live.value.isLive) choices.unshift([String(live.value.streamId), 'Live now']);
      picker.replaceChildren(...choices.map(([value, text]) => el('option', { value, text })));
      picker.hidden = more.hidden = body.hidden = !report;
      none.hidden = Boolean(report);
      if (!report) return;
      picker.value = String(report.id);
      note.show(report.note);
      exclude.show(report.exclude);
      // A new reading while she is live leaves open what she had open.
      const open = [...more.querySelectorAll('.drawer[open] > summary')].map(s => s.textContent);
      const [top, ...drawers] = draw(report);
      body.replaceChildren(top);
      more.lastChild.replaceChildren(...drawers, about);
      for (const part of drawers) part.open = open.includes(part.firstChild.textContent);
    }
  };
}

// The card every report starts with, then a drawer for each group of numbers.
function draw(report) {
  const where = [report.type, report.category].filter(Boolean).join(', ');
  const facts = headlines(report), raids = raidPart(report), ads = adPart(report);
  if ((raids || ads) && !facts.has('Raids and ads')) facts.set('Raids and ads', null);
  return [
    section(report.title || 'No title',
      el('p', { class: 'dim' }, dateTime(report.startUtc) + (where ? ', ' + where : '') + ', ', figures(span(report.lengthMinutes))),
      remarks(report).map(text => el('p', { class: 'help', text })),
      report.viewers.some(v => v !== null) ? viewerPart(report) : empty('No viewer counts were recorded for this stream.'),
      facts.get('Viewers')),
    ...[...facts].filter(([name]) => name !== 'Viewers').map(([name, list]) => drawer(name, null, list, name === 'Raids and ads' && [raids, ads]))
  ];
}

function remarks({ running, complete, exclude, comparable, raidAdjusted }) {
  return [
    running && 'You’re live. These are the numbers saved so far.',
    !running && !complete && 'The bot missed part of this stream, so it isn’t used in comparisons.',
    !running && complete && !exclude && !comparable && 'Streams under 30 minutes aren’t used in comparisons.',
    raidAdjusted && 'A raid raised the numbers a lot, so viewer numbers use only the time before it.'
  ].filter(Boolean);
}

function viewerPart(report) {
  const minutes = fold('Every minute as a table');
  minutes.addEventListener('toggle', () => minutes.append(el('div', { class: 'scroller' }, minuteTable(report.viewers))), { once: true });
  return el('div', {},
    viewerChart(report),
    report.dips.length > 0 && el('div', {}, el('h3', { text: 'Dips' }), el('ul', { class: 'lines' }, report.dips.map(d => el('li', {}, figures(d.text))))),
    report.markers.length > 0 && fold('What happened', el('ul', { class: 'lines' }, report.markers.map(m => el('li', {}, el('span', { class: 'dim', text: elapsed(m.minute) }), ' ', figures(m.text))))),
    minutes);
}

function minuteTable(viewers) {
  const made = table({
    label: 'Viewers by minute', keyOf: r => r.minute,
    columns: [
      { name: 'Time', cell: r => elapsed(r.minute) },
      { name: 'Viewers', number: true, cell: r => r.value === null ? 'nothing recorded' : figures(show('count', r.value)) }
    ]
  });
  made.show(viewers.map((value, minute) => ({ minute, value })));
  return made.node;
}

function headlines(report) {
  const found = new Map();
  for (const [name, keys] of Object.entries(groups)) {
    const shown = report.headlines.filter(h => keys.includes(h.key) && (h.text || h.locked));
    if (shown.length) found.set(name, el('dl', { class: 'facts headlines' }, shown.map(headline)));
  }
  return found;
}

function headline(h) {
  const value = h.value !== null && h.text;
  return el('div', {}, el('dt', { text: h.label }),
    value && el('dd', {}, el('strong', {}, figures(value))),
    el('dd', { class: 'dim' }, figures(compared(h))));
}

function compared(h) {
  if (h.value === null) return h.locked && !h.text ? h.locked.text : h.text;
  if (h.locked) return h.locked.text;
  const kind = h.basedOnType ? h.basedOnType + ' streams' : 'streams';
  return `${tags[h.tag]} ${show(h.unit, h.usualFrom)} to ${show(h.unit, h.usualTo)} (${h.basedOn} ${kind})`;
}

const share = value => value === null ? 'not known yet' : figures(show('percent', value));

function raidPart({ raids }) {
  if (!raids.length) return null;
  const made = table({
    label: 'Raids', keyOf: r => r.id,
    columns: [
      { name: 'Raid at', cell: r => elapsed(r.minute) },
      { name: 'Size', number: true, cell: r => figures(show('count', r.size)) },
      { name: 'Arrived', number: true, cell: r => figures(show('count', r.arrivals)) },
      { name: 'Here after 15 min', number: true, cell: r => share(r.stayed) },
      { name: 'Came back', number: true, cell: r => share(r.cameBack) }
    ]
  });
  made.show(raids.map((r, id) => ({ id, ...r })));
  return el('div', {}, el('h3', { text: 'Raids' }), el('p', { class: 'help', text: 'Estimates. Twitch doesn’t say who came with a raid.' }), made.node);
}

function adPart({ ads }) {
  if (!ads.length) return null;
  const made = table({
    label: 'Ad breaks', keyOf: a => a.id,
    columns: [
      { name: 'Ads at', cell: a => elapsed(a.minute) },
      { name: 'Seconds', number: true, cell: a => figures(show('count', a.seconds)) },
      { name: 'Change in viewers', number: true, cell: a => a.change === null ? 'not known' : figures(show('count', a.change)) }
    ]
  });
  made.show(ads.map((a, id) => ({ id, ...a })));
  return el('div', {}, el('h3', { text: 'Ad breaks' }), made.node);
}
