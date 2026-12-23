import { get, panelAddress, post, setPassword } from '../api.js';
import { el, icon } from '../dom.js';
import { actions, anchor, button, confirm, drawer, field, fieldsOf, lookupControl, option, selectControl, switchControl, tagControl, textControl } from '../parts.js';
import { listRows } from '../list-rows.js';
import { lights, settings } from '../store.js';

const findCategory = text => get('info/categories?q=' + encodeURIComponent(text));
const typeChoices = blank => [['', blank], ...settings.value('general.streamTypes').map(t => [t, t])];

// A game that talks to the bot lists its commands here.
export const gameList = games => drawer('Games', null, games.map(g => el('div', {}, el('strong', { text: g.name }), el('p', { class: 'dim', text: g.description }),
  el('p', { text: g.commands.map(c => '!' + c).join(' ') }))));

export function check() {
  const lines = el('ul', { class: 'checks' });
  const run = button('Run the check', async () => {
    const found = await post('setup/check');
    lines.replaceChildren(...found.map(l => el('li', {}, el('span', { class: 'light ' + l.state }), el('div', {},
      el('strong', { text: l.name }), el('p', { class: 'dim', text: l.text })))));
  });
  return anchor('check', drawer('Is everything connected?', 'Checks Twitch, OBS and your alerts.', lines, actions(run)));
}

export const youTube = page => anchor('youtube', drawer('YouTube', null, option(page, 'youTube.mirrorTitle'), option(page, 'youTube.thank')));

export function streamTypes(page) {
  const list = el('div', { class: 'type-list' });
  const add = el('input', { type: 'text', placeholder: 'New type', 'aria-label': 'New stream type', maxLength: 30, autocomplete: 'off' });
  const save = types => settings.set('general.streamTypes', types);

  // Everything that uses the type follows, past streams too.
  async function rename(from, to) {
    await post('stream-types/rename', { from, to });
    await settings.load();
  }

  page.keep(settings.watch('general.streamTypes', types => list.replaceChildren(...types.map(type => {
    const name = field({ label: 'Stream type', bare: true, control: textControl({ max: 30, check: text => text ? null : 'Add a name.' }), save: to => rename(type, to) });
    name.show(type);
    return el('div', { class: 'removable' }, name.node, button('', () => save(settings.value('general.streamTypes').filter(t => t !== type)), { kind: 'plain', name: 'close', label: 'Remove ' + type }));
  }))));

  const put = button('Add type', async () => {
    const name = add.value.trim();
    if (!name) return;
    await save([...settings.value('general.streamTypes'), name]);
    add.value = '';
  });
  const types = el('div', { data: { target: 'general.streamTypes' } }, list,
    el('form', { class: 'add-row', on: { submit: e => { e.preventDefault(); put.click(); } } }, add, put));
  return drawer('Stream types', 'Group your streams to compare them in Stats.', types, typeRules(page));
}

export function setups(page) {
  const all = () => settings.value('setups');
  const list = listRows(page, 'setups', {
    label: 'Stream setups', plain: true, none: 'No setups yet.',
    columns: [
      { name: 'Name', cell: r => el('span', {}, el('span', { class: 'command-name', text: r.name }),
        el('span', { class: 'about', text: [r.title, r.category].filter(Boolean).join(', ') || 'No changes' })) }
    ],
    editor(change, remove) {
      const part = fieldsOf(change), types = selectControl([]);
      let name;
      const parts = [
        part('Name', 'name', textControl({ max: 25, check: text => /^\S+$/.test(text) ? null : 'Use a name without spaces.' }), { help: 'Used as !mode name' }),
        part('Title', 'title', textControl({ max: 140, placeholder: 'Keep current title' })),
        part('Category', 'category', lookupControl({ find: findCategory, placeholder: 'Keep current category', free: true }), { read: c => c.name, write: name => ({ name }) }),
        part('Tags', 'tags', tagControl({ placeholder: 'Keep current tags', max: 25, clean: t => t.replace(/^#/, '') })),
        part('Stream type', 'type', types)
      ];
      return {
        nodes: [...parts.map(p => p.node), actions(button('Delete this setup', async () => {
          if (await confirm({ title: 'Delete ' + name + '?', button: 'Delete', danger: true })) await remove();
        }, { kind: 'danger' }))],
        show(setup) {
          name = setup.name;
          types.offer(typeChoices('Keep current'));
          parts.forEach(p => p.show(setup));
        }
      };
    }
  });
  page.keep(settings.follow('general.streamTypes', list.refresh));
  const add = button('Add setup', () => {
    const names = all().map(s => s.name);
    let n = names.length + 1;
    while (names.includes('setup' + n)) n++;
    return list.add({ name: 'setup' + n, title: '', category: '', tags: [], type: '' });
  });
  return anchor('setups', drawer('Stream setups', 'Save a title, category and tags, then switch to them with !mode in chat.', list.rows.node, actions(add)));
}

function typeRules(page) {
  const list = el('div');
  const rules = () => settings.value('general.typeByCategory');
  const save = next => settings.set('general.typeByCategory', next);

  const draw = () => list.replaceChildren(...Object.entries(rules()).map(([category, type]) => {
    const made = field({ label: category, control: selectControl(settings.value('general.streamTypes').map(t => [t, t])), save: to => save({ ...rules(), [category]: to }) });
    made.show(type);
    const remove = button('', () => { const { [category]: gone, ...rest } = rules(); return save(rest); }, { kind: 'plain', name: 'close', label: 'Remove the rule for ' + category });
    return el('div', { class: 'removable' }, made.node, remove);
  }));
  page.keep(settings.watch('general.typeByCategory', draw));
  page.keep(settings.follow('general.streamTypes', draw));

  const add = field({
    label: 'Add a category', control: lookupControl({ find: findCategory, placeholder: 'Type to search', free: true }),
    save: async ({ name }) => {
      if (name) await save({ ...rules(), [name]: settings.value('general.streamTypes')[0] ?? '' });
      add.show({ name: '' });
    }
  });
  add.show({ name: '' });
  return el('div', { data: { target: 'general.typeByCategory' } }, el('h3', { text: 'Type from category' }),
    el('p', { class: 'help', text: 'Set the stream type based on your category.' }), list, add.node);
}

export function account(page) {
  const who = el('p', { class: 'help' });
  page.watch(lights, all => { who.textContent = all.botAccount.text; });
  page.keep(settings.watch('general.useBotAccount', on => { who.hidden = !on; }));
  return anchor('chat', drawer('Chat account', null, option(page, 'general.useBotAccount'), who, option(page, 'general.pollSeconds')));
}

export function panelPart(page) {
  const typed = el('input', { type: 'password', 'aria-label': 'New panel password', placeholder: 'New password', autocomplete: 'new-password', maxLength: 200 });
  const set = button('Turn on', async () => {
    await setPassword(typed.value);
    typed.value = '';
  });
  const clear = button('Turn off', () => post('password/clear'), { kind: 'quiet' });
  const state = el('p');
  page.keep(settings.watch('panel.passwordOn', on => {
    state.textContent = on ? 'A password is needed to open the panel.' : 'Require a password to open the panel.';
    set.lastChild.textContent = on ? 'Change password' : 'Turn on';
    clear.hidden = !on;
  }));
  const lock = el('div', { class: 'lock', data: { target: 'panel.passwordOn' } }, el('h3', {}, icon('lock'), 'Password lock'), state,
    el('form', { class: 'add-row', on: { submit: e => { e.preventDefault(); set.click(); } } }, typed, set, clear));
  return anchor('panel', drawer('This panel', null, option(page, 'panel.hideNumbers'), option(page, 'panel.clock24'), option(page, 'panel.dateLanguage'), lock,
    actions(el('a', { class: 'button', href: panelAddress(), target: '_blank', rel: 'noopener' }, icon('window'), 'Open in browser'))));
}

export function withWindows(startup) {
  const made = field({
    label: 'Open Streamer.bot when Windows starts', help: 'Starts minimized.', control: switchControl(),
    save: async on => made.show((await post('startup', { on })).on)
  });
  made.show(startup.on);
  return made.node;
}
