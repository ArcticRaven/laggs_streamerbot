// A row with a name, a short line and one control, that opens to show the rest. build() runs the first time it opens.
import { el, icon, setText } from './dom.js';

export function fold({ name, control, build }) {
  const more = el('div', { class: 'message-editor', hidden: true });
  const opener = el('button', { type: 'button', class: 'opener', 'aria-expanded': 'false', on: { click: flip } }, icon('open'), el('span', { text: name }));
  const line = el('span', { class: 'line' });
  const node = el('div', { class: 'message' }, el('div', { class: 'message-head' }, opener, line, control), more);

  function flip() {
    if (!more.firstChild) more.append(...build());
    more.hidden = !more.hidden;
    opener.setAttribute('aria-expanded', String(!more.hidden));
    node.classList.toggle('opened', !more.hidden);
  }
  return {
    node,
    say(text, on = true) { setText(line, text); node.classList.toggle('silent', !on); },
    open() { if (more.hidden) flip(); }
  };
}
