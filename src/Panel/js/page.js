// Adding a page:
//  1. Make js/pages/timers.js with `export default async function (page) { ... }`.
//  2. Add { id, name, load } to the array in js/pages.js, in menu order. The icon is shapes[id] in dom.js.
//  3. Read your routes with get() and post() from api.js. A refusal is an Error whose message can be shown.
//  4. Put nodes in page.body, built with section(), option(page, 'focus.workMinutes'), table(), button() from parts.js.
//  5. option() saves, resets and follows changes by itself. Its name and help come from options.js.
//  6. page.on('focus', data => ...) runs when the bot pushes that name. page.watch(live, ...) follows a store topic.
//  7. page.everyMinute(run) and page.everySecond(run) are the only timers. They stop when the page isn't visible.
//  8. page.keep(stop) runs stop when she leaves the page. Pass page.watch, not topic.watch, and you rarely need it.
//  9. page.target is what a search result pointed at. Give that row data-target and the page scrolls to it.
// 10. Viewer counts and stats go in number(text) from format.js, so Hide numbers can blank them.

const listeners = new Map();

export function emit(name, data) {
  for (const run of [...listeners.get(name) ?? []]) run(data);
}

export class Page {
  stops = [];
  closed = false;

  constructor(body, target) {
    this.body = body;
    this.target = target;
  }

  keep(stop) {
    if (this.closed) stop();
    else this.stops.push(stop);
  }

  on(name, run) {
    if (!listeners.has(name)) listeners.set(name, new Set());
    listeners.get(name).add(run);
    this.keep(() => listeners.get(name).delete(run));
  }

  watch(topic, run) { this.keep(topic.watch(run)); }

  everyMinute(run) { return this.every(60000, run); }
  everySecond(run) { return this.every(1000, run); }

  // Returns a function that stops it early.
  every(period, run) {
    let timer;
    const follow = () => {
      clearInterval(timer);
      timer = undefined;
      if (document.hidden) return;
      run();
      timer = setInterval(run, period);
    };
    const stop = () => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', follow);
    };
    document.addEventListener('visibilitychange', follow);
    follow();
    this.keep(stop);
    return stop;
  }

  close() {
    this.closed = true;
    this.stops.forEach(stop => stop());
  }
}
