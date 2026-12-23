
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
