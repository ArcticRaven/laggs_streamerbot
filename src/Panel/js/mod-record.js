// A person's removed messages, timeouts, warnings, bans and notes. Only she sees it.
import { get, post } from './api.js';
import { el } from './dom.js';
import { dateTime, plural, span } from './format.js';
import { button, confirm, keyed } from './parts.js';

const filters = { links: 'Links', caps: 'Caps', repeats: 'Repeated messages', symbols: 'Symbol spam', emotes: 'Emote spam', list: 'Word list' };

function what(entry) {
  if (entry.source === 'log' && entry.kind === 'refused') return 'Twitch refused to delete a message caught by ' + (filters[entry.by] ?? entry.by);
  if (entry.source === 'log') return (entry.kind === 'watched' ? 'Would have been removed' : 'Message removed') + ' by ' + (filters[entry.by] ?? entry.by);
  const by = entry.by ? ' by ' + entry.by : '';
  switch (entry.kind) {
    case 'note': return 'Note' + by;
    case 'timeout': return 'Timed out' + (entry.seconds ? ' for ' + (entry.seconds < 60 ? plural(entry.seconds, 'second') : span(Math.round(entry.seconds / 60))) : '') + by;
    case 'untimeout': return 'Timeout ended' + by;
    case 'warning': return 'Warned' + by;
    case 'ban': return 'Banned' + by;
    case 'unban': return 'Unbanned' + by;
  }
  return entry.kind;
}

export async function modRecord(page, key) {
  const totals = el('p', { class: 'help' }), list = el('ul', { class: 'record' });
  const text = el('input', { type: 'text', placeholder: 'Add a private note', 'aria-label': 'Add a private note', maxLength: 400, autocomplete: 'off' });
  const add = button('Add note', async () => {
    if (!text.value.trim()) return;
    show(await post('moderation/person/note', { viewer: key, text: text.value }));
    text.value = '';
  });
  const draw = keyed(list, e => e.source + e.id, e => {
    const node = el('li');
    return {
      node,
      show(entry) {
        node.replaceChildren(
          el('div', {}, el('span', { class: 'dim', text: dateTime(entry.utc) + '  ' }), what(entry), entry.fine && el('span', { class: 'dim', text: ', marked as fine' }),
            entry.text && el('p', { text: entry.text })),
          button('', async () => {
            if (await confirm({ title: 'Delete this entry?', text: 'This can’t be undone.', button: 'Delete', danger: true }))
              show(await post('moderation/person/delete', { source: entry.source, id: entry.id }));
          }, { kind: 'plain', name: 'close', label: 'Delete this entry' }));
      }
    };
  });

  function show(record) {
    const counted = [[record.removed, 'removed message'], [record.timeouts, 'timeout'], [record.warnings, 'warning'], [record.bans, 'ban']];
    const some = counted.filter(([n]) => n > 0).map(([n, name]) => plural(n, name));
    totals.textContent = some.length ? some.join(', ') : 'Nothing on record.';
    draw(record.entries);
  }
  const read = async () => show(await get('moderation/person?viewer=' + encodeURIComponent(key)));
  await read();
  page.on('modRecord', changed => { if (changed.viewer === key) read(); });
  return el('div', {}, totals, el('form', { class: 'add-row', on: { submit: e => { e.preventDefault(); add.click(); } } }, text, add), list);
}
