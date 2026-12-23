// The page of one word list: its rules, terms, allowed phrases and what goes to files or Twitch.
import { get, post } from './api.js';
import { el, setText } from './dom.js';
import { count, date, plural } from './format.js';
import { actions, button, confirm, field, fieldsOf, needs, saveButton, section, selectControl, switchControl, table, tagControl, textControl } from './parts.js';
import { addTerms, exemptControl, inPieces, matchChoices, matchNames, phraseList, scopeChoices, soon, stateChoices, timeoutControl } from './moderation-parts.js';
import { messages } from './store.js';
import { variants } from './wording.js';

const strictness = [['plain', 'Plain'], ['smart', 'Smart'], ['strict', 'Strict']];

export async function showList(page, id) {
  const first = await get('moderation/list?id=' + id);
  const { isHate, builtIn } = first.list;
  const title = el('h2');
  const save = async part => show(await post('moderation/list/save', { id, ...part }));
  const part = fieldsOf(save);

  const rules = [
    part('Name', 'name', textControl({ max: 60, check: text => text ? null : 'A list needs a name.' })),
    part('What happens', 'state', selectControl(stateChoices), { help: 'Watch writes down what would be deleted and deletes nothing.' }),
    part('Strictness', 'strictness', selectControl(strictness), { help: 'Smart also reads numbers as letters and shortens stretched words. Strict adds look-alike letters and spaced-out words.' }),
    part('Check', 'scope', selectControl(scopeChoices)),
    ...isHate ? [] : [
      part('Never check', 'exempt', exemptControl(), { help: 'You and your Twitch mods are never checked.' }),
      part('Never check these people', 'exemptPeople', tagControl({ placeholder: 'Add a name', max: 40, clean: t => t.replace(/^@/, '').toLowerCase() }))
    ],
    part('Also time out for', 'timeoutSeconds', timeoutControl(), { help: '0 means no timeout.' })
  ];
  const noteParts = isHate ? null : noteText(save, part);
  const hide = part('Hide the terms until I click Show', 'hidden', switchControl());
  const words = termPart(page, id, show);
  const phrases = phraseList(id, show);
  const allowed = section('Allowed phrases', el('p', { class: 'help', text: 'Nothing inside one of these is caught by this list.' }), phrases.node);
  const cover = el('section', {}, el('h2', { text: 'Terms' }));
  let covered = first.list.hidden, now;

  const reveal = button('Show', () => { covered = false; show(now); });
  const dots = el('p', { class: 'dots', role: 'img' });
  cover.append(dots, actions(reveal));
  const again = button('Hide the terms', () => { covered = true; show(now); }, { kind: 'quiet' });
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
    const terms = plural(all.terms.length, 'term') + ' and ' + plural(all.allowed.length, 'allowed phrase');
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
    ? button('Reset to how it came', async () => {
      if (await confirm({ title: 'Reset this list?', text: 'Its terms and choices go back to how they came. Undo brings yours back until the bot restarts.', button: 'Reset', danger: true }))
        show(await post('moderation/list/reset', { id }));
    })
    : button('Delete this list', async () => {
      if (!await confirm({ title: 'Delete ' + now.list.name + '?', text: 'Undo brings it back until the bot restarts.', button: 'Delete', danger: true })) return;
      await post('moderation/list/delete', { id });
      location.hash = '#moderation';
    }, { kind: 'danger' });

  show(first);
  page.body.append(back(),
    el('section', {}, title, isHate && el('p', { class: 'help', text: 'Checked first, for everyone but you and your Twitch mods. It never says anything in chat.' }), rules.map(r => r.node), noteParts?.node, hide.node),
    cover, words.node, allowed, files(id, isHate), await twitch(page, id), actions(copy, remove));
}

const back = () => el('a', { href: '#moderation', text: 'All of moderation' });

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
      if (!texts) node.append((texts = variants({ label: 'Note for this list', placeholders: usual.placeholders, max: 400, save: noteTexts => save({ noteTexts }) })).node);
      setText(help, 'Without wording of its own, this list uses “' + usual.name + '” from Messages.');
      texts.show(list.noteTexts);
      help.hidden = texts.node.hidden = !list.note;
    }
  };
}

function termPart(page, id, took) {
  let terms = [], usual;
  const open = new Map();
  const text = el('textarea', { class: 'bulk', rows: 2, placeholder: 'One term on each line, or several with commas', 'aria-label': 'New terms', spellcheck: false });
  const match = el('select', { 'aria-label': 'How the new terms match' }, matchChoices.map(([value, name]) => el('option', { value, text: name })));
  const said = el('p', { class: 'dim', role: 'status' });
  const add = button('Add', async () => {
    if (!text.value.trim()) return;
    const single = ['pattern', 'exact'].includes(match.value) && !text.value.trim().includes('\n');
    const result = await addTerms({ id, text: text.value, match: match.value, single });
    setText(said, result.said);
    text.value = '';
    took(result.list);
  });
  const search = el('input', { type: 'search', class: 'filter', placeholder: 'Find a term', 'aria-label': 'Find a term' });

  const mark = (text, title) => el('span', { class: 'mark', text, title });
  const rows = table({
    label: 'Terms', keyOf: t => t.id, none: 'No terms to show.', details: t => editor(t.id),
    columns: [
      {
        name: 'Term', of: t => [t.text, t.noisy, t.botOnly, t.off, t.note],
        cell: t => el('span', {}, t.text + ' ', el('span', { class: 'marks' },
          t.noisy && mark('Noisy', 'Marked fine 3 times or more'), t.botOnly && mark('Bot only', 'Twitch’s own blocked terms can’t hold this one'),
          t.off && mark('Off', 'This pattern was too slow three times')), t.note && el('span', { class: 'dim', text: ' ' + t.note }))
      },
      { name: 'Matches', of: t => t.match, cell: t => matchNames[t.match] },
      { name: 'Caught', of: t => t.hits, number: true, cell: t => count(t.hits) },
      { name: 'Marked fine', of: t => t.fine, number: true, cell: t => count(t.fine) },
      { name: 'Remove', of: t => t.text, cell: t => button('', async () => took(await post('moderation/terms/delete', { id, terms: [t.id] })), { kind: 'plain', name: 'close', label: 'Remove ' + t.text }) }
    ]
  });
  const pieces = inPieces(rows.show);

  function editor(termId) {
    const term = terms.find(t => t.id === termId);
    const change = async part => took(await post('moderation/terms/save', { id: termId, ...part }));
    const how = field({
      label: 'How it matches', control: selectControl(matchChoices.filter(([m]) => m !== 'wildcard' || term.text.includes('*'))),
      async save(value) {
        try { await change({ match: value }); }
        catch (e) {
          if (!e.message.includes('innocent messages') || !await confirm({ title: 'Use it anyway?', text: e.message, button: 'Use it anyway' })) throw e;
          await change({ match: value, broadIsFine: true });
        }
      }
    });
    const note = field({ label: 'Private note', control: textControl({ max: 200 }), save: value => change({ note: value }) });
    const show = t => { how.show(t.match); note.show(t.note ?? ''); };
    open.set(termId, show);
    show(term);
    return el('div', {}, how.node, note.node, el('p', { class: 'help', text: 'Added ' + date(term.addedUtc) }));
  }

  function draw(fromTop) {
    const wanted = search.value.trim().toLowerCase();
    pieces.show(wanted ? terms.filter(t => t.text.toLowerCase().includes(wanted)) : terms, fromTop);
  }
  search.addEventListener('input', () => draw(true));

  const tools = actions(match, add);
  return {
    tools,
    node: section('Terms', text, tools, said, search, rows.node, pieces.more),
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
  const forTwitch = saveButton('Save for Twitch (.txt)', async () => {
    const { terms, leftOut, hasSlurs } = await get('moderation/export/summary?id=' + id);
    if (!terms) throw new Error('This list has no terms Twitch would accept.');
    const text = plural(terms, 'term') + ' will be in the file.' + (leftOut ? ' ' + plural(leftOut, 'term') + ' that Twitch can’t use will be left out.' : '') +
      (hasSlurs ? ' They are slurs in plain text.' : '');
    if (await confirm({ title: 'Save this list?', text, button: 'Save' })) return get('moderation/export?format=txt&id=' + id);
  });
  const full = saveButton('Save the full list (.json)', async () => {
    if (!isHate || await confirm({ title: 'Save this list?', text: 'The file has every slur on this list in plain text.', button: 'Save' }))
      return get('moderation/export?format=json&id=' + id);
  });
  return section('Share it', el('p', {
    class: 'help',
    text: (isHate ? 'Both files hold the slurs in plain text. ' : '') + 'The .txt has one term on each line, for Twitch’s blocked terms or another bot. The .json is for someone who uses this bot.'
  }), forTwitch, full);
}

async function twitch(page, id) {
  const sent = el('p'), result = el('p', { role: 'status' });
  const bar = el('progress', { 'aria-label': 'Progress' });
  const address = 'moderation/twitch?id=' + id;
  const send = button('Send to Twitch', async () => {
    const { terms } = await get('moderation/export/summary?id=' + id);
    if (await confirm({ title: 'Send ' + plural(terms, 'term') + ' to Twitch?', text: 'They are added to your channel’s blocked terms, so Twitch stops those messages before anyone sees them. It takes ' + (terms > 119 ? 'about ' + plural(Math.ceil(terms / 120), 'minute') : 'less than a minute') + '.', button: 'Send' }))
      showJob(await post('moderation/twitch/send', { id }));
  });
  const remove = button('Remove from Twitch', async () => {
    if (await confirm({ title: 'Remove these terms from Twitch?', text: 'Only the ones the bot sent from this list are removed.', button: 'Remove' }))
      showJob(await post('moderation/twitch/remove', { id }));
  });
  const stop = button('Stop', async () => showJob(await post('moderation/twitch/stop')));

  function showState(state) {
    setText(sent, state.sent ? plural(state.sent, 'term') + ' from this list ' + (state.sent === 1 ? 'is' : 'are') + ' on Twitch.' : 'Nothing from this list has been sent to Twitch.');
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
  return section('Twitch’s blocked terms', needs(page, 'twitch', 'Connect Twitch in Streamer.bot to send this list there.', sent, bar, result, actions(send, remove, stop)));
}
