import { post } from '../api.js';
import { el } from '../dom.js';
import { actions, anchor, button, confirm, drawer, field, fieldsOf, numberControl, switchControl, table, textControl } from '../parts.js';
import { settings } from '../store.js';
import { variants } from '../wording.js';

const examples = [
  { name: 'Sip of water', variants: ['Hydration check! Go grab a drink.'], types: [] },
  { name: 'Stretch', variants: ['Time to stretch! Check your posture.'], types: [] },
  { name: 'Join in', variants: ['Working on something? Type !join to get tagged at break time.'], types: ['Coworking'] }
];
const blank = { on: true, variants: [], everyMinutes: 30, minChatLines: 5, types: [] };

// No box ticked means every type of stream.
function typesControl() {
  let chosen = [];
  const node = el('div', { class: 'choices', role: 'group' });
  const draw = () => node.replaceChildren(...[...new Set([...settings.value('general.streamTypes'), ...chosen])].map(type =>
    el('label', { class: 'choice' }, el('input', { type: 'checkbox', value: type, checked: chosen.includes(type) }), el('span', { text: type }))));
  return {
    node,
    wide: true,
    read: () => [...node.querySelectorAll('input:checked')].map(b => b.value),
    write: value => { chosen = value; draw(); },
    onSave: run => node.addEventListener('change', run)
  };
}

export function timedReminders(page, first) {
  let list = [];
  const open = new Map();
  const rows = table({
    label: 'Timed reminders', keyOf: r => r.id, details: r => editor(r.id), none: '',
    columns: [
      { name: 'Name', of: r => r.name, cell: r => r.name },
      { name: 'On', of: r => [r.name, r.on], cell: r => toggle(r) },
      { name: 'Every', of: r => r.everyMinutes, cell: r => r.everyMinutes + ' min' },
      { name: 'Streams', of: r => r.types, cell: r => r.types.length ? r.types.join(', ') : 'All' },
      { name: 'Text', of: r => r.variants, cell: r => r.variants[0] ?? el('span', { class: 'dim', text: 'Empty' }) }
    ]
  });
  const save = async reminder => show(await post('reminders/save', reminder));
  const find = id => list.find(r => r.id === id);

  function toggle({ id, name, on }) {
    const made = field({ label: name + ' on', bare: true, control: switchControl(), save: value => save({ ...find(id), on: value }) });
    made.show(on);
    return made.node;
  }

  function editor(id) {
    const change = part => save({ ...find(id), ...part });
    const part = fieldsOf(change);
    const text = variants({ label: 'Text of the reminder', placeholders: [], max: 450, save: variants => change({ variants }) });
    const parts = [
      part('Name', 'name', textControl({ max: 60, check: t => t ? null : 'Add a name.' }), { help: '' }),
      part('Repeat every', 'everyMinutes', numberControl({ min: 5, max: 240, unit: 'minutes' })),
      part('Wait for', 'minChatLines', numberControl({ min: 0, max: 1000, unit: 'chat lines' }), { help: 'Number of chat messages needed before it repeats.' }),
      part('Stream types', 'types', typesControl(), { help: 'Leave empty for every stream.' })
    ];
    const refresh = r => { text.show(r.variants); parts.forEach(p => p.show(r)); };
    open.set(id, refresh);
    refresh(find(id));
    return el('div', {}, el('h3', { text: 'Text' }), text.node, parts.map(p => p.node), actions(button('Delete this reminder', async () => {
      if (await confirm({ title: 'Delete ' + find(id).name + '?', text: 'This deletes the reminder.', button: 'Delete', danger: true })) show(await post('reminders/delete', { id }));
    }, { kind: 'danger' })));
  }

  async function add(reminder) {
    const before = new Set(list.map(r => r.id));
    await save({ ...blank, ...reminder });
    rows.open(list.find(r => !before.has(r.id)).id);
  }
  const none = el('div', { class: 'empty' }, el('p', { text: 'Pick one to start with, or write your own.' }),
    actions(...examples.map(e => button(e.name, () => {
      const types = settings.value('general.streamTypes');
      return add({ ...e, types: e.types.filter(t => types.includes(t)) });
    }, { kind: 'quiet' }))));

  function show(next) {
    list = next;
    none.hidden = list.length > 0;
    rows.node.hidden = list.length === 0;
    rows.show(list);
    for (const [id, refresh] of open) if (find(id)) refresh(find(id)); else open.delete(id);
  }
  show(first);
  page.on('reminders', show);
  page.keep(settings.follow('general.streamTypes', () => show(list)));
  return anchor('timed-reminders', drawer('Timed reminders', 'Sent in chat while you’re live.', none, rows.node,
    actions(button('Add a reminder', () => add({ name: 'New reminder' })))));
}
