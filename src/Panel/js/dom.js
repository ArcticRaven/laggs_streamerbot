// el('button', { class: 'quiet', text: 'Stop', on: { click: stop }, 'aria-label': 'Stop' }, child, ...)
// Text only ever goes in through textContent.
export function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [name, value] of Object.entries(props)) {
    if (value === undefined || value === null) continue;
    if (name === 'text') node.textContent = value;
    else if (name === 'class') node.className = value;
    else if (name === 'on') for (const [event, handle] of Object.entries(value)) node.addEventListener(event, handle);
    else if (name === 'data') Object.assign(node.dataset, value);
    else if (name.includes('-') || name === 'role' || name === 'for') node.setAttribute(name, value);
    else node[name] = value;
  }
  node.append(...children.flat().filter(c => c !== null && c !== undefined && c !== false));
  return node;
}

let ids = 0;
export const newId = () => 'x' + ++ids;

export function setText(node, text) {
  if (node.textContent !== text) node.textContent = text;
}

export const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

const shapes = {
  home: 'M2 8 8 2.5 14 8M4 7v6.5h8V7',
  people: 'M8 7.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5zM3 13.5c0-3 2-4 5-4s5 1 5 4',
  moderation: 'M8 2 13 4v4c0 3-2 5-5 6-3-1-5-3-5-6V4z',
  stats: 'M2.5 13.5h11M4.5 11V8M8 11V3M11.5 11V6',
  says: 'M2.5 3h11v8h-6l-3 2.5V11h-2z',
  alerts: 'M4 11V7a4 4 0 0 1 8 0v4l1.5 1.5h-11zM7 14.5h2',
  settings: 'M2 4.5h7M12 4.5h2M2 11.5h2M7 11.5h7M10.5 3v3M5.5 10v3',
  game: 'M8 2 14 8 8 14 2 8zM8 8v.1',
  menu: 'M2.5 4h11M2.5 8h11M2.5 12h11',
  undo: 'M6 3 2.5 6.5 6 10M2.5 6.500H9a4 4 0 0 1 0 8H7',
  reset: 'M3 8a5 5 0 1 0 1.7-3.800L3 6M3 2.500V6h3.5',
  window: 'M9.5 2.500h4v4M13.5 2.5 8 8M11.5 9v4.500h-9v-9H7',
  close: 'm4 4 8 8M12 4l-8 8',
  open: 'm6 4 4 4-4 4',
  drag: 'M6 4v.1M6 8v.1M6 12v.1M10 4v.1M10 8v.1M10 12v.1',
  lock: 'M4 7.500h8v6H4zM5.5 7.500V5a2.5 2.5 0 0 1 5 0v2.5'
};

export function svg(tag, props = {}, ...children) {
  const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [name, value] of Object.entries(props)) node.setAttribute(name, value);
  node.append(...children);
  return node;
}

export const icon = name => svg('svg', { viewBox: '0 0 16 16', class: 'icon', 'aria-hidden': 'true' }, svg('path', { d: shapes[name] ?? shapes.game }));

const motifs = {
  heart: 'M10 16.500C5 12.500 2.500 9.800 2.500 7A3.600 3.600 0 0 1 10 5.500 3.600 3.600 0 0 1 17.500 7c0 2.800-2.500 5.500-7.500 9.500z',
  star: 'M10 2.500l2.200 5 5.300.5-4 3.600 1.200 5.400L10 14.200 5.300 17l1.200-5.400-4-3.600 5.300-.5z'
};

// A few motifs embroider themselves after the words in a heading, then fade. Nothing stays behind.
export function cheer(heading, ...names) {
  const drawn = svg('svg', { viewBox: `0 0 ${names.length * 21} 20`, class: 'cheer', 'aria-hidden': 'true' },
    ...names.map((name, i) => svg('path', { d: motifs[name], pathLength: 1, transform: `translate(${i * 21})` })));
  heading.querySelector('.cheer')?.remove();
  heading.append(drawn);
  setTimeout(() => drawn.remove(), 1700);
}
