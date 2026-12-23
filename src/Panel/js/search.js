// The box at the top of every page: finds any option, message or command and goes to it.
import { el, newId } from './dom.js';
import { commands, customCommands, messages, settings } from './store.js';
import { describe, optionPaths } from './options.js';
import { pages, places } from './pages.js';

const most = 30;

function everything() {
  const found = [];
  const pageNames = Object.fromEntries(pages.map(p => [p.id, p.name]));
  const add = (page, target, name, more, words) => {
    if (pageNames[page]) found.push({ page, target, name, more, words: (name + ' ' + words).toLowerCase() });
  };
  for (const { id, name } of pages) add(id, null, name, 'Page', '');
  for (const [page, part, name, words] of places) add(page, part, name, pageNames[page], words);
  for (const path of optionPaths) {
    const about = describe(path);
    if (settings.has(path)) add(about.page, path, about.name, pageNames[about.page], about.help);
  }
  for (const command of commands.value) {
    const aliases = settings.value('commands.' + command.name + '.aliases');
    add('says', '!' + command.name, '!' + command.name, 'Command', aliases.join(' ') + ' ' + command.help);
  }
  for (const { name, aliases, variants } of customCommands.value.commands)
    add('says', '!' + name, '!' + name, 'Command', [...aliases, ...variants].join(' '));
  for (const message of messages.items.values())
    add('says', message.key, message.name, 'Message', message.group + ' ' + message.variants.join(' '));
  return found;
}

export function searchBox(go) {
  let results = [], at = 0;
  const listId = newId();
  const list = el('ul', { id: listId, class: 'results', role: 'listbox', 'aria-label': 'Search results', hidden: true });
  const input = el('input', {
    type: 'search', placeholder: 'Search the panel', 'aria-label': 'Search the panel', autocomplete: 'off', spellcheck: false,
    role: 'combobox', 'aria-expanded': 'false', 'aria-controls': listId, 'aria-autocomplete': 'list'
  });

  function close() {
    list.hidden = true;
    input.setAttribute('aria-expanded', 'false');
    input.removeAttribute('aria-activedescendant');
  }

  function mark(index) {
    at = index;
    [...list.children].forEach((row, i) => row.setAttribute('aria-selected', String(i === at)));
    const row = list.children[at];
    row.scrollIntoView({ block: 'nearest' });
    input.setAttribute('aria-activedescendant', row.id);
  }

  function pick(result) {
    input.value = '';
    close();
    go(result.page, result.target);
  }

  function find() {
    const words = input.value.toLowerCase().split(/\s+/).filter(Boolean);
    if (!words.length) return close();
    const typed = words.join(' ');
    results = everything().filter(r => words.every(w => r.words.includes(w)))
      .sort((a, b) => b.name.toLowerCase().includes(typed) - a.name.toLowerCase().includes(typed)).slice(0, most);
    list.replaceChildren(...results.map(r => el('li', { role: 'option', id: newId(), on: { mousedown: e => { e.preventDefault(); pick(r); } } },
      el('span', { text: r.name }), el('span', { class: 'dim', text: r.more }))));
    if (!results.length) list.append(el('li', { class: 'dim', text: 'Nothing matches' }));
    list.hidden = false;
    input.setAttribute('aria-expanded', 'true');
    if (results.length) mark(0);
  }

  input.addEventListener('input', find);
  input.addEventListener('blur', close);
  input.addEventListener('keydown', e => {
    if (e.key === 'Escape') { input.value = ''; close(); }
    if (list.hidden || !results.length) return;
    if (e.key === 'ArrowDown') { e.preventDefault(); mark((at + 1) % results.length); }
    if (e.key === 'ArrowUp') { e.preventDefault(); mark((at + results.length - 1) % results.length); }
    if (e.key === 'Enter') pick(results[at]);
  });
  return el('div', { class: 'search' }, input, list);
}
