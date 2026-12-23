import { get, post } from '../api.js';
import { el, setText } from '../dom.js';
import { ago, count, date, figures, number, plural, span } from '../format.js';
import { actions, anchor, button, cancelled, confirm, drawer, empty, field, group, needs, option, saveButton, section, switchControl, table } from '../parts.js';
import { lights } from '../store.js';
import { supportText } from '../support.js';
import { modRecord } from '../mod-record.js';

const address = key => '#people/' + encodeURIComponent(key);
const isPerson = target => /^(tw|yt):/.test(target ?? '');

export default function (page) {
  return isPerson(page.target) ? showPerson(page, page.target) : showLists(page);
}

function marks(person) {
  const all = [
    person.roles.includes('mod') && 'Mod', person.editor && 'Editor', person.roles.includes('vip') && 'VIP', person.roles.includes('sub') && 'Sub',
    person.regular && 'Regular', person.platform === 'youTube' && 'YouTube'
  ].filter(Boolean);
  return el('span', { class: 'marks' }, all.map(text => el('span', { class: 'mark', text })));
}

async function showLists(page) {
  const lists = await get('people/lists');
  const viewers = viewerTable(page);
  const editors = nameList(page, {
    none: 'No Editors yet.', add: 'Add an Editor',
    change: person => post('people/editors', person)
  });
  const enders = nameList(page, {
    none: 'Nobody but you can end the stream.', add: 'Allow someone',
    ask: name => confirm({ title: 'Let ' + name + ' end your stream?', text: 'They can stop your stream from chat at any time with !endstream, even when you can’t answer. The bot asks them to confirm first.', button: 'Allow' }),
    change: person => post('people/enders', person)
  });
  const ignored = nameList(page, {
    none: 'No accounts are ignored.', add: 'Ignore an account',
    change: ({ name, on }) => post('people/ignored', { login: name, on })
  });

  const show = all => {
    editors.show(all.editors);
    enders.show(all.enders);
    ignored.show(all.ignored.map(login => ({ key: login, name: login })));
  };
  show(lists);
  [editors, enders, ignored].forEach(list => { list.changed = show; });
  page.on('people', async () => { show(await get('people/lists')); viewers.load(); });

  const part = (target, ...inside) => anchor(target, drawer(...inside));
  page.body.append(
    el('section', { 'aria-label': 'Viewers' }, viewers.node),
    group(null,
      part('mods', 'Mods', 'Your real Twitch mods. Changes here change them on Twitch.', mods(page)),
      part('editors', 'Editors', 'Editors can change title, category and tags.', editors.node),
      part('enders', 'Who can end the stream', 'For emergencies. Only the people here can use !endstream, whatever their role. It stops the stream in OBS.', enders.node),
      part('regulars', 'Regulars', null, option(page, 'general.regularStreams'), option(page, 'general.attendMinutes')),
      part('ignored', 'Ignored accounts', 'Other bots. Yours never talks to them.', ignored.node)));
  await viewers.load();
}

function viewerTable(page) {
  let at = 1, asked = 0, waiting;
  const search = el('input', { type: 'search', class: 'filter', placeholder: 'Find a person', 'aria-label': 'Find a person' });
  const rows = table({
    label: 'Viewers', keyOf: v => v.key, none: 'Nobody here yet.',
    columns: [
      { name: 'Name', of: v => [v.name, v.roles, v.regular], cell: v => el('span', {}, el('a', { href: address(v.key), text: v.name }), ' ', marks(v)) },
      { name: 'First seen', cell: v => date(v.firstSeenUtc) },
      { name: 'Last seen', cell: v => ago(v.lastSeenUtc) },
      { name: 'Streams', number: true, cell: v => number(count(v.streams)) },
      { name: 'Time in chat', number: true, cell: v => number(span(v.minutes)) },
      { name: 'Messages', number: true, cell: v => number(count(v.messages)) }
    ]
  });
  const place = el('span', { class: 'dim' });
  const older = button('Older', () => { at++; return load(); }), newer = button('Newer', () => { at--; return load(); });

  async function load() {
    const mine = ++asked;
    const found = await get('people?page=' + at + '&search=' + encodeURIComponent(search.value.trim()));
    if (mine !== asked) return;
    rows.show(found.viewers);
    newer.hidden = at <= 1;
    older.hidden = at >= found.pages;
    place.replaceChildren(number(plural(found.total, 'person', 'people')), found.pages > 1 ? ', page ' + at + ' of ' + found.pages : '');
  }
  search.addEventListener('input', () => {
    clearTimeout(waiting);
    waiting = setTimeout(() => { at = 1; load(); }, 250);
  });
  return { node: el('div', {}, search, rows.node, actions(newer, older, place), saveButton('Save as a spreadsheet', () => get('people/export'))), load };
}

// Names with a Remove button and a box to add one. ask(name) may stop an addition.
function nameList(page, { none, add, ask, change }) {
  const list = el('ul', { class: 'names' }), nothing = empty(none);
  const box = el('input', { type: 'text', placeholder: 'Twitch name', 'aria-label': add, maxLength: 40, autocomplete: 'off', spellcheck: false });
  const put = button(add, async () => {
    const name = box.value.trim().replace(/^@/, '');
    if (!name) throw new Error('Type a name first.');
    if (ask && !await ask(name)) return;
    made.changed(await change({ name, on: true }));
    box.value = '';
  });
  const made = {
    changed: null,
    node: el('div', {}, list, nothing, el('form', { class: 'add-row', on: { submit: e => { e.preventDefault(); put.click(); } } }, box, put)),
    show(people) {
      nothing.hidden = people.length > 0;
      list.replaceChildren(...people.map(({ key, name }) => el('li', { class: 'tag' }, isPerson(key) ? el('a', { href: address(key), text: name }) : name,
        button('', async () => made.changed(await change({ key, name, on: false })), { name: 'close', label: 'Remove ' + name }))));
    }
  };
  return made;
}

function mods(page) {
  const list = nameList(page, {
    none: 'Twitch lists no mods.', add: 'Add a mod',
    ask: name => confirm({ title: 'Make ' + name + ' a mod?', text: 'They become a real Twitch moderator on your channel.', button: 'Make them a mod' }),
    change: async person => {
      if (!person.on && !await confirm({ title: 'Remove ' + person.name + ' as a mod?', text: 'This changes it on Twitch right away.', button: 'Remove', danger: true })) return null;
      return post('people/mods', { name: person.key ?? person.name, on: person.on });
    }
  });
  const show = all => { if (all) list.show(all.mods.map(m => ({ key: m.login, name: m.name }))); };
  list.changed = show;
  const problem = el('p', { class: 'error' });
  let connected;
  page.watch(lights, ({ twitch }) => {
    if (connected === (twitch.state === 'good')) return;
    connected = twitch.state === 'good';
    if (connected) get('people/mods').then(all => { setText(problem, ''); show(all); }, e => setText(problem, e.message));
  });
  return needs(page, 'twitch', 'Connect Twitch in Streamer.bot to see and change your mods.', problem, list.node);
}

async function showPerson(page, key) {
  const lines = el('dl', { class: 'facts' }), support = el('ul', { class: 'plain-list' });
  const name = el('h2'), about = el('p', { class: 'help' });
  let first = await get('people/one?key=' + encodeURIComponent(key));

  const toggle = (label, id, help, ask) => {
    const made = field({
      label, help, control: switchControl(),
      save: async on => {
        if (on && ask && !await confirm(ask)) { show(first); return cancelled; }
        show(await post('people/switch', { key, name: id, on }));
      }
    });
    return { id, made };
  };
  const switches = [
    toggle('No welcomes', 'noWelcome', 'The bot never greets them.'),
    toggle('Leave out of stats', 'excluded', 'For friends’ second accounts and the like.'),
    toggle('Opt out', 'optOut', 'The same as !forgetme. Their history is deleted.',
      { title: 'Delete their history?', text: 'Their counts and visits are deleted and nothing is counted from now on. This can’t be undone.', button: 'Delete history', danger: true })
  ];
  const visits = table({
    label: 'Visits', keyOf: v => v.streamId, none: 'No visits counted yet.',
    columns: [
      { name: 'Stream', cell: v => v.localDate ? date(v.localDate + 'T12:00') : 'Unknown' },
      { name: 'Type', cell: v => v.type || '' },
      { name: 'Time', number: true, cell: v => number(span(v.minutes)) },
      { name: 'Messages', number: true, cell: v => number(count(v.messages)) }
    ]
  });

  function show(all) {
    first = all;
    const p = all.person;
    name.replaceChildren(p.name ?? 'Someone who opted out', ' ', marks(p));
    setText(about, p.login && p.login !== p.name?.toLowerCase() ? '@' + p.login : '');
    const facts = [
      ['Following since', p.followedUtc && date(p.followedUtc)], ['First seen', date(p.firstSeenUtc)], ['Last seen', ago(p.lastSeenUtc)],
      ['Streams', count(p.streams)], ['Time in chat', span(p.minutes)], ['Messages', count(p.messages)],
      ['Focus sessions', p.focusSessions && count(p.focusSessions)], ['Streams in a row', p.streak && count(p.streak) + ' (best ' + count(p.longestStreak) + ')'],
      ['Raids brought', p.raidsBrought && count(p.raidsBrought)], ['Subscribed', p.subMonths && plural(p.subMonths, 'month')],
      ['Gift subs', p.giftsGiven && count(p.giftsGiven)], ['Bits', p.bits && count(p.bits)]
    ];
    lines.replaceChildren(...facts.filter(f => f[1]).map(([label, value]) => el('div', {}, el('dt', { text: label }), el('dd', {}, number(value)))));
    lines.hidden = p.optOut;
    // The detail of a stored gift is its tier, not who got it.
    support.replaceChildren(...all.support.map(s => el('li', {}, s.kind === 'raid_in' ? figures(supportText(s)) : supportText(s.kind === 'gift' ? { ...s, detail: null } : s), el('span', { class: 'dim', text: date(s.utc) }))));
    supportPart.hidden = all.support.length === 0;
    visits.show(all.streams);
    for (const { id, made } of switches) made.show(p[id]);
  }

  const modPart = el('input', { type: 'checkbox' });
  const remove = button('Remove this person', async () => {
    modPart.checked = false;
    const yes = await confirm({
      title: 'Remove ' + (first.person.name ?? 'this person') + '?', text: 'Everything counted about them is deleted. This can’t be undone.', type: 'REMOVE', button: 'Remove', danger: true,
      more: el('label', { class: 'choice' }, modPart, el('span', { text: 'Delete their mod record too' }))
    });
    if (!yes) return;
    await post('people/remove', { key, confirm: 'REMOVE', modRecord: modPart.checked });
    location.hash = '#people';
  }, { kind: 'danger' });

  const supportPart = section('Support', support);
  show(first);
  page.on('people', async () => show(await get('people/one?key=' + encodeURIComponent(key))));
  page.body.append(el('a', { href: '#people', text: 'All people' }),
    el('section', {}, name, about, lines),
    section('Mod record', await modRecord(page, key)),
    supportPart, section('Visits', visits.node),
    section('Choices', switches.map(s => s.made.node)), actions(remove));
}
