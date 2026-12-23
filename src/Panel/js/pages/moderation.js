import { get, post } from '../api.js';
import { el, icon, setText } from '../dom.js';
import { count, dateTime, plural, time } from '../format.js';
import { actions, button, drawer, empty, field, group, keyed, option, reorder, section, selectControl, switchControl, table } from '../parts.js';
import { describe, roleNames } from '../options.js';
import { settings } from '../store.js';
import { messageRow } from '../wording.js';
import { fold } from '../fold.js';
import { fileButton } from '../files.js';
import { addTerms, exemptControl, listAddress, matchNames, phraseList, soon, stateChoices, timeoutControl } from '../moderation-parts.js';
import { showList } from '../word-list.js';

const filters = {
  links: { note: 'moderationLink', own: ['allowedSites', 'permitSeconds'], line: () => 'Links, apart from sites you allow' },
  caps: { note: 'moderationCaps', own: ['percent', 'minLetters'], line: o => o.percent + '% capitals in ' + o.minLetters + ' letters or more' },
  repeats: { note: 'moderationRepeats', own: ['times', 'seconds'], line: o => 'The same message ' + o.times + ' times in ' + o.seconds + ' seconds' },
  symbols: { note: 'moderationSymbols', own: ['percent', 'minLength'], line: o => o.percent + '% symbols in ' + o.minLength + ' characters or more' },
  emotes: { note: 'moderationEmotes', own: ['max'], line: o => 'More than ' + o.max + ' emotes' }
};
const filterName = id => describe('moderation.' + id + '.state').name;
const nameOf = (filter, name) => filter === 'list' ? name : filterName(filter);

export default async function (page) {
  const list = /^list-(\d+)$/.exec(page.target ?? '');
  if (list) return showList(page, Number(list[1]));

  const [first, firstLog] = await Promise.all([get('moderation'), get('moderation/log')]);
  let state = first;
  const read = async () => took(await get('moderation'));
  const top = overview(page, took);
  const parts = [top, wordLists(took), everywhere(), testBox(() => state), log(page, firstLog, () => state, took, top.nodes)];
  function took(next) {
    state = next;
    parts.forEach(p => p.show(next));
  }
  page.on('moderation', soon(page, read, 300));
  page.on('moderationLog', soon(page, read, 3000));

  function everywhere() {
    const phrases = phraseList(0, read);
    return {
      node: drawer('Always allowed', 'Words that are never deleted.', phrases.node),
      show: s => phrases.show(s.allowedEverywhere)
    };
  }

  took(first);
  const [, lists, allowed, test, caught] = parts.map(p => p.node);
  const targets = { filters: filterCards(page), allowed, try: test, import: bringIn() };
  lists.dataset.target = 'lists';
  for (const [target, node] of Object.entries(targets)) node.dataset.target = target;
  page.body.append(caught, lists, group(null, Object.values(targets)));
}

function overview(page, took) {
  let until;
  const counts = table({
    label: 'Caught by each filter', keyOf: c => c.id, none: '',
    columns: [
      { name: 'Caught by', cell: c => c.name },
      { name: 'Today', number: true, cell: c => count(c.today) },
      { name: 'This stream', number: true, cell: c => count(c.thisStream) }
    ]
  });
  const pause = field({ label: 'Stop deleting for 10 minutes', control: switchControl(), save: async on => took(await post('moderation/pause', { on })) });
  const note = el('p', { role: 'status' });
  const draw = () => {
    const paused = Boolean(until) && new Date(until) > Date.now();
    pause.show(paused);
    note.hidden = !paused;
    if (paused) setText(note, 'Nothing is deleted until ' + time(until) + '. The log still fills up.');
  };
  page.everyMinute(draw);
  return {
    nodes: [pause.node, note, counts.node],
    show(state) {
      until = state.pausedUntilUtc;
      draw();
      counts.show([
        ...state.counts.map(c => ({ id: c.filter + ':' + c.listId, name: nameOf(c.filter, c.name), today: c.today, thisStream: c.thisStream })),
        { id: 'hand', name: 'Deleted by a mod', ...state.byHand }, { id: 'held', name: 'Held by Twitch', ...state.heldByTwitch }
      ].filter(c => c.today + c.thisStream > 0));
    }
  };
}

function filterCards(page) {
  const cards = Object.entries(filters).map(([id, { note, own, line }]) => {
    const path = 'moderation.' + id;
    const card = fold({
      name: filterName(id), control: option(page, path + '.state', { bare: true, help: '' }),
      build: () => [
        el('div', {}, own.map(o => option(page, path + '.' + o)),
          option(page, path + '.scope', { name: 'Check' }),
          option(page, path + '.exempt', { name: 'Never check', help: 'You and your Twitch mods are never checked.', control: exemptControl() }),
          option(page, path + '.exemptPeople', { name: 'Never check these people', placeholder: 'Add a name' }),
          option(page, path + '.timeoutSeconds', { name: 'Also time out for', control: timeoutControl() }),
          option(page, path + '.note', { name: 'Say why in chat' })),
        messageRow(page, note).node
      ]
    });
    page.keep(settings.watch(path, o => card.say(line(o), o.state !== 'off')));
    if (page.target?.startsWith(path + '.')) card.open();
    return card.node;
  });
  return drawer('Links, caps and spam', 'Watch writes down what would be deleted and deletes nothing.', cards);
}

function wordLists(took) {
  let lists = [];
  const save = async (id, part) => { await post('moderation/list/save', { id, ...part }); took(await get('moderation')); };
  const rows = table({
    label: 'Word lists', keyOf: l => l.id, plain: true,
    columns: [
      {
        name: 'Name', of: l => [l.name, l.builtIn, l.terms, l.hits, l.noisy.length], cell: l => el('span', { class: 'list-name' },
          l.builtIn === 'hate'
            ? el('span', { class: 'handle', title: 'Always checked first' }, icon('lock'))
            : el('button', { type: 'button', class: 'plain handle', title: 'Drag, or press the up and down keys', 'aria-label': 'Move ' + l.name }, icon('drag')),
          el('span', {}, el('a', { href: listAddress(l.id), text: l.name }),
            el('span', { class: 'about', text: plural(l.terms, 'word') + (l.hits ? ', ' + count(l.hits) + ' caught this month' : '') + (l.noisy.length ? ', ' + count(l.noisy.length) + ' to look at' : '') })))
      },
      {
        name: 'What happens', of: l => [l.name, l.state], cell: l => {
          const made = field({ label: l.name, bare: true, control: selectControl(stateChoices), save: state => save(l.id, { state }) });
          made.show(l.state);
          return made.node;
        }
      }
    ]
  });

  const problem = el('p', { class: 'error', role: 'alert' });
  reorder(rows.node, 'tbody > tr', () => lists.map(l => l.id), async ids => {
    try { took(await post('moderation/order', { ids })); setText(problem, ''); }
    catch (e) { setText(problem, e.message); }
  }, () => lists[0].builtIn === 'hate' ? 1 : 0);

  const name = el('input', { type: 'text', placeholder: 'Name of a new list', 'aria-label': 'Name of a new list', maxLength: 60, autocomplete: 'off' });
  const add = button('Add list', async () => {
    if (!name.value.trim()) throw new Error('Type a name first.');
    location.hash = listAddress((await post('moderation/list/add', { name: name.value })).list.id);
  });
  return {
    node: section('Word lists', rows.node, problem,
      el('form', { class: 'add-row', on: { submit: e => { e.preventDefault(); add.click(); } } }, name, add)),
    show(state) {
      lists = state.lists;
      rows.show(lists);
    }
  };
}

const most = 200;

function lines(title, items, text) {
  if (!items.length) return null;
  return el('details', {}, el('summary', { text: title + ' (' + count(items.length) + ')' }),
    el('ul', { class: 'reasons' }, items.slice(0, most).map(i => el('li', { text: text(i) })), items.length > most && el('li', { class: 'dim', text: 'and ' + count(items.length - most) + ' more' })));
}

function bringIn() {
  const said = el('p', { role: 'status' });
  const preview = el('div', { class: 'import', hidden: true });
  const paste = el('textarea', { class: 'bulk', rows: 2, placeholder: 'Paste terms here, one on each line or with commas', 'aria-label': 'Terms to import', spellcheck: false });

  async function look(text, name) {
    setText(said, '');
    const found = await post('moderation/import/preview', { text, name });
    const title = el('input', { type: 'text', value: found.name, maxLength: 60, 'aria-label': 'Name of the new list' });
    const broad = el('input', { type: 'checkbox' });
    const fresh = found.new.length + found.allowed.length;
    const close = () => { preview.hidden = true; preview.replaceChildren(); };
    preview.replaceChildren(...[
      el('p', { text: fresh ? 'Nothing is saved yet. The new list starts in Watch, so it deletes nothing until you say so.' : 'There is nothing in here to import.' }),
      fresh > 0 && title,
      lines('New terms', found.new, t => t.text + ', ' + matchNames[t.match].toLowerCase()),
      lines('Allowed phrases', found.allowed, t => t),
      lines('There twice', found.duplicates, t => t),
      lines('Refused', found.refused, t => (t.text || 'an empty one') + ': ' + t.reason),
      lines('Very broad', found.broad, t => t.text + ': ' + t.reason),
      found.broad.length > 0 && el('label', { class: 'choice' }, broad, el('span', { text: 'Import the very broad ones too' })),
      actions(
        fresh > 0 && button('Import', async () => {
          const made = await post('moderation/import/confirm', { id: found.id, name: title.value, broadIsFine: broad.checked });
          paste.value = '';
          location.hash = listAddress(made.id);
        }, { kind: 'main' }),
        button('Cancel', close))
    ].filter(Boolean));
    preview.hidden = false;
  }

  const file = fileButton('Choose a file', '.txt,.json,text/plain,application/json', async chosen =>
    look(await chosen.text(), /\.json$/i.test(chosen.name) ? null : chosen.name.replace(/\.[^.]*$/, '').slice(0, 60)));
  const pasted = button('Look at what I pasted', async () => {
    if (!paste.value.trim()) throw new Error('Paste some terms first.');
    await look(paste.value, null);
  });
  const fromTwitch = button('Get from Twitch', async () => {
    const made = await post('moderation/twitch/get');
    said.replaceChildren(el('a', { href: listAddress(made.id), text: made.name }), ' has ' + plural(made.terms, 'term') + '. It’s off, because Twitch already blocks these.' +
      (made.refused.length ? ' ' + plural(made.refused.length, 'term') + ' couldn’t be used.' : ''));
  });
  return drawer('Bring in a list', 'From a file, a friend or Twitch.', paste, actions(pasted, file, fromTwitch), said, preview);
}

function testBox(state) {
  const text = el('input', { type: 'text', placeholder: 'Type a message to try', 'aria-label': 'Message to try', maxLength: 500, autocomplete: 'off', spellcheck: false });
  const role = el('select', { 'aria-label': 'Sent by' }, el('option', { value: '', text: 'Any viewer' }),
    ['sub', 'vip', 'regular', 'editor', 'mod', 'streamer'].map(r => el('option', { value: r, text: { sub: 'A sub', vip: 'A VIP', regular: 'A regular', editor: 'An Editor', mod: 'A mod' }[r] ?? roleNames[r] })));
  const live = el('input', { type: 'checkbox', checked: true }), first = el('input', { type: 'checkbox' });
  const verdict = el('div', { role: 'status' });
  const run = button('Try it', async () => {
    if (!text.value.trim()) return;
    const found = await post('moderation/test', { text: text.value, role: role.value ? [role.value] : [], live: live.checked, firstTimer: first.checked });
    verdict.replaceChildren(el('p', {}, ...sentence(found)),
      el('details', {}, el('summary', { text: 'What the bot compared' }), el('dl', { class: 'forms' }, found.forms.map(f => el('div', {}, el('dt', { text: f.name }), el('dd', { text: f.text }))))));
  });
  function sentence({ alwaysExempt, caught }) {
    if (alwaysExempt) return ['Nothing is checked for you and your mods, so this would stay.'];
    if (!caught) return ['This would stay in chat.'];
    const hidden = state().lists.find(l => l.id === caught.listId)?.hidden;
    const by = el('strong', { text: nameOf(caught.filter, caught.name) });
    const because = caught.term && !hidden ? ' because of “' + caught.term + '”' : caught.word ? ' because of “' + caught.word + '”' : '';
    return caught.wouldDelete ? ['This would be deleted by ', by, because + '.'] : [by, ' would write this down' + because + ', and leave it in chat.'];
  }
  return {
    node: drawer('Try a message', 'See if it would be deleted. Nothing you type here is kept. Repeats and emotes can’t be tried this way.',
      el('form', { on: { submit: e => { e.preventDefault(); run.click(); } } }, text,
        actions(role, el('label', { class: 'choice' }, live, el('span', { text: 'While live' })), el('label', { class: 'choice' }, first, el('span', { text: 'First-time chatter' })), run)), verdict),
    show() { }
  };
}

const done = { deleted: 'deleted', timeout: 'deleted, with a timeout', watched: 'only written down', refused: 'Twitch refused to delete it' };

function log(page, firstRows, state, took, overview) {
  let rows = firstRows.rows, asked = 0, waiting;
  const list = el('ul', { class: 'record' }), nothing = empty('Nothing caught yet.');
  const by = selectControl([]);
  const who = el('input', { type: 'search', placeholder: 'Name', 'aria-label': 'Only this person', autocomplete: 'off', spellcheck: false });
  const from = el('input', { type: 'date', 'aria-label': 'From' }), to = el('input', { type: 'date', 'aria-label': 'Up to' });
  const problem = el('p', { class: 'error', role: 'alert' });
  const login = () => who.value.trim().replace(/^@/, '').toLowerCase();

  const query = before => {
    const all = new URLSearchParams();
    const [kind, id] = by.read().split(':');
    if (kind) all.set(kind, id);
    if (login()) all.set('login', login());
    if (from.value) all.set('from', from.value);
    if (to.value) all.set('to', to.value);
    if (before) all.set('before', before);
    return 'moderation/log?' + all;
  };
  const isFiltered = () => Boolean(by.read() || login() || from.value || to.value);
  const draw = keyed(list, r => r.id, r => logRow(r, state, took));
  const show = more => {
    draw(rows);
    older.hidden = !more;
    nothing.hidden = rows.length > 0;
    setText(nothing.firstChild, isFiltered() ? 'Nothing fits.' : 'Nothing caught yet.');
  };
  const older = button('Show older', async () => {
    const mine = asked, next = await get(query(rows[rows.length - 1].id));
    if (mine !== asked) return;
    rows = [...rows, ...next.rows];
    show(next.more);
  });
  async function read() {
    const mine = ++asked;
    try {
      const next = await get(query());
      if (mine !== asked) return;
      rows = next.rows;
      setText(problem, '');
      show(next.more);
    } catch (e) { setText(problem, e.message); }
  }
  [by.input, from, to].forEach(input => input.addEventListener('change', read));
  who.addEventListener('input', () => { clearTimeout(waiting); waiting = setTimeout(read, 300); });
  page.keep(() => clearTimeout(waiting));
  page.on('moderationLog', row => {
    if (isFiltered() || rows.some(r => r.id === row.id)) return;
    rows = [row, ...rows];
    show(!older.hidden);
  });
  show(firstRows.more);

  return {
    node: section('Deleted messages', overview, nothing, el('details', {}, el('summary', { text: 'Search and options' }), el('div', { class: 'log-filters' }, by.node, who, from, to), option(page, 'moderation.keepText')), problem, list, actions(older)),
    show(next) {
      by.offer([['', 'Everything'], ...Object.keys(filters).map(id => ['filter:' + id, filterName(id)]), ...next.lists.map(l => ['list:' + l.id, l.name])]);
      if (by.input.selectedIndex < 0) { by.write(''); read(); }
    }
  };
}

function logRow(first, state, took) {
  let row = first, revealed = false;
  const line = el('p'), text = el('p'), tools = el('div', { class: 'row-tools' }), said = el('p', { class: 'dim', role: 'status' });
  const node = el('li', { class: 'log-row' }, line, text, tools, said);
  const listOf = () => state().lists.find(l => l.id === row.listId);
  const masked = () => Boolean(listOf()?.hidden) && !revealed;
  const close = () => tools.replaceChildren(fine, add);
  const fine = button('This was fine', async () => {
    const found = await post('moderation/fine', { id: row.id });
    show(found.row);
    fixes(found);
  }, { kind: 'quiet' });
  const add = button('Add to list', () => adder(), { kind: 'quiet' });

  function fixes({ allow, canUseWholeWord, canExempt }) {
    const fix = (name, data) => button(name, async () => {
      took(await post('moderation/fine/fix', { id: row.id, ...data() }));
      close();
      setText(said, 'Done. It counts from the next message.');
    });
    const word = el('input', { type: 'text', value: masked() ? '' : allow ?? '', 'aria-label': 'What to allow', maxLength: 500, spellcheck: false });
    setText(said, '');
    tools.replaceChildren(el('div', { class: 'panel' },
      el('p', { text: 'Taken off their record. Do you want to stop this from happening again?' }),
      allow !== null && el('div', { class: 'add-row' }, word, fix(row.filter === 'links' ? 'Allow this site' : 'Allow this phrase', () => ({ fix: 'allow', text: word.value }))),
      actions(canUseWholeWord && fix('Only match the whole word', () => ({ fix: 'wholeWord' })), canExempt && fix('Never check ' + row.login, () => ({ fix: 'exempt' })), button('Close', close))));
  }

  function adder() {
    const word = el('input', { type: 'text', 'aria-label': 'Word to add', maxLength: 500, autocomplete: 'off', spellcheck: false });
    const words = [...new Set(row.text.split(/\s+/).filter(w => w.length > 1))].slice(0, 40);
    const target = el('select', { 'aria-label': 'List' }, state().lists.map(l => el('option', { value: l.id, text: l.name })));
    setText(said, '');
    tools.replaceChildren(el('div', { class: 'panel' },
      el('div', { class: 'inserts', role: 'group', 'aria-label': 'Words in the message' }, words.map(w => el('button', { type: 'button', text: w, on: { click: () => { word.value = w; } } }))),
      word, actions(target, button('Add', async () => {
        if (!word.value.trim()) throw new Error('Pick or type a word first.');
        const result = await addTerms({ id: Number(target.value), text: word.value, single: true });
        close();
        setText(said, result.said);
      }), button('Close', close))));
    word.focus();
  }

  function show(next) {
    row = next;
    const hidden = listOf()?.hidden;
    const because = row.term && !hidden && (row.filter === 'list' || row.filter === 'links') ? ' (' + row.term + ')' : '';
    line.replaceChildren(el('span', { class: 'dim', text: dateTime(row.utc) + ' ' }),
      el('a', { href: '#people/' + encodeURIComponent(row.viewer), text: row.login, title: 'Open their page' }),
      ' ' + nameOf(row.filter, row.name) + because + ', ' + done[row.action], row.fine ? el('span', { class: 'dim', text: ', marked as fine' }) : '');
    if (row.text === null) text.replaceChildren(el('span', { class: 'dim', text: 'The text wasn’t kept.' }));
    else if (masked()) text.replaceChildren('•••••• ', el('button', { type: 'button', class: 'quiet', text: 'Show', 'aria-label': 'Show the message', on: { click: () => { revealed = true; show(row); } } }));
    else text.replaceChildren(row.text);
    add.hidden = row.text === null || masked();
    fine.hidden = row.text !== null && masked();
    setText(fine.lastChild, row.fine ? 'Ways to fix it' : 'This was fine');
  }
  close();
  return { node, show };
}
