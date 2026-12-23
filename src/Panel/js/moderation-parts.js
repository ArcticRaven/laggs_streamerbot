// What the Moderation page and the page of one word list share.
import { post } from './api.js';
import { el } from './dom.js';
import { count, plural } from './format.js';
import { button, confirm, empty, keyed, numberControl, roleControl } from './parts.js';

export const matchNames = { word: 'Word or phrase', part: 'Part of a word', exact: 'Whole message', wildcard: 'Wildcard', pattern: 'Regex' };
// The bot turns a word or phrase into a regex itself.
export const matchChoices = ['word', 'exact', 'pattern'].map(m => [m, matchNames[m]]);
export const stateChoices = [['off', 'Off'], ['watch', 'Log only'], ['delete', 'Delete']];
export const scopeChoices = [['always', 'Always'], ['live', 'While live'], ['firstTimers', 'First-time chatters']];
export const listAddress = id => '#moderation/list-' + id;

const order = ['sub', 'vip', 'regular', 'mod', 'editor'];

// Twitch protects mods whatever is chosen, so they have no box. A stored "mod" is kept as it is.
export function exemptControl() {
  const boxes = roleControl(order.filter(r => r !== 'mod'));
  let mod = false;
  return {
    ...boxes,
    read: () => { const picked = boxes.read(); return order.filter(r => r === 'mod' ? mod : picked.includes(r)); },
    write: value => { mod = value.includes('mod'); boxes.write(value); }
  };
}

export function timeoutControl() {
  const control = numberControl({ min: 0, max: 86400, unit: 'seconds' });
  return { ...control, check: () => control.check() || (control.read() > 0 && control.read() < 10) ? 'Use 0, or 10 to 86400 seconds.' : null };
}

// Runs once at most in each wait, however often it is asked.
export function soon(page, run, wait) {
  let timer;
  page.keep(() => clearTimeout(timer));
  return () => { timer ??= setTimeout(() => { timer = undefined; run(); }, wait); };
}

// Shows a long list a piece at a time. draw(items) gets the ones to show.
export function inPieces(draw, size = 100) {
  let items = [], shown = size;
  const more = button('', () => { shown += size; redraw(); }, { kind: 'quiet' });
  function redraw() {
    draw(items.slice(0, shown));
    more.hidden = items.length <= shown;
    more.lastChild.textContent = 'Show more (' + count(items.length - shown) + ' left)';
  }
  return {
    more,
    show(list, fromTop = false) {
      items = list;
      if (fromTop) shown = size;
      redraw();
    }
  };
}

const some = texts => texts.slice(0, 8).join(', ') + (texts.length > 8 ? ' and ' + count(texts.length - 8) + ' more' : '');

// Adds terms or allowed phrases. Very broad ones are only added after a second click.
// Returns { list, said }, with the list as it is now.
export async function addTerms(data) {
  let reply = await post('moderation/terms/add', data), { added, duplicates } = reply;
  const { broad } = reply;
  let left = broad;
  if (broad.length && await confirm({
    title: broad.length === 1 ? 'Ban a common word?' : 'Ban ' + broad.length + ' common words?', button: 'Add anyway',
    more: el('ul', { class: 'reasons' }, broad.slice(0, 50).map(b => el('li', {}, el('strong', { text: b.text }), ' ' + b.reason)),
      broad.length > 50 && el('li', { text: 'and ' + count(broad.length - 50) + ' more' }))
  })) {
    reply = await post('moderation/terms/add', { ...data, broadIsFine: true });
    added += reply.added;
    left = [];
  }
  const said = [
    added && 'Added ' + count(added) + '.',
    duplicates.length && 'Already there: ' + some(duplicates) + '.',
    left.length && 'Left out: ' + some(left.map(b => b.text)) + '.',
    ...reply.refused.slice(0, 8).map(r => 'Not added: ' + (r.text || 'empty') + '. ' + r.reason),
    reply.refused.length > 8 && plural(reply.refused.length - 8, 'more was', 'more were') + ' not added.'
  ].filter(Boolean).join(' ');
  return { list: reply.list, said };
}

// Phrases that are never caught, for one list or for every list (id 0). took(details) gets the list after a change.
export function phraseList(id, took) {
  const list = el('ul', { class: 'names' }), nothing = empty('None yet.');
  const said = el('p', { class: 'dim', role: 'status' });
  const box = el('input', { type: 'text', placeholder: 'A word or phrase', 'aria-label': 'New allowed phrase', maxLength: 500, autocomplete: 'off', spellcheck: false });
  const add = button('Allow', async () => {
    if (!box.value.trim()) return;
    const result = await addTerms({ id, text: box.value, allow: true, single: true });
    said.textContent = result.said;
    box.value = '';
    took(result.list);
  });
  const pieces = inPieces(keyed(list, p => p.id, p => ({
    node: el('li', { class: 'tag' }, p.text,
      button('', async () => took(await post('moderation/terms/delete', { id, terms: [p.id] })), { name: 'close', label: 'Remove ' + p.text }))
  })));
  return {
    node: el('div', {}, list, pieces.more, nothing,
      el('form', { class: 'add-row', on: { submit: e => { e.preventDefault(); add.click(); } } }, box, add), said),
    show(items) {
      pieces.show(items);
      nothing.hidden = items.length > 0;
    }
  };
}
