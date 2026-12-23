import { get, post, upload } from '../api.js';
import { el, setText } from '../dom.js';
import { actions, anchor, button, confirm, drawer, empty, field, fieldsOf, group, keyed, lookupControl, numberControl, option, selectControl, switchControl, textControl } from '../parts.js';
import { choiceName } from '../options.js';
import { lights, messages, settings } from '../store.js';
import { messageEditor } from '../wording.js';
import { fold } from '../fold.js';
import { listRows } from '../list-rows.js';
import { fileButton } from '../files.js';

const types = { follow: 'Follow', sub: 'Sub', resub: 'Resub', gift: 'Gift sub', giftBomb: 'Gift bomb', bits: 'Bits', raid: 'Raid', redeem: 'Redeem' };
// Only these come with a number.
const smallest = { resub: 'months', giftBomb: 'subs', bits: 'bits', raid: 'viewers' };
const positions = [
  ['top', 'Top'], ['topLeft', 'Top left'], ['topRight', 'Top right'], ['center', 'Middle'],
  ['bottom', 'Bottom'], ['bottomLeft', 'Bottom left'], ['bottomRight', 'Bottom right']
];
const accept = '.png,.gif,.webp,.webm';
const biggest = 25 * 1024 * 1024;

export default async function (page) {
  const [state, images, fonts] = await Promise.all([get('alerts'), get('alerts/images'), get('alerts/fonts')]);
  const pictures = library(images);
  const shown = overlay(page, state);
  page.body.append(shown.note, alertTypes(page, pictures, drawable(fonts)), group(null, shown.node, pictureSection(pictures), redeems(page), scenes(page)));
}

function overlay(page, first) {
  const address = el('input', { type: 'text', readOnly: true, value: first.address, 'aria-label': 'Overlay address', on: { focus: () => address.select() } });
  const note = el('p', { class: 'overlay-state', role: 'status' }, el('span', { class: 'light warn' }), el('span', { text: 'OBS doesn’t have the overlay open, so alerts can’t show yet.' }));
  const said = el('p', { class: 'dim', role: 'status' });
  const copied = el('p', { class: 'saved', role: 'status' });
  const copy = button('Copy', () => {
    address.select();
    // OBS refuses the newer clipboard call in a dock.
    if (!document.execCommand('copy')) throw new Error('Press Ctrl and C to copy it.');
    setText(copied, 'Copied');
  });
  const show = ({ open }) => {
    note.hidden = open;
    setText(said, open ? 'OBS has the overlay open.' : 'OBS doesn’t have it open yet.');
  };
  show(first);
  page.on('overlay', show);
  const node = drawer('Show alerts in OBS', 'In OBS, add a Browser source that is as big as your canvas and paste this address in it. Alerts show one at a time. When more than 10 wait, the rest share one card.',
    el('div', { class: 'add-row' }, address, copy), copied, said);
  node.dataset.target = 'overlay';
  return { note, node };
}

// The pictures on disk, for the section below and for the picker of every alert.
function library(first) {
  let all = first;
  const watchers = [];
  const took = next => { all = next; watchers.forEach(run => run(all)); };
  return {
    get all() { return all; },
    watch(run) { watchers.push(run); run(all); },
    async add(file) {
      if (file.size > biggest) throw new Error('That file is too big. The limit is 25 MB.');
      const { name, images } = await upload('alerts/images?name=' + encodeURIComponent(file.name), file);
      took(images);
      return name;
    },
    async remove(name) { took(await post('alerts/images/delete', { name })); }
  };
}

const thumb = ({ url, video }) => video
  ? el('video', { src: url, muted: true, preload: 'metadata', class: 'thumb' })
  : el('img', { src: url, alt: '', loading: 'lazy', class: 'thumb' });

function alertTypes(page, pictures, fonts) {
  const rows = Object.entries(types).map(([id, name]) => {
    const path = 'alerts.' + id + '.', key = 'alert' + id[0].toUpperCase() + id.slice(1);
    const row = fold({ name, control: option(page, path + 'on', { bare: true }), build: () => build(id, path, key) });
    const say = () => row.say(messages.items.get(key).variants[0] ?? 'No text', settings.value(path + 'on'));
    page.keep(messages.watch(key, say));
    page.keep(settings.follow(path + 'on', say));
    if (page.target?.startsWith(path)) row.open();
    return row.node;
  });

  function build(id, path, key) {
    const color = el('input', { type: 'color' });
    return [
      messageEditor(page, key),
      el('div', {}, picturePicker(page, path + 'image', pictures),
        option(page, path + 'seconds', { name: 'On screen for' }),
        option(page, path + 'position', { name: 'Position', control: selectControl(positions) }),
        fontPicker(page, path + 'font', fonts),
        option(page, path + 'textSize', { name: 'Text size' }),
        option(page, path + 'color', {
          name: 'Text color',
          control: { node: color, input: color, read: () => color.value, write: value => { color.value = value; }, onSave: run => color.addEventListener('change', run) }
        }),
        smallest[id] && option(page, path + 'minimum', { name: 'Only from', unit: smallest[id] + ' up' })),
      actions(button('Test in OBS', () => post('alerts/test', { type: id })))
    ];
  }
  return el('section', { 'aria-label': 'Alerts' }, rows);
}

// Windows lists some fonts that a browser can't draw. Those come out the same as the font behind them.
function drawable(fonts) {
  const pen = document.createElement('canvas').getContext('2d');
  const width = font => { pen.font = '40px ' + font; return pen.measureText('Thank you so much 123 WMil').width; };
  const behind = ['monospace', 'serif'].map(name => [name, width(name)]);
  return fonts.filter(f => behind.some(([name, plain]) => width(JSON.stringify(f) + ', ' + name) !== plain));
}

function fontPicker(page, path, fonts) {
  const control = selectControl([]);
  const sample = el('p', { class: 'font-sample', text: 'Thank you so much!' });
  const node = option(page, path, { name: 'Font', control });
  page.keep(settings.watch(path, () => {
    const picked = settings.value(path);
    control.offer([['', 'Laggieo’s handwriting'], ...(picked && !fonts.includes(picked) ? [[picked, picked + ' (missing)']] : []), ...fonts.map(f => [f, f])]);
    control.write(picked);
    sample.style.fontFamily = picked ? JSON.stringify(picked) + ', Laggieo' : '';
    sample.style.fontWeight = picked ? 700 : 400;
  }));
  return el('div', { class: 'font-pick' }, node, sample);
}

function picturePicker(page, path, pictures) {
  const control = selectControl([]);
  const shown = el('div');
  const node = option(page, path, { name: 'Picture', control });
  const draw = () => {
    const picked = settings.value(path), found = pictures.all.find(p => p.name === picked);
    control.offer([['', 'No picture'], ...(picked && !found ? [[picked, picked + ' (missing)']] : []), ...pictures.all.map(p => [p.name, p.name])]);
    control.write(picked);
    shown.replaceChildren(...found ? [thumb(found)] : []);
  };
  pictures.watch(draw);
  page.keep(settings.follow(path, draw));
  return el('div', {}, node, shown, actions(fileButton('Add a picture', accept, async file => settings.set(path, await pictures.add(file)))));
}

function pictureSection(pictures) {
  const list = el('ul', { class: 'pictures' }), nothing = empty('No pictures yet.');
  const draw = keyed(list, p => p.name, p => ({
    node: el('li', {}, thumb(p), el('span', { class: 'picture-name', text: p.name }),
      el('span', { class: 'dim', text: p.bytes < 1048576 ? Math.ceil(p.bytes / 1024) + ' KB' : (p.bytes / 1048576).toFixed(1) + ' MB' }),
      button('', async () => {
        if (await confirm({ title: 'Delete ' + p.name + '?', text: 'This can’t be undone.', button: 'Delete', danger: true })) await pictures.remove(p.name);
      }, { kind: 'plain', name: 'close', label: 'Delete ' + p.name }))
  }));
  pictures.watch(all => { draw(all); nothing.hidden = all.length > 0; });
  return anchor('pictures', drawer('Pictures', 'PNG, GIF, WebP, or WebM video without a sound track. 25 MB at most.', list, nothing, actions(fileButton('Add a picture', accept, file => pictures.add(file)))));
}

function ruleList(page, path, { columns, add, blank, editor, ...about }) {
  const toggle = ({ id, on }) => {
    const made = field({ label: 'Rule ' + (id + 1) + ' on', bare: true, control: switchControl(), save: value => list.change(id, { on: value }) });
    made.show(on);
    return made.node;
  };
  const list = listRows(page, path, {
    ...about,
    columns: [columns[0], { name: 'On', of: r => r.on, cell: toggle }, ...columns.slice(1)],
    editor(change, remove) {
      const { nodes, show } = editor(change);
      return { nodes: [...nodes, actions(button('Delete this rule', remove, { kind: 'danger' }))], show };
    }
  });
  return { node: el('div', {}, list.rows.node, actions(button(add, () => list.add(blank)))), refresh: list.refresh };
}

const notConnected = (page, light, text) => {
  const note = el('p', { class: 'dim', text });
  page.watch(lights, all => { note.hidden = all[light].state === 'good'; });
  return note;
};

const textHelp = {
  message: '{user} and {reward} are filled in. Leave it empty to use the text of the Redeem alert.',
  alert: '{user} and {reward} are filled in. Leave it empty to use the text of the Redeem alert.',
  popup: '{user}, {reward} and {input} are filled in. {input} is what they typed. Leave it empty to use the text of the Redeem alert.'
};

function redeems(page) {
  let rewards;
  // Asked once per visit. Twitch's own list changes rarely.
  const find = async text => {
    rewards ??= await get('redeems/rewards');
    const typed = text.toLowerCase();
    return rewards.filter(r => r.title.toLowerCase().includes(typed)).slice(0, 20).map(r => ({ name: r.title }));
  };
  const rules = ruleList(page, 'redeems', {
    label: 'Channel point redeems', none: 'No redeems yet.', add: 'Add a redeem', blank: { on: true, reward: '', action: 'message', text: '' },
    columns: [
      { name: 'Reward', of: r => r.reward, cell: r => r.reward || 'No reward picked' },
      { name: 'What happens', of: r => r.action, cell: r => choiceName(r.action) },
      { name: 'Text', of: r => [r.action, r.text], cell: r => r.action === 'break' ? '' : r.text }
    ],
    editor(change) {
      const part = fieldsOf(change);
      const text = field({
        label: 'Text', help: ' ', save: value => change({ text: value }),
        control: textControl({ max: 400, check: t => /^[/.]/.test(t) ? 'A message can’t start with / or a dot.' : null })
      });
      const help = text.node.querySelector('.help');
      const parts = [
        part('Reward', 'reward', lookupControl({ find, placeholder: 'Its title on Twitch', free: true }), { read: r => r.name, write: name => ({ name }) }),
        part('What happens', 'action', selectControl(settings.choices('redeems.*.action').map(c => [c, choiceName(c)])))
      ];
      return {
        nodes: [...parts.map(p => p.node), text.node],
        show(rule) {
          parts.forEach(p => p.show(rule));
          text.show(rule.text);
          text.node.hidden = rule.action === 'break';
          setText(help, textHelp[rule.action] ?? '');
        }
      };
    }
  });
  return anchor('redeems', drawer('Channel point rewards', 'Pick a reward you made on Twitch and what the bot does with it.',
    notConnected(page, 'twitch', 'Connect Twitch to list your rewards.'), rules.node));
}

function scenes(page) {
  let names = [], connected;
  const problem = el('p', { class: 'error', role: 'alert' });
  const rules = ruleList(page, 'scenes', {
    label: 'Scene rules', none: 'No scene rules yet.', add: 'Add a rule', blank: { on: true, when: 'focusBreak', scene: '', minutes: 10 },
    columns: [
      { name: 'When', of: r => [r.when, r.minutes], cell: r => r.when === 'sceneLive' ? 'A scene is on for ' + r.minutes + ' min' : choiceName(r.when) },
      { name: 'Then', of: r => r.when, cell: r => r.when === 'sceneLive' ? 'Nudge me' : 'Switch scene' },
      { name: 'Scene', of: r => r.scene, cell: r => r.scene || el('span', { class: 'dim', text: 'None picked' }) }
    ],
    editor(change) {
      const part = fieldsOf(change), scene = selectControl([]);
      const when = part('When', 'when', selectControl(settings.choices('scenes.*.when').map(c => [c, choiceName(c)])));
      const which = part('Scene', 'scene', scene);
      const minutes = part('Nudge me after', 'minutes', numberControl({ ...settings.limit('scenes.*.minutes'), unit: 'minutes' }));
      return {
        nodes: [when.node, which.node, minutes.node],
        show(rule) {
          scene.offer([['', 'Pick a scene'], ...[...new Set([rule.scene, ...names])].filter(Boolean).map(n => [n, n])]);
          scene.input.disabled = !connected;
          [when, which, minutes].forEach(p => p.show(rule));
          minutes.node.hidden = rule.when !== 'sceneLive';
        }
      };
    }
  });
  page.watch(lights, async ({ obs }) => {
    if (connected === (obs.state === 'good')) return;
    connected = obs.state === 'good';
    setText(problem, '');
    if (connected) try { names = await get('scenes'); } catch (e) { setText(problem, e.message); }
    rules.refresh();
  });
  return anchor('scenes', drawer('Scenes', 'Switch by themselves, or remind you.',
    notConnected(page, 'obs', 'Connect OBS to list your scenes.'), problem, rules.node));
}
