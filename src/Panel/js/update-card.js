// The card about a new version, on Home and on Updates and backup.
import { post } from './api.js';
import { el } from './dom.js';
import { actions, button, confirm } from './parts.js';
import { reportButton } from './report.js';
import { live, updates } from './store.js';

const steps = { downloading: 'Downloading', checking: 'Checking the download', unpacking: 'Unpacking', copying: 'Saving a copy of your data', switching: 'Switching over' };

export const restart = (text, path, look) => button(text, async () => {
  if (live.value.isLive && !await confirm({ title: 'Restart now?', text: 'Chat commands pause for a few seconds.', button: 'Restart' })) return;
  await post(path);
}, look);

// With always it also shows a version she put off or skipped.
export function updateCard(page, { always = false } = {}) {
  const node = el('section', { class: 'update', 'aria-label': 'Update' });
  const report = reportButton('Copy report');
  page.watch(updates, ({ available, afterStream, live: isLive, step, percent, problem, result }) => {
    const card = available && (always || !available.later && !available.skipped);
    node.hidden = !card && !step && !result && !(always && problem);
    if (step) {
      node.replaceChildren(...[
        el('p', { role: 'status', text: steps[step] + (step === 'downloading' ? ', ' + percent + '%' : '') }),
        step === 'downloading' && el('progress', { max: 100, value: percent, 'aria-label': 'Download' })
      ].filter(Boolean));
      return;
    }
    node.replaceChildren(...[
      result && el('p', { class: result.kind === 'failed' ? 'error' : '', text: result.text }),
      ...result?.kind === 'failed' ? [actions(report.button), report.below] : [],
      card && el('h2', { text: 'Version ' + available.version + ' is ready' }),
      card && available.skipped && el('p', { class: 'dim', text: 'You skipped this version.' }),
      card && el('ul', { class: 'notes' }, (available.notes ?? []).map(text => el('li', { text }))),
      problem && el('p', { class: 'error', text: problem }),
      card && afterStream && el('p', { text: 'It installs by itself two minutes after the stream ends.' }),
      card && actions(...[
        !afterStream && button(isLive ? 'Install after stream' : 'Update now', () => post('updates/install'), { kind: 'main' }),
        (afterStream || !available.later && !available.skipped) && button(afterStream ? 'Not today' : 'Later', () => post('updates/later')),
        !available.skipped && button('Skip this version', () => post('updates/skip'), { kind: 'quiet' })
      ].filter(Boolean))
    ].filter(Boolean));
  });
  return node;
}
