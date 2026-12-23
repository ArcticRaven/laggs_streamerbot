// The page of one word list: its rules, terms, allowed phrases and what goes to files or Twitch.
import { get, post } from './api.js';
import { el, setText } from './dom.js';
import { count, date, plural } from './format.js';
import { actions, button, confirm, field, fieldsOf, needs, saveButton, section, selectControl, switchControl, table, tagControl, textControl } from './parts.js';
import { addTerms, exemptControl, inPieces, matchChoices, phraseList, scopeChoices, soon, stateChoices, timeoutControl } from './moderation-parts.js';
import { messages } from './store.js';
import { variants } from './wording.js';

const strictness = [['plain', 'Ignore'], ['smart', 'Numbers as letters'], ['strict', 'Catch all of them']];

export async function showList(page, id) {
  const first = await get('moderation/list?id=' + id);
  const { isHate, builtIn } = first.list;
  const title = el('h2');
  const save = async part => show(await post('moderation/list/save', { id, ...part }));
  const part = fieldsOf(save);

  const rules = [
    part('Name', 'name', textControl({ max: 60, check: text => text ? null : 'A list needs a name.' })),
    part('Action', 'state', selectControl(stateChoices), { help: 'Log only keeps a record without deleting anything.' }),
    part('Spelling tricks', 'strictness', selectControl(strictness)),
    part('Applies', 'scope', selectControl(scopeChoices)),
    ...isHate ? [] : [
      part('Skip', 'exempt', exemptControl(), { help: 'You and your mods are always skipped.' }),
      part('Skip these people', 'exemptPeople', tagControl({ placeholder: 'Add a name', max: 40, clean: t => t.replace(/^@/, '').toLowerCase() }))
    ],
    part('Time out for', 'timeoutSeconds', timeoutControl(), { help: '0 means no timeout.' })
  ];
  const noteParts = isHate ? null : noteText(save, part);
  const hide = part('Hide phrases until I click Show', 'hidden', switchControl());
  const words = termPart(page, id, show);
  const phrases = phraseList(id, show);
  const allowed = section('Allowed phrases', phrases.node);
  const cover = el('section', {}, el('h2', { text: 'Phrases' }));
  let covered = first.list.hidden, now;

  const reveal = button('Show', () => { covered = false; show(now); });
  const dots = el('p', { class: 'dots', role: 'img' });
  cover.append(dots, actions(reveal));
  const again = button('Hide phrases', () => { covered = true; show(now); }, { kind: 'quiet' });
  words.tools.append(again);

  function show(all) {
    now = all;
    const { list } = all;
    setText(title, list.name);
    [...rules, hide].forEach(r => r.show(list));
    noteParts?.show(list);
    covered &&= list.hidden;
    cover.hidden = !covered;
    words.node.hidden = allowed.hidden = covered;
    again.hidden = !list.hidden;
    const terms = plural(all.terms.length, 'phrase');
    dots.setAttribute('aria-label', terms + ', hidden');
    setText(dots, terms + ' ' + '•••••• '.repeat(Math.min(all.terms.length, 40)));
    if (covered) return;
    words.show(all);
    phrases.show(all.allowed);
  }

  const read = async () => {
    try { show(await get('moderation/list?id=' + id)); }
    catch (e) { if (!page.closed) page.body.replaceChildren(back(), el('p', { text: e.message })); }
  };
  page.on('moderation', soon(page, read, 300));

  const copy = button('Duplicate', async () => { location.hash = '#moderation/list-' + (await post('moderation/list/copy', { id })).list.id; });
  const remove = builtIn
    ? button('Reset list', async () => {
      if (await confirm({ title: 'Reset this list?', text: 'Your changes to this list are removed.', button: 'Reset', danger: true }))
        show(await post('moderation/list/reset', { id }));
    })
    : button('Delete this list', async () => {
      if (!await confirm({ title: 'Delete ' + now.list.name + '?', text: 'The list and its phrases are deleted.', button: 'Delete', danger: true })) return;
      await post('moderation/list/delete', { id });
      location.hash = '#moderation';
    }, { kind: 'danger' });

  show(first);
  page.body.append(back(),
    el('section', {}, title, isHate && el('p', { class: 'help', text: 'Applies to everyone except you and your mods.' }), rules.map(r => r.node), noteParts?.node, hide.node),
    cover, words.node, allowed, files(id, isHate), await twitch(page, id), actions(copy, remove));
}

const back = () => el('a', { href: '#moderation', text: 'Back to Moderation' });

function noteText(save, part) {
  const toggle = part('Say why in chat', 'note', switchControl());
  const help = el('p', { class: 'help' });
  let texts;
  const node = el('div', {}, toggle.node, help);
  return {
    node,
    show(list) {
      toggle.show(list);
      const usual = messages.items.get(list.noteKey);
      if (!texts) node.append((texts = variants({ label: 'Message for this list', placeholders: usual.placeholders, max: 400, save: noteTexts => save({ noteTexts }) })).node);
      setText(help, 'Leave empty to use “' + usual.name + '” from Messages.');
      texts.show(list.noteTexts);
      help.hidden = texts.node.hidden = !list.note;
    }
  };
}

function termPart(page, id, took) {
  let terms = [], usual;
  const open = new Map();
  const text = el('textarea', { class: 'bulk', rows: 2, placeholder: 'One phrase per line, or separated by commas', 'aria-label': 'New phrases', spellcheck: false });
  const match = el('select', { 'aria-label': 'Type' }, matchChoices.map(([value, name]) => el('option', { value, text: name })));
  const said = el('p', { class: 'dim', role: 'status' });
  const add = button('Ban', async () => {
    if (!text.value.trim()) return;
    const single = ['pattern', 'exact'].includes(match.value) && !text.value.trim().includes('\n');
    const result = await addTerms({ id, text: text.value, match: match.value, single });
    setText(said, result.said);
    text.value = '';
    took(result.list);
  });
  const search = el('input', { type: 'search', class: 'filter', placeholder: 'Find a phrase', 'aria-label': 'Find a phrase' });

  const mark = (text, title) => el('span', { class: 'mark', text, title });
  const rows = table({
    label: 'Phrases', keyOf: t => t.id, none: 'No phrases yet.', details: t => editor(t.id),
    columns: [
      {
        name: 'Phrase', of: t => [t.text, t.noisy, t.botOnly, t.off, t.note],
        cell: t => el('span', {}, t.text + ' ', el('span', { class: 'marks' },
          t.noisy && mark('Review', 'You allowed this 3 times or more'),
          t.off && mark('Off', 'Turned off because it was too slow')), t.note && el('span', { class: 'dim', text: ' ' + t.note }))
      },
      { name: 'Caught', of: t => t.hits, number: true, cell: t => count(t.hits) },
      { name: 'Remove', of: t => t.text, cell: t => button('', async () => took(await post('moderation/terms/delete', { id, terms: [t.id] })), { kind: 'plain', name: 'close', label: 'Remove ' + t.text }) }
    ]
  });
  const pieces = inPieces(rows.show);

  function editor(termId) {
    const term = terms.find(t => t.id === termId);
    const change = async part => took(await post('moderation/terms/save', { id: termId, ...part }));
    const note = field({ label: 'Note', control: textControl({ max: 200 }), save: value => change({ note: value }) });
    const show = t => note.show(t.note ?? '');
    open.set(termId, show);
    show(term);
    return el('div', {}, term.catches && catches(term.catches), note.node, el('p', { class: 'help', text: 'Added ' + date(term.addedUtc) }));
  }

  function draw(fromTop) {
    const wanted = search.value.trim().toLowerCase();
    pieces.show(wanted ? terms.filter(t => [t.text, ...(t.catches ?? []).flat(2)].some(s => s.toLowerCase().includes(wanted))) : terms, fromTop);
  }
  search.addEventListener('input', () => draw(true));

  const tools = actions(match, add);
  return {
    tools,
    node: section('Phrases', text, tools, said, search, rows.node, pieces.more),
    show(all) {
      terms = [...all.terms].reverse();
      search.hidden = terms.length < 10 && !search.value;
      if (usual !== all.list.defaultMatch) match.value = usual = all.list.defaultMatch;
      draw(false);
      for (const t of terms) open.get(t.id)?.(t);
    }
  };
}

function files(id, isHate) {
  const forTwitch = saveButton('Save as text (.txt)', async () => {
    const { terms, leftOut, hasSlurs } = await get('moderation/export/summary?id=' + id);
    if (!terms) throw new Error('Twitch can’t use any of the phrases in this list.');
    const text = 'Saves ' + plural(terms, 'phrase') + '.' + (leftOut ? ' ' + plural(leftOut, 'phrase') + ' can’t be used on Twitch and will be left out.' : '') +
      (hasSlurs ? ' The file contains slurs.' : '');
    if (await confirm({ title: 'Save this list?', text, button: 'Save' })) return get('moderation/export?format=txt&id=' + id);
  });
  const full = saveButton('Save for another copy of this bot (.json)', async () => {
    if (!isHate || await confirm({ title: 'Save this list?', text: 'The file contains slurs.', button: 'Save' }))
      return get('moderation/export?format=json&id=' + id);
  });
  return section('Export', forTwitch, full);
}

async function twitch(page, id) {
  const sent = el('p'), result = el('p', { role: 'status' });
  const bar = el('progress', { 'aria-label': 'Progress' });
  const address = 'moderation/twitch?id=' + id;
  const send = button('Send to Twitch', async () => {
    const { terms } = await get('moderation/export/summary?id=' + id);
    if (await confirm({ title: 'Send ' + plural(terms, 'phrase') + ' to Twitch?', text: 'They’ll be added to your channel’s blocked terms.', button: 'Send' }))
      showJob(await post('moderation/twitch/send', { id }));
  });
  const remove = button('Remove from Twitch', async () => {
    if (await confirm({ title: 'Remove these phrases from Twitch?', text: 'Blocked terms you added yourself stay.', button: 'Remove' }))
      showJob(await post('moderation/twitch/remove', { id }));
  });
  const stop = button('Stop', async () => showJob(await post('moderation/twitch/stop')));

  function showState(state) {
    setText(sent, state.sent ? plural(state.sent, 'phrase') + ' sent to Twitch.' : 'Block these phrases on Twitch too.');
    remove.hidden = !state.sent || state.job?.running;
    showJob(state.job);
  }
  function showJob(job) {
    const mine = job?.listId === id, running = mine && job.running;
    bar.hidden = stop.hidden = !running;
    send.hidden = running;
    if (running) remove.hidden = true;
    result.hidden = !mine;
    if (!mine) return;
    bar.max = job.total;
    bar.value = job.done;
    const sending = job.kind === 'send';
    setText(result, running ? (sending ? 'Sending, ' : 'Removing, ') + count(job.done) + ' of ' + count(job.total)
      : [(sending ? 'Added ' : 'Removed ') + count(job.changed) + '.', job.alreadyThere && count(job.alreadyThere) + ' already there.', job.refused && 'Twitch refused ' + count(job.refused) + '.', job.problem].filter(Boolean).join(' '));
  }
  showState(await get(address));
  page.on('moderationTwitch', async job => {
    if (job.running) showJob(job);
    else showState(await get(address));
  });
  return section('Twitch blocked terms', needs(page, 'twitch', 'Connect Twitch in Streamer.bot to use this.', sent, bar, result, actions(send, remove, stop)));
}

// The words a pattern catches. A line with more than one part means one word from each, in that order.
const catches = lines => el('div', {}, el('h4', { text: 'What it catches' }), el('ul', { class: 'catches' },
  lines.map(parts => el('li', { text: parts.map(words => words.join(parts.length > 1 ? ' / ' : ', ')).join('  +  ') }))));
