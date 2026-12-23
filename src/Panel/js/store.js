// What the bot told us, kept current by its event stream. Watchers run only when their value really changed.
import { get, post } from './api.js';
import { same } from './dom.js';

class Topic {
  value = null;
  watchers = new Set();

  set(value) {
    if (same(value, this.value)) return;
    this.value = value;
    for (const run of [...this.watchers]) run(value);
  }

  // Runs now and on every change. Returns a function that stops it.
  watch(run) {
    this.watchers.add(run);
    if (this.value !== null) run(this.value);
    return () => this.watchers.delete(run);
  }
}

export const live = new Topic();
export const chat = new Topic();
export const popups = new Topic();
export const notices = new Topic();
export const lights = new Topic();
export const undoCount = new Topic();
export const version = new Topic();
export const commands = new Topic();
export const customCommands = new Topic();
export const updates = new Topic();

export function takeState(state) {
  version.set(state.version);
  live.set(state.live);
  chat.set(state.chat);
  popups.set(state.popups);
  notices.set(state.notices);
  lights.set(state.lights);
  undoCount.set(state.undo);
}

export async function readUndo() {
  undoCount.set((await get('undo')).count);
}

const at = (from, names) => names.reduce((value, name) => value?.[name], from);
const part = (from, path) => at(from, path.split('.'));

export const settings = {
  all: null,
  watchers: new Map(),

  async load() {
    const old = this.all;
    this.all = await get('settings');
    this.changed = new Set(this.all.changed);
    if (!old) return;
    const wasChanged = new Set(old.changed);
    for (const [path, runs] of this.watchers) {
      if (same(part(old.values, path), this.value(path)) && wasChanged.has(path) === this.isChanged(path)) continue;
      for (const run of [...runs]) run(this.value(path));
    }
  },

  value(path) { return part(this.all.values, path); },
  default(path) { return part(this.all.defaults, path); },
  isChanged(path) { return this.changed.has(path); },
  limit(path) { return this.all.limits[path]; },
  choices(path) { return this.all.choices[path]; },
  has(path) { return this.value(path) !== undefined; },

  // Both throw an Error with a sentence for her when the bot refuses.
  async set(path, value) { return this.took(await post('settings/set', { path, value })); },
  async reset(path) { return this.took(await post('settings/reset', { path })); },

  took({ path, value, changed }) {
    const names = path.split('.'), last = names.pop();
    at(this.all.values, names)[last] = value;
    this.changed[changed ? 'add' : 'delete'](path);
    for (const [watched, runs] of this.watchers)
      if (path === watched || path.startsWith(watched + '.')) for (const run of [...runs]) run(this.value(watched));
    return value;
  },

  // Runs now and whenever this option changes. Returns a function that stops it.
  watch(path, run) {
    run(this.value(path));
    return this.follow(path, run);
  },

  // The same without the first run. A path like commands.so covers everything under it.
  follow(path, run) {
    if (!this.watchers.has(path)) this.watchers.set(path, new Set());
    this.watchers.get(path).add(run);
    return () => this.watchers.get(path).delete(run);
  }
};

export const messages = {
  items: new Map(),
  samples: {},
  watchers: new Map(),

  async load() {
    const read = await get('messages');
    this.samples = read.samples;
    for (const item of read.items) this.took(item);
  },

  async set(key, { on, variants, youTube }) { return this.took(await post('messages/set', { key, on, variants, youTube })); },
  async reset(key) { return this.took(await post('messages/reset', { key })); },

  took(item) {
    if (same(item, this.items.get(item.key))) return item;
    this.items.set(item.key, item);
    for (const run of [...this.watchers.get(item.key) ?? []]) run(item);
    return item;
  },

  watch(key, run) {
    if (!this.watchers.has(key)) this.watchers.set(key, new Set());
    this.watchers.get(key).add(run);
    run(this.items.get(key));
    return () => this.watchers.get(key).delete(run);
  }
};

export async function loadCommands() {
  const [builtIn, own] = await Promise.all([get('commands'), get('commands/custom')]);
  commands.set(builtIn);
  customCommands.set(own);
}
