// Copies the report for whoever looks after the bot. below shows how that went.
import { get } from './api.js';
import { el, setText } from './dom.js';
import { button } from './parts.js';

export function reportButton(name) {
  const said = el('p', { class: 'help', role: 'status' });
  const text = el('textarea', { readOnly: true, rows: 8, hidden: true, 'aria-label': 'The report' });
  return {
    below: el('div', {}, said, text),
    button: button(name, async () => {
      text.value = (await get('report')).text;
      text.hidden = false;
      text.select();
      // OBS refuses the newer clipboard call in a dock.
      const copied = document.execCommand('copy');
      text.hidden = copied;
      setText(said, copied ? 'Copied. Paste it to whoever looks after the bot.' : 'It couldn’t be copied by itself. Press Ctrl+C to copy it.');
    })
  };
}
