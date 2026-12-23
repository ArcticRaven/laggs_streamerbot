import { post } from '../api.js';
import { el, newId, setText } from '../dom.js';
import { doneCount, isDone, setDone, steps } from '../first-run.js';
import { actions, button } from '../parts.js';

// What goes in the First steps drawer. It looks at what is connected as soon as it opens.
export function firstSteps() {
  const progress = el('p', { role: 'status' });
  const count = () => setText(progress, doneCount() === steps.length ? 'All done.' : doneCount() + ' of ' + steps.length + ' done');
  const rows = steps.map(step => step.checks ? checkedRow(step) : tickedRow(step, count));
  const run = button('Check again', check);

  async function check() {
    setText(progress, 'Looking at what is connected');
    try {
      const found = new Map((await post('setup/check')).map(line => [line.id, line]));
      const seen = {};
      for (const row of rows) if (row.show?.(found)) seen[row.id] = true;
      await setDone(seen);
    } finally { count(); }
  }

  count();
  run.click();
  return [el('p', { class: 'help', text: 'The bot ticks what it can see by itself. The rest is for you to tick.' }), progress,
    el('ul', { class: 'checks first-steps' }, rows.map(r => r.node)), actions(run)];
}

const link = step => step.link && el('p', {}, el('a', { href: '#' + step.link[0], text: step.link[1] }));

function tickedRow(step, changed) {
  const box = el('input', { type: 'checkbox', id: newId(), checked: isDone(step.id), on: { change: async () => { await setDone({ [step.id]: box.checked }); changed(); } } });
  return { node: el('li', {}, box, el('div', {}, el('label', { for: box.id }, el('strong', { text: step.name })), step.text && el('p', { class: 'dim', text: step.text }), link(step))) };
}

function checkedRow(step) {
  const light = el('span', { class: 'light' + (isDone(step.id) ? ' good' : '') }), said = el('span', { class: 'sr' });
  const text = el('div', { class: 'dim' }, step.text && el('p', { text: step.text }));
  return {
    id: step.id,
    node: el('li', {}, light, el('div', {}, el('strong', { text: step.name }), said, text, link(step))),
    show(found) {
      const lines = step.checks.map(id => found.get(id)).filter(Boolean);
      const done = lines.length === step.checks.length && lines.every(l => l.state !== 'warn');
      light.className = 'light ' + (done ? 'good' : 'warn');
      setText(said, done ? ', done' : ', not done yet');
      text.replaceChildren(...lines.length ? lines.map(l => el('p', { text: step.checks.length > 1 ? l.name + ': ' + l.text : l.text })) : [el('p', { text: 'This waits until you’re signed in to Twitch.' })]);
      return done;
    }
  };
}
