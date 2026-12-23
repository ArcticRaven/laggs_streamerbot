import { drawer } from '../parts.js';
import { messages } from '../store.js';
import { messageRow } from '../wording.js';

const order = ['Welcomes and thank-yous', 'Stream life', 'Coworking', 'Moderation notes', 'Tools and errors', 'Pop-ups', 'Alerts'];
const about = {
  'Welcomes and thank-yous': 'Add a few versions and the bot will switch between them.',
  'Stream life': 'Title, tags, shoutouts and lurking',
  'Coworking': 'Focus timer and tasks',
  'Moderation notes': 'Sent when a message is deleted',
  'Tools and errors': 'Command replies and errors',
  'Pop-ups': 'Shown on your screen.',
  'Alerts': 'Shown on stream.'
};

// Every message the bot can say, as a drawer for each group.
export function messageParts(page) {
  const groups = new Map(order.map(name => [name, []]));
  for (const item of messages.items.values()) {
    if (!groups.has(item.group)) groups.set(item.group, []);
    groups.get(item.group).push(messageRow(page, item.key));
  }

  const rows = [...groups.values()].flat();
  const drawers = [...groups].filter(([, list]) => list.length).map(([name, list]) => drawer(name, about[name], list.map(r => r.node)));
  rows.find(r => r.node.dataset.target === page.target)?.open();
  return { drawers, rows: rows.map(r => r.node) };
}
