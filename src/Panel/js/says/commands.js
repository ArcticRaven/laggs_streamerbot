import { get, post } from '../api.js';
import { el } from '../dom.js';
import { plural } from '../format.js';
import { actions, button, confirm, drawer, empty, field, fieldsOf, numberControl, option, roleControl, section, switchControl, table, tagControl, textControl } from '../parts.js';
import { commands, settings } from '../store.js';
import { messageRow, variants } from '../wording.js';
import { wordingFor } from '../command-wording.js';

const groups = ['Everyone', 'Mods and Editors', 'Mods', 'Editors', 'Laggieo'];
const cooldown = { min: 0, max: 3600, unit: 'seconds' };
const cleanName = text => text.replace(/^!+/, '').toLowerCase();
const nameProblem = text => /^!?\w{1,25}$/.test(text) ? null : 'Use 1 to 25 letters, digits or _.';
const placeholders = ['user', 'target', 'count', 'uptime', 'title', 'game'];
const example = {
  name: 'example', on: true, roles: ['everyone'], cooldown: 15, userCooldown: 30, aliases: [],
  variants: ['Hi {user}! This is where your text goes.']
};

// A row is found as !name, because a message can have the same name as a command.
const columns = [
  { name: 'Command', of: r => [r.name, r.about], cell: r => el('span', {}, el('span', { class: 'command-name', text: '!' + r.name }), el('span', { class: 'about', text: r.about })) },
  { name: 'On', of: r => [r.name, r.on], cell: r => r.toggle() }
];

// Her own commands as a card, and the built-in ones as a drawer for each group.
export async function commandParts(page) {
  const [uses, custom] = await Promise.all([get('commands/uses'), get('commands/custom')]);
  const own = ownCommands(page, uses.counts);
  own.show(custom);
  page.on('customCommands', own.show);

  const tables = [own.table], builtIns = [];
  for (const group of groups) {
    const list = commands.value.filter(c => c.group === group);
    if (!list.length) continue;
    const shown = builtIn(page, group, list, uses.counts);
    tables.push(shown);
    builtIns.push(drawer(group === 'Laggieo' ? 'Just for you' : group === 'Everyone' ? 'For everyone' : 'For ' + group, null, shown.node));
  }
  tables.forEach(t => t.open(page.target));
  const parts = [own.node, ...builtIns];
  return { own: own.node, builtIns, rows: () => parts.flatMap(part => [...part.querySelectorAll('tbody > tr:not(.more)')]) };
}

function builtIn(page, group, list, uses) {
  const rows = table({
    label: 'Commands for ' + group, keyOf: r => '!' + r.name, columns, plain: true,
    details: r => details(page, list.find(c => c.name === r.name), uses[r.name] ?? 0)
  });
  const rowOf = command => {
    return {
      name: command.name, on: settings.value('commands.' + command.name + '.on'), about: command.help,
      toggle: () => option(page, 'commands.' + command.name + '.on', { name: '!' + command.name + ' on', bare: true })
    };
  };
  const show = () => rows.show(list.map(rowOf));
  for (const command of list) page.keep(settings.follow('commands.' + command.name, show));
  show();
  return rows;
}

function details(page, command, uses) {
  const path = 'commands.' + command.name + '.';
  const where = [command.liveOnly && 'only while live', command.youTube && 'also on YouTube', command.whisper && 'as a whisper'].filter(Boolean).join(', ');
  const wording = wordingFor(command.name).map(key => messageRow(page, key).node);
  return el('div', {},
    el('p', { class: 'help', text: (where ? 'Works ' + where + '. ' : '') + 'Used ' + plural(uses, 'time') + ' this month.' }),
    command.byPerson
      ? el('p', {}, 'You choose who may use this, person by person, on the ', el('a', { href: '#people', text: 'People' }), ' page.')
      : command.roleLocked
        ? el('p', { class: 'dim', text: 'Always yours alone.' })
        : option(page, path + 'roles', { name: 'Who can use it', help: 'You always can.' }),
    option(page, path + 'cooldown', { name: 'Wait between uses in chat', unit: 'seconds', help: 'Mods and Editors never wait.' }),
    option(page, path + 'userCooldown', { name: 'Wait for each viewer', unit: 'seconds' }),
    option(page, path + 'aliases', { name: 'Other names', control: tagControl({ placeholder: 'Add a name', prefix: '!', max: 26, clean: cleanName }) }),
    wording.length > 0 && el('h3', { text: 'Wording' }), wording);
}

function ownCommands(page, uses) {
  let list = [];
  const open = new Map();
  const none = empty('No commands of your own yet.', button('Add !' + example.name + ' as an example', () => save({ ...example }), { kind: 'quiet' }));
  const rows = table({ label: 'Your own commands', keyOf: r => '!' + r.name, columns, plain: true, details: r => editor(r.name) });

  const find = name => list.find(c => c.name === name);
  const save = async command => show(await post('commands/custom', command));

  function show(state) {
    list = state.commands;
    none.hidden = list.length > 0;
    rows.node.hidden = list.length === 0;
    rows.show(list.map(c => ({
      name: c.name, on: c.on, about: c.variants[0] ?? 'No text yet', toggle: () => toggle(c)
    })));
    for (const [name, refresh] of open) {
      const command = find(name);
      if (command) refresh(command);
      else open.delete(name);
    }
  }

  function toggle({ name, on }) {
    const made = field({ label: '!' + name + ' on', bare: true, control: switchControl(), save: value => save({ ...find(name), was: name, on: value }) });
    made.show(on);
    return made.node;
  }

  function editor(name) {
    const change = part => save({ ...find(name), was: name, ...part });
    const part = fieldsOf(change);
    const title = field({
      label: 'Name', control: textControl({ max: 26, check: nameProblem }),
      save: async typed => { const fresh = cleanName(typed); await change({ name: fresh }); rows.open('!' + fresh); }
    });
    const text = variants({ label: 'Text of !' + name, placeholders, max: 400, save: variants => change({ variants }) });
    const fields = [
      part('Who can use it', 'roles', roleControl(), { help: 'You always can.' }),
      part('Wait between uses in chat', 'cooldown', numberControl(cooldown), { help: 'Mods and Editors never wait.' }),
      part('Wait for each viewer', 'userCooldown', numberControl(cooldown)),
      part('Other names', 'aliases', tagControl({ placeholder: 'Add a name', prefix: '!', max: 26, clean: cleanName }))
    ];
    const refresh = command => {
      title.show(command.name);
      text.show(command.variants);
      fields.forEach(f => f.show(command));
    };
    open.set(name, refresh);
    refresh(find(name));
    return el('div', {}, el('p', { class: 'help', text: 'Used ' + plural(uses[name] ?? 0, 'time') + ' this month.' }), title.node, el('h3', { text: 'Text' }), text.node, fields.map(f => f.node), actions(
      button('Duplicate', async () => show(await post('commands/custom/duplicate', { name }))),
      button('Delete', async () => {
        if (await confirm({ title: 'Delete !' + name + '?', text: 'Undo brings it back until the bot restarts.', button: 'Delete', danger: true }))
          show(await post('commands/custom/delete', { name }));
      }, { kind: 'danger' })));
  }

  const name = el('input', { type: 'text', placeholder: 'Name', 'aria-label': 'Name of the new command', maxLength: 26, required: true, autocomplete: 'off', spellcheck: false });
  const text = el('input', { type: 'text', placeholder: 'What the bot answers', 'aria-label': 'What the bot answers', maxLength: 400, required: true, autocomplete: 'off' });
  const add = button('Add', async () => {
    const fresh = cleanName(name.value.trim()), problem = nameProblem(fresh);
    if (problem) throw new Error(problem);
    if (!text.value.trim()) throw new Error('Write what the bot answers first.');
    await save({ ...example, name: fresh, variants: [text.value] });
    name.value = text.value = '';
    form.hidden = true;
    more.hidden = false;
    rows.open('!' + fresh);
  }, { kind: 'main' });
  // Two boxes and no submit button, so the browser doesn’t submit on Enter.
  const form = el('form', { class: 'add-command actions', on: { keydown: e => { if (e.key === 'Enter' && e.target !== add) { e.preventDefault(); add.click(); } } } }, name, text, add);
  form.hidden = true;
  const more = button('Add a command', () => {
    form.hidden = false;
    more.hidden = true;
    name.focus();
  });
  const node = section('Your commands', none, rows.node, form, actions(more));
  node.dataset.target = 'your-commands';
  return { node, table: rows, show };
}
