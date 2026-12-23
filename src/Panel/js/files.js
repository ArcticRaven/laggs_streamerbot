import { el } from './dom.js';
import { button } from './parts.js';

// Asks for a file and hands it to take(file). A refusal is shown the way button() shows it.
export function fileButton(text, accept, take) {
  const input = el('input', { type: 'file', accept });
  const open = el('button', { type: 'button', text, on: { click: () => { input.value = ''; input.click(); } } });
  const work = button('', async () => {
    open.disabled = true;
    try { await take(input.files[0]); }
    finally { open.disabled = false; }
  });
  work.hidden = true;
  input.addEventListener('change', () => { if (input.files.length) work.click(); });
  return el('span', {}, open, work);
}
