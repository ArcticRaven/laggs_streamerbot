import { get, post } from '../api.js';
import { cheer, el, icon, newId, same, setText } from '../dom.js';
import { clock, count, figures, number, plural, span, time } from '../format.js';
import { actions, button, confirm, drawer, field, group, keyed, lookupControl, needs, option, reorder, section, switchControl, tagControl, textControl } from '../parts.js';
import { chat, lights, live, popups, settings } from '../store.js';
import { supportText } from '../support.js';
import { restart, updateCard } from '../update-card.js';
import { firstStepsLine } from '../first-run.js';

const lightNames = { twitch: 'Twitch', botAccount: 'Bot account', youTube: 'YouTube', obs: 'OBS', database: 'Saved data' };

export default async function (page) {
  const [info, focus, tasks, thanks, ads] = await Promise.all(['info', 'focus', 'tasks', 'thanks', 'ads'].map(get));
  const bot = theBot(page);
  page.body.append(
    nudges(page), bot.notes, updateCard(page),
    el('div', { class: 'halves' },
      el('div', {}, streamInfo(page, info), thankTray(page, thanks), nextAd(page, ads)),
      el('div', {}, taskList(page, tasks, focusTimer(page, focus)), group(null, bot.node))),
    firstStepsLine());
}

// The top of the stream card: live or not, and anything that isn't connected.
function status(page) {
  const now = el('h2', { class: 'on-air' }), detail = el('p', { class: 'dim' });
  const drawLive = () => {
    const { isLive, startedUtc, viewers, onTwitch, onYouTube } = live.value;
    now.classList.toggle('live', isLive);
    detail.hidden = !isLive;
    setText(now, !isLive ? 'You’re offline' : onTwitch && onYouTube ? 'You’re live on Twitch and YouTube' : onYouTube ? 'You’re live on YouTube' : 'You’re live');
    if (!isLive) return;
    detail.replaceChildren(span(Math.max(0, Math.floor((Date.now() - new Date(startedUtc)) / 60000))));
    if (viewers !== null) detail.append(', ', number(plural(viewers, 'viewer')));
  };
  page.watch(live, drawLive);
  page.everyMinute(drawLive);

  // Only trouble gets a mention. Opening it lists everything.
  const spot = el('span', { class: 'light' }), said = el('span'), list = el('ul', { class: 'checks', id: newId(), hidden: true });
  const open = el('button', { type: 'button', class: 'connections', 'aria-expanded': 'false', 'aria-controls': list.id, on: { click: () => {
    list.hidden = !list.hidden;
    open.setAttribute('aria-expanded', String(!list.hidden));
  } } }, spot, said);
  page.watch(lights, all => {
    const trouble = Object.keys(lightNames).filter(id => all[id].state === 'bad' || all[id].state === 'warn' && id !== 'botAccount');
    open.hidden = !trouble.length && list.hidden;
    spot.className = 'light ' + (trouble.length ? all[trouble[0]].state : 'good');
    setText(said, !trouble.length ? 'All connected' : trouble.length > 1 ? trouble.length + ' things to check' : 'Check ' + lightNames[trouble[0]]);
    list.replaceChildren(...Object.entries(lightNames).map(([id, name]) => el('li', {}, el('span', { class: 'light ' + (id === 'botAccount' && all[id].state === 'warn' ? 'off' : all[id].state) }),
      el('div', {}, el('strong', { text: name }), el('p', { class: 'dim', text: all[id].text })))));
  });
  return [el('div', { class: 'status-line' }, el('div', {}, now, detail), open), list];
}

function nudges(page) {
  const list = el('ul', { class: 'banners' });
  const show = keyed(list, b => b.id, b => ({
    node: el('li', { class: 'banner ' + b.kind },
      el('p', {}, b.text, ' ', el('span', { class: 'dim', text: time(b.utc) })),
      b.button && button(b.button, () => post('popups/press', { id: b.id })),
      button('', () => post('popups/dismiss', { id: b.id }), { kind: 'plain', name: 'close', label: 'Dismiss' }))
  }));
  const node = el('section', { 'aria-label': 'Nudges' }, list);
  page.watch(popups, ({ banners }) => {
    show([...banners].reverse());
    node.hidden = banners.length === 0;
  });
  return node;
}

function streamInfo(page, first) {
  let now;
  const save = async part => show(await post('info', part));
  const title = field({ label: 'Title', control: textControl({ max: 200, placeholder: 'Title', check: text => text.length > 140 ? text.length + ' characters. Twitch allows 140.' : text ? null : 'The title can’t be empty.' }), save: text => save({ title: text }) });
  const category = field({
    label: 'Category', control: lookupControl({ placeholder: 'Category', find: text => get('info/categories?q=' + encodeURIComponent(text)) }),
    save: item => save({ category: item.name, categoryId: item.id ?? '' })
  });
  const tags = field({ label: 'Tags', control: tagControl({ placeholder: 'Add a tag', max: 25, clean: t => t.replace(/^#/, '') }), save: list => save({ tags: list }) });
  title.node.classList.add('unnamed');
  category.node.classList.add('unnamed');
  const picks = el('div', { class: 'picks', role: 'group', 'aria-label': 'Quick categories' });
  const pins = () => settings.value('panel.pinnedCategories');
  const pin = button('Pin', () => settings.set('panel.pinnedCategories', [...pins(), { name: now.category, id: now.categoryId ?? '' }]), { label: 'Pin this category' });
  const undo = button('Put back the last change', async () => show(await post('info/undo')), { kind: 'quiet' });
  const tagLine = el('summary');

  function show(info) {
    now = info;
    title.show(info.title);
    category.show({ name: info.category });
    tags.show(info.tags);
    undo.hidden = info.undoSteps === 0;
    setText(tagLine, info.tags.length ? plural(info.tags.length, 'tag') : 'Add tags');
    drawPicks();
  }
  function drawPicks(picked) {
    const list = pins(), last = now.lastStreamed;
    const isLast = c => c.name === last?.name;
    const all = last && !list.some(isLast) ? [last, ...list] : list;
    pin.hidden = !now.category || list.some(c => c.name === now.category);
    picks.hidden = !all.length;
    picks.replaceChildren(...all.map(c => {
      const pick = button('', async () => { show(await post('info', { category: c.name, categoryId: c.id })); drawPicks(c.name); });
      pick.append(el('span', { class: 'pick-name', text: c.name }), isLast(c) ? el('span', { class: 'last', text: 'Last streamed' }) : '');
      pick.setAttribute('aria-pressed', String(c.name === now.category));
      pick.classList.toggle('stitching', c.name === picked);
      const unpin = list.includes(c) && button('', () => settings.set('panel.pinnedCategories', pins().filter(p => p.name !== c.name)), { kind: 'plain', name: 'close', label: 'Unpin ' + c.name });
      return el('div', { class: 'pick' }, pick, unpin);
    }));
  }
  show(first);
  page.on('info', show);
  page.keep(settings.follow('panel.pinnedCategories', () => drawPicks()));
  let wasLive = live.value.isLive;
  page.watch(live, async l => {
    if (!same([l.title, l.category, l.tags, l.type], [now.title, now.category, now.tags, now.type])) show({ ...now, title: l.title, category: l.category, categoryId: l.categoryId, tags: l.tags, type: l.type });
    if (l.isLive === wasLive) return;
    wasLive = l.isLive;
    show(await get('info'));
  });

  return el('section', { class: 'stream', 'aria-label': 'Your stream' }, status(page), needs(page, 'twitch', 'Sign in to Twitch in Streamer.bot, then you can change these here.',
    title.node, el('div', { class: 'category-row', data: { target: 'category' } }, category.node, pin), picks, el('details', {}, tagLine, tags.node), actions(undo)));
}

function focusTimer(page, first) {
  let state, endsAt, stop;
  const phase = el('p', { class: 'phase' }), left = el('strong', { class: 'time-left', role: 'timer' }), round = el('span', { class: 'dim' });
  phase.append(left, round);
  const start = button('Start focus timer', async () => show(await post('focus/start')), { kind: 'main' });
  const pause = button('Pause', async () => show(await post('focus/pause')));
  const resume = button('Resume', async () => show(await post('focus/resume')), { kind: 'main' });
  const end = button('Stop', async () => show(await post('focus/stop')));
  const plan = el('summary');
  const lengths = el('details', {}, plan, option(page, 'focus.workMinutes'), option(page, 'focus.breakMinutes'));
  const drawPlan = () => setText(plan, settings.value('focus.workMinutes') + ' minutes of work, then a ' + settings.value('focus.breakMinutes') + ' minute break');
  drawPlan();
  for (const path of ['focus.workMinutes', 'focus.breakMinutes']) page.keep(settings.follow(path, drawPlan));

  // The sewn part is a window that slides open over stitches that stay where they are.
  const stitches = el('div', { class: 'stitches' }), sewn = el('div', { class: 'sewn' }, stitches);
  const seam = el('div', { class: 'seam', 'aria-hidden': 'true' }, sewn);
  const tick = () => {
    const seconds = state.paused ? state.secondsLeft : (endsAt - Date.now()) / 1000;
    const open = Math.max(0, Math.min(100, seconds / (state.phase === 'work' ? state.workMinutes : state.breakMinutes) / .6));
    setText(left, clock(seconds));
    sewn.style.transform = `translateX(-${open}%)`;
    stitches.style.transform = `translateX(${open}%)`;
  };
  function show(next) {
    state = next;
    endsAt = new Date(next.endsUtc);
    const running = next.phase !== 'none';
    phase.hidden = seam.hidden = !running;
    node.classList.toggle('running', running);
    node.classList.toggle('break', next.phase === 'break');
    start.hidden = lengths.hidden = running;
    pause.hidden = !running || next.paused;
    resume.hidden = !running || !next.paused;
    end.hidden = !running;
    stop?.();
    stop = null;
    if (!running) return;
    const name = next.phase === 'work' ? 'Work' : 'Break';
    const of = next.rounds > 0 ? ' of ' + next.rounds : '';
    setText(round, name + (next.workMinutes ? ', round ' + next.round + of : '') + (next.paused ? ', paused' : '') + (next.joined ? ', ' + count(next.joined) + ' joined' : ''));
    if (next.paused) tick();
    else stop = page.everySecond(tick);
  }
  const node = el('div', { class: 'focus', role: 'group', 'aria-label': 'Focus timer', data: { target: 'focus' } }, phase, seam, actions(start, resume, pause, end), lengths);
  show(first);
  page.on('focus', show);
  return node;
}

function taskList(page, first, timer) {
  let state, arriving = false;
  const open = el('ul', { class: 'tasks', 'aria-label': 'Open tasks' }), done = el('ul', { class: 'tasks done', 'aria-label': 'Finished tasks' });
  const box = el('input', { type: 'text', placeholder: 'Add a task', 'aria-label': 'Add a task', maxLength: 120, autocomplete: 'off' });
  const add = button('Add', async () => {
    if (!box.value.trim()) return;
    show(await post('tasks/add', { text: box.value }));
    box.value = '';
    box.focus();
  });
  const hide = button('Hide finished', async () => show(await post('tasks/clear', { doneOnly: true })), { kind: 'quiet' });
  const clear = button('Clear the list', async () => {
    if (await confirm({ title: 'Clear your list?', text: 'Open tasks are removed. Finished ones stay in your history.', button: 'Clear' })) show(await post('tasks/clear', {}));
  }, { kind: 'quiet' });

  const showOpen = keyed(open, t => t.id, task => {
    const { id } = task;
    const text = field({ label: 'Task', bare: true, control: textControl({ max: 120 }), save: text => post('tasks/edit', { id, text }) });
    const tick = el('input', { type: 'checkbox', on: { change: async () => show(await post('tasks/tick', { id, done: true })) } });
    const handle = el('button', { type: 'button', class: 'plain handle', title: 'Drag, or press the up and down keys' }, icon('drag'));
    const node = el('li', { class: arriving ? 'fresh' : null, data: { target: id } }, handle, tick, text.node, button('', async () => show(await post('tasks/remove', { id })), { kind: 'plain', name: 'close', label: 'Remove' }));
    return {
      node,
      show(t) {
        text.show(t.text);
        tick.setAttribute('aria-label', 'Done: ' + t.text);
        handle.setAttribute('aria-label', 'Move ' + t.text);
      }
    };
  });
  reorder(open, 'li', () => state.open.map(t => t.id), async ids => show(await post('tasks/reorder', { ids })));
  const showDone = keyed(done, t => t.id, ({ id, text }) => ({
    node: el('li', { class: arriving ? 'fresh' : null }, el('label', { class: 'choice' },
      el('input', { type: 'checkbox', checked: true, on: { change: async () => show(await post('tasks/tick', { id, done: false })) } }), el('span', { text })))
  }));

  // Rows that turn up after the first reading are sewn in, and finishing the last one gets a little embroidery.
  function show(next) {
    const wereOpen = state?.open.length;
    arriving = Boolean(state);
    state = next;
    showOpen(next.open);
    showDone(next.done);
    hide.hidden = next.done.length === 0;
    clear.hidden = next.open.length + next.done.length < 2;
    if (wereOpen && !next.open.length && next.done.length) cheer(node.firstChild, 'star', 'heart', 'star');
  }
  show(first);
  page.on('tasks', show);
  const node = section('My tasks', open,
    el('form', { class: 'add-row add-task', on: { submit: e => { e.preventDefault(); add.click(); } } }, box, add), done, actions(hide, clear), timer);
  node.className = 'to-do';
  node.dataset.target = 'tasks';
  return node;
}

function thankTray(page, first) {
  const list = el('ul', { class: 'thanks' });
  const left = el('span', { class: 'dim' });
  let node, title;
  const draw = keyed(list, i => i.id, ({ id }) => {
    const box = el('input', { type: 'checkbox', on: { change: async () => {
      show(await post('thanks/tick', { id, done: box.checked }));
      if (box.checked) cheer(title, 'heart');
    } } });
    const text = el('span'), when = el('span', { class: 'dim' });
    const node = el('li', {}, el('label', { class: 'choice' }, box, text), when);
    return {
      node,
      show(item) {
        box.checked = item.done;
        node.classList.toggle('ticked', item.done);
        text.replaceChildren(el('strong', { text: item.name }), ' ', item.kind === 'raid_in' ? figures(supportText(item)) : supportText(item));
        setText(when, time(item.utc));
      }
    };
  });
  function show({ items }) {
    const waiting = items.filter(i => !i.done).length;
    draw([...items].reverse().sort((a, b) => a.done - b.done));
    node.hidden = items.length === 0;
    setText(left, waiting ? waiting + ' to go' : '');
  }
  node = section('Say thank you', list);
  title = node.firstChild;
  title.append(' ', left);
  show(first);
  page.on('thanks', show);
  return node;
}

function nextAd(page, first) {
  let state;
  const when = el('p'), left = el('span', { class: 'dim' });
  const snooze = button('Snooze 5 minutes', async () => show(await post('ads/snooze')));
  const node = el('section', { 'aria-label': 'Ads' }, when, actions(snooze, left));
  const draw = () => {
    if (!state.known) return;
    const minutes = Math.max(0, Math.round((new Date(state.nextUtc) - Date.now()) / 60000));
    setText(when, 'Next ad at ' + time(state.nextUtc) + ', ' + (minutes ? 'in ' + span(minutes) : 'any moment now') + '. It runs ' + plural(state.lengthSeconds, 'second') + '.');
  };
  function show(next) {
    state = next;
    node.hidden = !next.known;
    snooze.hidden = !next.canSnooze;
    left.hidden = !next.canSnooze;
    setText(left, plural(next.snoozesLeft, 'snooze') + ' left');
    draw();
  }
  show(first);
  page.on('ads', show);
  page.everyMinute(draw);
  return node;
}

function theBot(page) {
  const lengths = [[10, '10 minutes'], [30, '30 minutes'], [60, '1 hour']];
  const isOn = until => Boolean(until) && new Date(until) > Date.now();
  const mute = async minutes => chat.set(await post('chat/mute', minutes ? { minutes } : {}));

  const talk = field({ label: 'Bot talks in chat', control: switchControl(), save: async on => on ? chat.set(await post('chat/unmute')) : mute() });
  const quiet = el('p', { class: 'help', role: 'status' });
  const sooner = el('div', { class: 'actions' }, el('span', { class: 'dim', text: 'Just for' }), lengths.map(([minutes, text]) => button(text, () => mute(minutes))));
  // While something is switched off, Home says so at the top, with the way back.
  const note = run => {
    const text = el('p');
    return { text, node: el('li', { class: 'banner' }, text, button('Turn back on', run)) };
  };
  const quietNote = note(async () => chat.set(await post('chat/unmute')));
  const pausedNote = note(async () => popups.set(await post('popups/pause', { minutes: 0 })));
  const notes = el('section', { 'aria-label': 'Switched off' }, el('ul', { class: 'banners' }, quietNote.node, pausedNote.node));
  const drawChat = () => {
    const until = chat.value.mutedUntilUtc, muted = isOn(until);
    talk.show(!muted);
    quiet.hidden = sooner.hidden = quietNote.node.hidden = !muted;
    notes.hidden = !muted && pausedNote.node.hidden;
    if (!muted) return;
    const when = until.startsWith('9999') ? 'until your next stream.' : 'until ' + time(until) + '.';
    setText(quiet, 'Quiet ' + when);
    setText(quietNote.text, 'The bot is quiet in chat ' + when);
  };

  const nudge = field({ label: 'Pop-ups for you', control: switchControl(), save: async on => popups.set(await post('popups/pause', { minutes: on ? 0 : 30 })) });
  const paused = el('p', { class: 'help', role: 'status' });
  const drawPopups = () => {
    const until = popups.value.pausedUntilUtc, off = isOn(until);
    nudge.show(!off);
    paused.hidden = pausedNote.node.hidden = !off;
    notes.hidden = !off && quietNote.node.hidden;
    if (!off) return;
    setText(paused, 'Off until ' + time(until) + '. !sos still comes through.');
    setText(pausedNote.text, 'Pop-ups are off until ' + time(until) + '.');
  };
  page.watch(chat, drawChat);
  page.watch(popups, drawPopups);
  page.everyMinute(() => { drawChat(); drawPopups(); });

  // Pausing remembers which welcomes were on, so resuming brings back only those.
  const greetings = ['welcomes.firstTime', 'welcomes.regulars'];
  const greet = field({
    label: 'Bot welcomes people', control: switchControl(),
    save: async on => {
      const paused = localStorage.getItem('pausedWelcomes')?.split(',') ?? greetings;
      const paths = on ? paused : greetings.filter(path => settings.value(path));
      if (!on) localStorage.setItem('pausedWelcomes', paths.join());
      for (const path of paths) await settings.set(path, on);
    }
  });
  page.keep(settings.watch('welcomes', w => greet.show(w.firstTime || w.regulars)));

  const node = drawer('The bot', null, talk.node, quiet, sooner, nudge.node, paused, greet.node, actions(restart('Restart the bot', 'restart/bot', { kind: 'quiet' })));
  node.dataset.target = 'bot';
  return { node, notes };
}
