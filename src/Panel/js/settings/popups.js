import { get, post } from '../api.js';
import { el, setText } from '../dom.js';
import { actions, anchor, button, drawer, option, selectControl, switchControl } from '../parts.js';
import { lights, settings } from '../store.js';

export function focusPart(page) {
  return anchor('focus', drawer('Focus timer', null, ['workMinutes', 'breakMinutes', 'rounds', 'pingJoined', 'pauseReminders', 'clearTasksOnStream'].map(o => option(page, 'focus.' + o))));
}

export function popupPart(page) {
  const row = (path, ...more) => el('div', {}, option(page, 'nudges.' + path), more.length > 0 && el('div', { class: 'nested' }, more.map(m => option(page, 'nudges.' + m))));
  return anchor('popups', drawer('Pop-ups for you', 'Little reminders only you see.',
    row('sameTitle'), row('staleInfo', 'staleHours'), row('ads', 'adMinutes'), row('break', 'breakAfterMinutes', 'breakRepeatMinutes'),
    mic(page), row('raid'), row('followBots'), row('repeatOffender'), option(page, 'nudges.minGapMinutes'),
    el('h3', { text: 'Where they show' }), ['corner', 'screen', 'sizePercent', 'seconds'].map(o => option(page, 'popups.' + o)),
    actions(button('Show a test pop-up', () => post('popups/test')))));
}

function mic(page) {
  const source = selectControl([]), toggle = switchControl();
  const why = el('p', { class: 'help', role: 'status' });
  let sources, problem, connected;
  const node = el('div', {}, option(page, 'nudges.micMuted', { control: toggle }), why,
    el('div', { class: 'nested' }, option(page, 'nudges.micSource', { control: source }), option(page, 'nudges.micSeconds')));

  function draw() {
    const picked = settings.value('nudges.micSource'), names = sources ?? [];
    source.offer([['', 'Pick your mic'], ...[...new Set([picked, ...names])].filter(Boolean).map(n => [n, n])]);
    source.write(picked);
    source.input.disabled = !sources;
    toggle.input.disabled = !connected || !picked;
    setText(why, !connected ? 'Connect OBS in Streamer.bot to use this one.' : problem ?? (!sources ? '' : !names.length ? 'OBS has no mic in it yet.' : picked ? '' : 'Pick your mic below to turn this on.'));
    why.hidden = !why.textContent;
  }
  async function read() {
    sources = problem = undefined;
    draw();
    if (!connected) return;
    try {
      const found = await get('nudges/mics');
      connected = found.connected;
      if (connected) sources = found.inputs;
    } catch (e) { problem = e.message; }
    draw();
  }
  page.watch(lights, ({ obs }) => {
    if (connected === (obs.state === 'good')) return;
    connected = obs.state === 'good';
    read();
  });
  page.keep(settings.follow('nudges.micSource', draw));
  return node;
}
