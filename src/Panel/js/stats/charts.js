// Small SVG charts. Widths are percentages, so nothing has to be drawn again when the dock changes size.
import { el, svg } from '../dom.js';
import { figures } from '../format.js';
import { elapsed, show } from './shared.js';

const percent = share => share * 100 + '%';

// A round step, so that the middle of the scale is a whole number of viewers.
function roundUp(number) {
  const size = 10 ** Math.floor(Math.log10(Math.max(1, number)));
  return [1, 2, 3, 4, 5, 6, 8, 10].find(n => n * size >= number) * size;
}

const plotTop = 12, plotHeight = 100, lane = 122, chartHeight = 146;

// Minutes the bot missed leave a gap in the line.
function linePath(viewers, top) {
  let path = '', drawing = false;
  viewers.forEach((value, minute) => {
    if (value !== null) path += drawing ? `L${minute} ${top - value}` : `M${minute} ${top - value}h0`;
    drawing = value !== null;
  });
  return path;
}

export function viewerChart({ viewers, markers, dips, peakMinute }) {
  const last = Math.max(1, viewers.length - 1);
  const half = roundUp(Math.max(...viewers) / 2), top = half * 2;
  const x = minute => percent(Math.min(1, minute / last)), y = value => plotTop + plotHeight * (1 - value / top);
  const hours = last <= 90 ? 30 : last <= 360 ? 60 : 120;
  const ticks = Array.from({ length: Math.floor(last / hours) + 1 }, (_, i) => i * hours);

  const cross = svg('line', { class: 'cross', y1: plotTop, y2: lane });
  const dot = svg('circle', { class: 'point', r: 4 });
  const chart = svg('svg', { class: 'chart', height: chartHeight, tabindex: 0, role: 'slider', 'aria-label': 'Viewers, minute by minute', 'aria-valuemin': 0, 'aria-valuemax': last },
    ...dips.map(d => svg('rect', { class: 'dip', x: x(d.minute), width: percent(d.minutes / last), y: plotTop, height: plotHeight })),
    ...[0, half, top].flatMap(value => [
      svg('line', { class: 'grid', x1: 0, x2: '100%', y1: y(value), y2: y(value) }),
      svg('text', { class: 'num', x: -6, y: y(value) + 4, 'text-anchor': 'end' }, value.toLocaleString())
    ]),
    svg('svg', { x: 0, y: plotTop, width: '100%', height: plotHeight, viewBox: `0 0 ${last} ${top}`, preserveAspectRatio: 'none', class: 'plot' },
      svg('path', { class: 'line', d: linePath(viewers, top) })),
    ...markers.map(m => svg('circle', { class: 'marker', cx: x(m.minute), cy: lane, r: 4 })),
    ...ticks.map(minute => svg('text', { x: x(minute), y: chartHeight - 4, 'text-anchor': minute === 0 ? 'start' : minute > last * .95 ? 'end' : 'middle' }, elapsed(minute))),
    cross, dot);

  const readout = el('p', { class: 'readout' });
  let at = peakMinute ?? 0;
  function point(minute) {
    at = Math.max(0, Math.min(last, minute));
    const value = viewers[at] ?? null;
    const near = Math.max(1, Math.round(last * 5 / (chart.clientWidth || 300)));
    const happened = markers.filter(m => Math.abs(m.minute - at) <= near).map(m => m.text);
    const text = (value === null ? 'nothing recorded' : show('count', value) + (value === 1 ? ' viewer' : ' viewers')) + (happened.length ? '. ' + happened.join('. ') : '');
    cross.setAttribute('x1', x(at));
    cross.setAttribute('x2', x(at));
    dot.setAttribute('cx', x(at));
    dot.setAttribute('cy', y(value ?? 0));
    dot.style.display = value === null ? 'none' : '';
    chart.setAttribute('aria-valuenow', at);
    chart.setAttribute('aria-valuetext', elapsed(at) + ', ' + text);
    readout.replaceChildren(el('strong', { text: elapsed(at) }), ' ', figures(text));
  }
  chart.addEventListener('pointermove', e => {
    const box = chart.getBoundingClientRect();
    point(Math.round((e.clientX - box.left) / box.width * last));
  });
  chart.addEventListener('keydown', e => {
    const to = { ArrowLeft: at - 1, ArrowRight: at + 1, PageUp: at + 10, PageDown: at - 10, Home: 0, End: last }[e.key];
    if (to === undefined) return;
    e.preventDefault();
    point(to);
  });
  point(at);
  return el('div', {}, readout, chart, el('p', { class: 'help', text: 'Point at the line to see any minute. Dots underneath are things that happened.' + (dips.length ? ' Shaded parts are dips.' : '') }));
}

// rows: [{ name, note, unit, spread, more }]. All rows share one scale, and every value is also written out.
export function ranges(rows, unit) {
  const low = Math.min(0, ...rows.map(r => r.spread.lowest)), high = Math.max(0, ...rows.map(r => r.spread.highest));
  const at = value => percent((value - low) / (high - low || 1));
  const wide = (from, to) => percent((to - from) / (high - low || 1));
  return el('div', { class: 'ranges' },
    rows.map(({ name, note, spread, more }) => el('div', { class: 'range' },
      el('div', { class: 'range-head' }, el('span', {}, name, ' ', el('span', { class: 'dim' }, figures(note))), el('strong', {}, figures(show(unit, spread.typical)))),
      svg('svg', { height: 18, 'aria-hidden': 'true' },
        svg('line', { class: 'grid', x1: at(0), x2: at(0), y1: 0, y2: 18 }),
        svg('line', { class: 'extremes', x1: at(spread.lowest), x2: at(spread.highest), y1: 9, y2: 9 }),
        svg('rect', { class: 'usual', x: at(spread.usualFrom), width: wide(spread.usualFrom, spread.usualTo), y: 4, height: 10, rx: 3 }),
        svg('circle', { class: 'point', cx: at(spread.typical), cy: 9, r: 5 })),
      el('p', { class: 'help' }, figures(`Usually ${show(unit, spread.usualFrom)} to ${show(unit, spread.usualTo)}. Lowest ${show(unit, spread.lowest)}, highest ${show(unit, spread.highest)}.`)),
      more)),
    el('p', { class: 'help', text: 'The dot is the typical value, the bar is the usual range and the thin line runs from lowest to highest.' }));
}

export function goalBar(share, reached) {
  const bar = svg('svg', { class: 'goal-bar' + (reached ? ' reached' : ''), height: 8, 'aria-hidden': 'true' }, svg('rect', { class: 'track', width: '100%', height: 8, rx: 4 }));
  if (share > 0) bar.append(svg('rect', { class: 'fill', width: percent(share), height: 8, rx: 4 }));
  return bar;
}

export const days = ['monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday', 'sunday'];
const dayTop = 18, hourHeight = 11, dayMinutes = 1440;

// A stream that runs past midnight continues at the top of the next day.
function pieces(stream) {
  const day = days.indexOf(stream.day), end = stream.startMinute + stream.lengthMinutes;
  const first = { day, from: stream.startMinute, to: Math.min(end, dayMinutes) };
  return end > dayMinutes ? [first, { day: (day + 1) % 7, from: 0, to: end - dayMinutes }] : [first];
}

// add(day, minute) runs for a click on free time, open(index) for a click on a planned stream.
export function weekGrid({ hourName, nameOf, add, open }) {
  const y = minute => dayTop + minute / 60 * hourHeight, height = y(dayMinutes) + 2;
  const blocks = svg('g'), hover = svg('rect', { class: 'hover', width: percent(1 / 7), height: hourHeight });
  hover.style.display = 'none';
  const grid = svg('svg', { class: 'chart week', height, role: 'img', 'aria-label': 'Your week. The same streams are in the list under it.' },
    ...days.map((day, i) => svg('text', { x: percent((i + .5) / 7), y: 11, 'text-anchor': 'middle' }, day[0].toUpperCase() + day.slice(1, 3))),
    ...[0, 6, 12, 18, 24].flatMap(hour => [
      svg('line', { class: 'grid', x1: 0, x2: '100%', y1: y(hour * 60), y2: y(hour * 60) }),
      svg('text', { x: -5, y: y(hour * 60) + 4, 'text-anchor': 'end' }, hourName(hour % 24))
    ]),
    ...Array.from({ length: 8 }, (_, i) => svg('line', { class: 'grid', x1: percent(i / 7), x2: percent(i / 7), y1: dayTop, y2: y(dayMinutes) })),
    hover, blocks);

  const slot = e => {
    const box = grid.getBoundingClientRect(), hour = Math.floor((e.clientY - box.top - dayTop) / hourHeight);
    if (hour < 0 || hour > 23) return null;
    return { day: Math.max(0, Math.min(6, Math.floor((e.clientX - box.left) / box.width * 7))), hour };
  };
  grid.addEventListener('pointermove', e => {
    const at = slot(e);
    hover.style.display = at && !blocks.contains(e.target) ? '' : 'none';
    if (!at) return;
    hover.setAttribute('x', percent(at.day / 7));
    hover.setAttribute('y', y(at.hour * 60));
  });
  grid.addEventListener('pointerleave', () => { hover.style.display = 'none'; });
  grid.addEventListener('click', e => {
    const at = slot(e);
    if (at && !blocks.contains(e.target)) add(days[at.day], at.hour * 60);
  });

  return {
    node: grid,
    show(plan) {
      blocks.replaceChildren(...plan.flatMap((stream, index) => pieces(stream).map(({ day, from, to }) => {
        const block = svg('rect', { class: 'planned', x: percent((day + .04) / 7), width: percent(.92 / 7), y: y(from) + 1, height: Math.max(3, y(to) - y(from) - 2), rx: 3 },
          svg('title', {}, nameOf(stream)));
        block.addEventListener('click', () => open(index));
        return block;
      })));
    }
  };
}
