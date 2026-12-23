import { get, post } from '../api.js';
import { el, setText } from '../dom.js';
import { ago, count, dateTime, plural } from '../format.js';
import { actions, anchor, button, confirm, drawer, field, numberControl, selectControl, switchControl, table, textControl } from '../parts.js';
import { live, updates } from '../store.js';
import { reportButton } from '../report.js';
import { restart } from '../update-card.js';

const size = bytes => bytes < 1024 * 1024 ? count(Math.max(1, Math.round(bytes / 1024))) + ' KB' : count(Math.round(bytes / 1024 / 1024 * 10) / 10) + ' MB';
const pause = 'Chat commands pause for a few seconds.';

export function restartPart(windows) {
  return anchor('restart', drawer('Restart', 'The stream and OBS keep running. The bot takes a few seconds, Streamer.bot up to a minute.',
    actions(restart('Restart the bot', 'restart/bot'), restart('Restart Streamer.bot', 'restart/streamerbot')), windows));
}

export function oneMoreStep(page) {
  const node = el('section', { class: 'update', 'aria-label': 'One more step' });
  page.watch(updates, ({ importFile, importFirst, needsRestart }) => {
    node.hidden = !importFile && !needsRestart;
    if (importFile) node.replaceChildren(
      el('h2', { text: 'One more step, about a minute' }),
      el('p', { text: importFirst ? 'The new version needs this before it can be installed. Afterward press Update now again.' : 'A new part of the bot stays off until this is done.' }),
      el('ol', { class: 'notes' }, ['Open Streamer.bot.', 'Press Import at the top.', 'Drag ' + importFile + ' into the box.', 'Press Import.'].map(text => el('li', { text }))),
      actions(button('Show me the file', () => post('updates/import-file'), { kind: 'main' }), button('I’ve done it', async () => {
        const now = await get('updates');
        updates.set(now);
        if (now.importFile) throw new Error('The bot doesn’t see it yet. It notices with the next thing that happens in Streamer.bot.');
      })));
    else if (needsRestart) node.replaceChildren(el('h2', { text: 'Restart Streamer.bot to finish the update' }), actions(restart('Restart Streamer.bot', 'restart/streamerbot')));
  });
  return node;
}

export function versionPart(page) {
  const version = el('p'), checked = el('p', { class: 'dim', role: 'status' }), problem = el('p', { class: 'error' }), note = el('p', { class: 'help' });
  const news = el('div'), older = el('div');
  const check = button('Check now', () => post('updates/check'));
  let state;
  const drawChecked = () => setText(checked, state.checking ? 'Looking for a new version' : state.setUpNote ?? (state.checkedUtc ? 'Checked ' + ago(state.checkedUtc) : 'Not checked yet'));

  page.watch(updates, now => {
    state = now;
    setText(version, 'Version ' + now.version + (now.available || !now.setUp || !now.checkedUtc ? '' : '. This is the newest one.'));
    drawChecked();
    setText(problem, now.checkProblem ?? '');
    setText(note, now.appNote ?? '');
    check.hidden = !now.setUp;
    check.disabled = now.checking || Boolean(now.step) || now.afterStream;
    news.replaceChildren(...now.whatsNew?.length ? [el('h3', { text: 'What’s new in this version' }), el('ul', { class: 'notes' }, now.whatsNew.map(text => el('li', { text })))] : []);
    older.replaceChildren(...now.older.length && !now.step ? [actions(...now.older.map(o => button('Go back to ' + o.version, () => goBack(o), { kind: 'quiet' })))] : []);
  });
  page.everyMinute(drawChecked);
  return anchor('version', drawer('Updates', null, version, checked, problem, note, actions(check), news, older, el('h3', { text: 'Earlier updates' }), history(page)));
}

async function goBack({ version, putsBackCopy }) {
  const text = putsBackCopy
    ? 'This also puts back the copy of your data from before the update. Anything counted since then is lost. ' + pause
    : 'Your data and settings stay. ' + pause;
  if (await confirm({ title: 'Go back to ' + version + '?', text, button: 'Go back', danger: Boolean(putsBackCopy) })) await post('updates/rollback', { version });
}

const results = { updated: 'Updated', failed: 'Didn’t work, went back', wentBack: 'Went back', refused: 'Not installed' };

function history(page) {
  const rows = table({
    label: 'Earlier updates', keyOf: r => r.utc, none: 'No updates yet.',
    columns: [
      { name: 'When', cell: r => dateTime(r.utc) },
      { name: 'Version', cell: r => r.from + ' to ' + r.to },
      { name: 'Result', cell: r => results[r.result] }
    ]
  });
  page.watch(updates, ({ history }) => rows.show(history));
  return rows.node;
}

function copyName(name) {
  if (name.startsWith('manual-')) return 'Made by you';
  if (name.startsWith('before-purge-')) return 'Before clearing old data';
  if (name.startsWith('replaced-')) return 'Replaced by another copy';
  const before = /^before-(\d+\.\d+\.\d+)-/.exec(name);
  return before ? 'Before version ' + before[1] : name;
}

export function backupPart(page, first) {
  const about = el('p', { class: 'help' }), wait = el('p', { class: 'dim', text: 'You’re live. Copies can be put back after the stream.' });
  const rows = table({
    label: 'Copies', keyOf: c => c.name, none: 'No copies yet.',
    columns: [
      { name: 'Copy', cell: c => copyName(c.name) },
      { name: 'Made', cell: c => dateTime(c.utc) },
      { name: 'Size', number: true, cell: c => size(c.sizeBytes) },
      { name: '', cell: c => el('span', { class: 'row-buttons' }, button('Restore', () => restore(c), { label: 'Restore the copy from ' + dateTime(c.utc) }), button('', () => remove(c), { kind: 'plain', name: 'close', label: 'Delete the copy from ' + dateTime(c.utc) })) }
    ]
  });

  async function restore({ name, utc }) {
    const yes = await confirm({ title: 'Put this copy back?', text: 'Everything goes back to ' + dateTime(utc) + '. What you have now is kept as another copy, and the bot restarts.', type: 'RESTORE', button: 'Restore', danger: true });
    if (yes) show(await post('backups/restore', { name, confirm: 'RESTORE' }));
  }
  async function remove({ name, utc }) {
    if (await confirm({ title: 'Delete this copy?', text: 'The copy from ' + dateTime(utc) + ' is gone for good.', button: 'Delete', danger: true })) show(await post('backups/delete', { names: [name] }));
  }
  function show({ sizeBytes, copies }) {
    setText(about, 'Your data, options and wording. The database is ' + size(sizeBytes) + '.');
    rows.show(copies);
  }
  show(first);
  const node = drawer('Backup', null, about, wait, rows.node, actions(button('Back up now', async () => show(await post('backups/create')))));
  node.dataset.target = 'backup';
  page.watch(live, ({ isLive }) => {
    wait.hidden = !isLive;
    node.classList.toggle('no-restore', isLive);
  });
  return { node, show };
}

const kinds = {
  detail: ['Old stream detail', 'Removes the minute-by-minute viewer counts and who came to each stream. Lifetime totals and stream summaries stay. Recaps for that time lose their detail.'],
  inactive: ['People who haven’t been back', 'Removes everything counted about them. People with a mod record stay unless you include them.'],
  modRecords: ['Mod records', 'Removes old entries, or everything in one person’s record.'],
  person: ['One person', 'Removes everything about them. Stream totals stay.'],
  everything: ['Start over', 'Removes all viewers, streams and mod records. Options, wording, word lists, Editors and your commands stay.']
};

export function purgePart(page, showCopies) {
  const choice = { what: 'detail', months: 12, onlyOnce: false, modRecords: false, viewer: '' };
  let asked = 0;
  const result = el('div', { role: 'status' }), help = el('p', { class: 'help' }), wait = el('p', { class: 'dim', text: 'You’re live. Old data can be cleared after the stream.' });
  const part = (label, key, control, more) => {
    const made = field({ label, control, help: more, save: async value => { choice[key] = value; made.show(value); settle(); } });
    made.node.querySelector('.saved').remove();
    made.show(choice[key]);
    return made.node;
  };
  const what = part('What to clear', 'what', selectControl(Object.entries(kinds).map(([id, [name]]) => [id, name])));
  const months = part('Older than', 'months', numberControl({ min: 1, max: 240, unit: 'months' }));
  const viewer = part('Twitch name', 'viewer', textControl({ max: 60 }), 'For mod records you can leave this empty to clear by age.');
  const onlyOnce = part('Only people who came once', 'onlyOnce', switchControl());
  const modRecords = part('Their mod records too', 'modRecords', switchControl());

  function settle() {
    asked++;
    result.replaceChildren();
    help.textContent = kinds[choice.what][1];
    const byName = choice.what === 'person' || choice.what === 'modRecords';
    viewer.hidden = !byName;
    viewer.querySelector('.help').hidden = choice.what === 'person';
    months.hidden = choice.what === 'person' || choice.what === 'everything' || choice.what === 'modRecords' && Boolean(choice.viewer);
    onlyOnce.hidden = choice.what !== 'inactive';
    modRecords.hidden = choice.what !== 'inactive' && choice.what !== 'person';
  }

  const sent = () => ({ ...choice, viewer: viewer.hidden ? '' : choice.viewer, onlyOnce: !onlyOnce.hidden && choice.onlyOnce, modRecords: !modRecords.hidden && choice.modRecords });

  async function preview() {
    const mine = ++asked, picked = sent();
    const { people, rows, sizeBytes } = await post('purge/preview', picked);
    if (mine !== asked) return;
    result.replaceChildren(el('p', { text: rows ? `This removes ${plural(rows, 'entry', 'entries')} about ${plural(people, 'person', 'people')}. The database is ${size(sizeBytes)} now.` : 'There is nothing to clear.' }));
    if (rows) result.append(actions(button('Clear it', () => clear(picked, people, rows), { kind: 'danger' })));
  }

  async function clear(picked, people, rows) {
    const text = `${kinds[picked.what][0]}: ${plural(rows, 'entry', 'entries')} about ${plural(people, 'person', 'people')}. The bot makes a copy first.`;
    if (!await confirm({ title: 'Clear this data?', text, type: 'PURGE', button: 'Clear', danger: true })) return;
    const done = await post('purge', { ...picked, confirm: 'PURGE' });
    showCopies({ sizeBytes: done.sizeBytes, copies: done.copiesWithOldData });
    result.replaceChildren(el('p', { text: `Cleared ${plural(done.rows, 'entry', 'entries')} about ${plural(done.people, 'person', 'people')}. The database went from ${size(done.bytesBefore)} to ${size(done.sizeBytes)}.` }), oldCopies(done.copiesWithOldData));
  }

  function oldCopies(copies) {
    const node = el('div', {}, el('p', { text: (copies.length === 1 ? 'One copy still holds' : count(copies.length) + ' copies still hold') + ' what you just cleared, including the one made a moment ago.' }));
    node.append(actions(button('Delete those copies', async () => {
      if (!await confirm({ title: 'Delete ' + plural(copies.length, 'copy', 'copies') + '?', text: 'After this there is no way to bring the cleared data back.', button: 'Delete', danger: true })) return;
      showCopies(await post('backups/delete', { names: copies.map(c => c.name) }));
      node.replaceChildren(el('p', { text: 'Those copies are deleted.' }));
    }), button('Keep them', () => node.remove(), { kind: 'quiet' })));
    return node;
  }

  settle();
  const form = el('div', {}, what, help, months, viewer, onlyOnce, modRecords, actions(button('See what this removes', preview)));
  page.watch(live, ({ isLive }) => {
    wait.hidden = !isLive;
    form.hidden = isLive;
    if (isLive) settle();
  });
  return anchor('purge', drawer('Clear old data', 'Nothing is ever cleared by itself.', wait, form, result));
}

export function helpPart() {
  const report = reportButton('Copy the report');
  return anchor('help', drawer('Something’s wrong', 'Get a report to send for help. It has version numbers and the last lines of the log, with names taken out.',
    actions(report.button, button('Open the logs folder', () => post('logs/open'), { kind: 'quiet' })), report.below));
}
