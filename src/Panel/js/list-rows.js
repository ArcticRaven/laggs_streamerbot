// Rows kept as one list option. editor(change, remove, item) returns { nodes, show(item) }.
import { el } from './dom.js';
import { table } from './parts.js';
import { settings } from './store.js';

export function listRows(page, path, { editor, sort, drawn, ...about }) {
  const open = new Map();
  const all = () => settings.value(path);
  const save = list => settings.set(path, list);
  const change = (id, part) => save(all().map((item, i) => i === id ? { ...item, ...part } : item));
  const rows = table({
    ...about, keyOf: r => r.id,
    details({ id }) {
      const made = editor(part => change(id, part), () => remove(id), all()[id]);
      open.set(id, made.show);
      made.show(all()[id]);
      return el('div', {}, made.nodes);
    }
  });
  function draw() {
    const list = all().map((item, id) => ({ id, ...item }));
    rows.show(sort ? list.sort(sort) : list);
  }
  function refresh() {
    for (const [id, show] of open) if (all()[id]) show(all()[id]); else open.delete(id);
  }
  // The ones after it move up a place, so the rows are made again and none stays open on the wrong one.
  async function remove(id) {
    await save(all().filter((_, i) => i !== id));
    open.clear();
    rows.show([]);
    draw();
  }
  async function add(item) {
    await save([...all(), item]);
    rows.open(all().length - 1);
  }
  page.keep(settings.watch(path, list => { drawn?.(list); draw(); refresh(); }));
  return { rows, change, add, refresh };
}
