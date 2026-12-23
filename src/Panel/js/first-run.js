import { el } from './dom.js';
import { button } from './parts.js';
import { settings } from './store.js';

// checks: the lines of setup/check that settle the step. Steps without any are ticked by her.
export const steps = [
  { id: 'twitch', name: 'Sign in to Twitch in Streamer.bot', text: 'You can also add a bot account.', checks: ['twitch', 'botAccount'] },
  { id: 'present', name: 'Turn on the viewer list', text: 'In Streamer.bot’s Twitch settings, set Present Viewers to Live Update, 1 minute.', checks: ['present'] },
  { id: 'obs', name: 'Connect OBS', text: 'Turn on the WebSocket server in OBS and add it in Streamer.bot under Stream Apps.', checks: ['obs'] },
  { id: 'dock', name: 'Add this panel to OBS' },
  { id: 'overlay', name: 'Add the alert overlay to OBS', text: 'Copy the address from the Alerts page.', checks: ['overlay'], link: ['alerts/overlay', 'Open Alerts'] },
  { id: 'account', name: 'Check Twitch permissions', checks: ['mods', 'deleting', 'shoutouts', 'followage', 'ads', 'blockedTerms'] },
  { id: 'editors', name: 'Add your editors', text: 'They can change your title, category and tags.', link: ['people', 'Open People'] },
  { id: 'commands', name: 'Fill in !discord, !socials and !schedule', link: ['says', 'Open What the bot says'] },
  { id: 'words', name: 'Look over the banned phrases', text: 'The filters are already set up and running.', link: ['moderation', 'Open Moderation'] },
  { id: 'nudges', name: 'Pick your mic and pop-up corner', text: 'So the bot can tell you when you’re muted.', link: ['settings/popups', 'Open Pop-ups'] },
  { id: 'windows', name: 'Open Streamer.bot with Windows', link: ['settings/restart', 'Open Restart'] },
  { id: 'oldBots', name: 'Turn off your old bots', text: 'So commands don’t get answered twice.' }
];

const done = () => settings.value('panel.firstSteps');

export const isDone = id => done().includes(id);
export const doneCount = () => steps.filter(s => isDone(s.id)).length;

export async function setDone(changes) {
  const next = steps.map(s => s.id).filter(id => changes[id] ?? isDone(id));
  if (next.join() !== done().join()) await settings.set('panel.firstSteps', next);
}

export function firstStepsLine() {
  const left = steps.length - doneCount();
  const node = el('section', { 'aria-label': 'First steps', hidden: left === 0 || settings.value('panel.firstStepsHidden') });
  const text = el('p', {}, el('a', { href: '#settings/firstrun', text: 'First steps' }));
  text.append(', ' + left + ' to go');
  node.append(el('div', { class: 'banner' }, text, button('', () => { settings.set('panel.firstStepsHidden', true); node.hidden = true; }, { kind: 'plain', name: 'close', label: 'Hide First steps' })));
  return node;
}
