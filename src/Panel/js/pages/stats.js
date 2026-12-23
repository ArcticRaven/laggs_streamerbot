import { get } from '../api.js';
import { el, setText } from '../dom.js';
import { plural } from '../format.js';
import { anchor, drawer, group, lazyDrawer, option } from '../parts.js';
import { settings } from '../store.js';
import community from '../stats/community.js';
import { compare, moments } from '../stats/compare.js';
import planner from '../stats/planner.js';
import report from '../stats/report.js';
import { exportButton } from '../stats/shared.js';
import { experiments, goals } from '../stats/trials.js';

// The report of one stream is the page. Everything else waits in a drawer and is read when it opens.
const more = [
  ['compare', 'Compare streams', [compare, moments]], ['planner', 'Planner', [planner]], ['experiments', 'Experiments', [experiments]],
  ['goals', 'Goals', [goals]], ['community', 'Community', [community]]
];
const words = () => [
  ['Typical', 'The middle value when streams are sorted. One unusual stream barely moves it.'],
  ['Usual range', 'The middle half of your streams.'],
  ['Known viewer', 'Someone logged in who was in the chat list for ' + plural(settings.value('general.attendMinutes'), 'minute') + ', or who chatted.'],
  ['Comparable streams', 'Complete streams of 30 minutes or more that you haven’t left out.']
];

export default async function (page) {
  const [wanted, streamId] = (page.target ?? '').split('-');
  const stats = { lists: await get('stats/lists'), streams: new Map(), streamId, load: () => Promise.all(shown.map(load)) };
  const shown = [], problem = el('p', { class: 'error', role: 'alert' });
  let streamsRead;

  function show(make) {
    const view = make(page, stats);
    view.node.classList.add('view');
    shown.push(view);
    load(view);
    return view.node;
  }

  async function load(view) {
    const mine = view.asked = (view.asked ?? 0) + 1;
    streamsRead ??= get('stats/streams').then(all => { stats.streams = new Map(all.map(s => [s.id, s])); });
    view.node.setAttribute('aria-busy', 'true');
    try {
      const [found] = await Promise.all([view.path ? get(view.path()) : null, streamsRead]);
      if (mine !== view.asked) return;
      view.show?.(found);
      setText(problem, '');
    } catch (e) {
      streamsRead = undefined;
      if (mine === view.asked) setText(problem, e.message);
    }
    if (mine === view.asked) view.node.removeAttribute('aria-busy');
  }

  page.on('stats', () => { streamsRead = undefined; stats.load(); });
  for (const path of ['stats.days', 'stats.raidAdjusted']) page.keep(settings.follow(path, stats.load));

  const drawers = more.map(([id, title, makes]) => anchor(id, lazyDrawer(title, () => makes.map(show))));
  const saving = drawer('Save everything', 'Spreadsheet files with your streams, the viewer count of every minute, and what happened. Each view has its own button too.',
    exportButton('everything', undefined, 'Save everything'), exportButton('streams', undefined, 'Save only the list of streams'));
  saving.dataset.target = 'export';
  const counting = drawer('What to count', null, option(page, 'stats.days'), option(page, 'stats.raidAdjusted'),
    el('h3', { text: 'What the words mean' }), el('dl', { class: 'words' }, words().map(([word, text]) => el('div', {}, el('dt', { text: word }), el('dd', { class: 'dim', text })))),
    el('p', {}, 'Earnings and where viewers came from are in ', el('a', { href: 'https://dashboard.twitch.tv/analytics', target: '_blank', rel: 'noopener', text: 'Twitch’s own analytics' }), '.'));
  counting.dataset.target = 'count';

  page.body.append(problem, show(report), group(null, drawers, saving, counting));
  if (wanted === 'moments') page.target = 'compare';
}
