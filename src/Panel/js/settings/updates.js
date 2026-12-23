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
  return anchor('restart', drawer('Restart', 'Your stream keeps running.',
    actions(restart('Restart the bot', 'restart/bot'), restart('Restart Streamer.bot', 'restart/streamerbot')), windows));
}

export function oneMoreStep(page) {
  const node = el('section', { class: 'update', 'aria-label': 'One more step' });
  page.watch(updates, ({ importFile, importFirst, needsRestart }) => {
    node.hidden = !importFile && !needsRestart;
    if (importFile) node.replaceChildren(
      el('h2', { text: 'One more step' }),
      el('p', { text: importFirst ? 'Do this first, then press Update now again.' : 'Do this to finish the update.' }),
      el('ol', { class: 'notes' }, ['Open Streamer.bot.', 'Press Import at the top.', 'Drag ' + importFile + ' into the box.', 'Press Import.'].map(text => el('li', { text }))),
      actions(button('Show me the file', () => post('updates/import-file'), { kind: 'main' }), button('Done', async () => {
        const now = await get('updates');
        updates.set(now);
        if (now.importFile) throw new Error('Not imported yet. Try again in a minute.');
      })));
    else if (needsRestart) node.replaceChildren(el('h2', { text: 'Restart Streamer.bot to finish the update' }), actions(restart('Restart Streamer.bot', 'restart/streamerbot')));
  });
  return node;
}

export function versionPart(page) {
  const version = el('p'), checked = el('p', { class: 'dim', role: 'status' }), problem = el('p', { class: 'error' }), note = el('p', { class: 'help' });
  const news = el('div'), older = rollBack();
  const check = button('Check now', () => post('updates/check'));
  let state;
  const drawChecked = () => setText(checked, state.checking ? 'Checking for updates' : state.setUpNote ?? (state.checkedUtc ? 'Checked ' + ago(state.checkedUtc) : 'Not checked yet'));

  page.watch(updates, now => {
    state = now;
    setText(version, 'Version ' + now.version + (now.available || !now.setUp || !now.checkedUtc ? '' : ' (latest)'));
    drawChecked();
    setText(problem, now.checkProblem ?? '');
    setText(note, now.appNote ?? '');
    check.hidden = !now.setUp;
    check.disabled = now.checking || Boolean(now.step) || now.afterStream;
    news.replaceChildren(...now.whatsNew?.length ? [el('h3', { text: 'What’s new in this version' }), el('ul', { class: 'notes' }, now.whatsNew.map(text => el('li', { text })))] : []);
    older.show(now);
  });
  page.everyMinute(drawChecked);
  return anchor('version', drawer('Updates', null, version, checked, problem, note, actions(check), news, older.node, el('h3', { text: 'Last update' }), lastUpdate(page)));
}

function rollBack() {
  let versions = [];
  const pick = el('select', { 'aria-label': 'Version to roll back to' });
  const node = el('div', {}, el('h3', { text: 'Roll back' }), actions(pick, button('Roll back', () => goBack(versions.find(v => v.version === pick.value)))));
  return {
    node,
    show({ older, step }) {
      node.hidden = !older.length || Boolean(step);
      if (older.map(o => o.version).join() !== versions.map(o => o.version).join()) pick.replaceChildren(...older.map(o => el('option', { value: o.version, text: 'Version ' + o.version })));
      versions = older;
    }
  };
}

async function goBack({ version, putsBackCopy }) {
  const text = putsBackCopy
    ? 'Your data goes back to how it was before the update. ' + pause
    : 'Your data and settings are kept. ' + pause;
  if (await confirm({ title: 'Roll back to ' + version + '?', text, button: 'Roll back', danger: Boolean(putsBackCopy) })) await post('updates/rollback', { version });
}

const results = { updated: 'Updated', failed: 'Failed', wentBack: 'Rolled back', refused: 'Not installed' };

function lastUpdate(page) {
  const line = el('p');
  page.watch(updates, ({ history: [last] }) => setText(line, last ? results[last.result] + ', ' + last.from + ' to ' + last.to + ', ' + dateTime(last.utc) : 'No updates yet.'));
  return line;
}

function copyName(name) {
  if (name.startsWith('manual-')) return 'Made by you';
  if (name.startsWith('before-purge-')) return 'Before clearing old data';
  if (name.startsWith('replaced-')) return 'Before a restore';
  const before = /^before-(\d+\.\d+\.\d+)-/.exec(name);
  return before ? 'Before version ' + before[1] : name;
}

export function backupPart(page, first) {
  const about = el('p', { class: 'help' }), wait = el('p', { class: 'dim', text: 'You can restore a backup after your stream.' });
  const rows = table({
    label: 'Backups', keyOf: c => c.name, none: 'No backups yet.',
    columns: [
      { name: 'Backup', cell: c => copyName(c.name) },
      { name: 'Made', cell: c => dateTime(c.utc) },
      { name: 'Size', number: true, cell: c => size(c.sizeBytes) },
      { name: '', cell: c => el('span', { class: 'row-buttons' }, button('Restore', () => restore(c), { label: 'Restore the backup from ' + dateTime(c.utc) }), button('', () => remove(c), { kind: 'plain', name: 'close', label: 'Delete the backup from ' + dateTime(c.utc) })) }
    ]
  });

  async function restore({ name, utc }) {
    const yes = await confirm({ title: 'Restore this backup?', text: 'Everything goes back to ' + dateTime(utc) + '. Your current data is backed up first, then the bot restarts.', type: 'RESTORE', button: 'Restore', danger: true });
    if (yes) show(await post('backups/restore', { name, confirm: 'RESTORE' }));
  }
  async function remove({ name, utc }) {
    if (await confirm({ title: 'Delete this backup?', text: 'The backup from ' + dateTime(utc) + ' can’t be recovered.', button: 'Delete', danger: true })) show(await post('backups/delete', { names: [name] }));
  }
  function show({ sizeBytes, copies }) {
    setText(about, 'Database size: ' + size(sizeBytes));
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
  detail: ['Old stream details', 'Deletes viewer counts by minute and attendance. Totals and summaries are kept.'],
  inactive: ['Inactive viewers', 'Deletes viewers who haven’t been back. People with mod history are kept unless you include them.'],
  modRecords: ['Mod history', 'Deletes old entries, or all entries for one person.'],
  person: ['One viewer', 'Deletes all of their data. Stream totals are kept.'],
  everything: ['Everything', 'Deletes all viewers, streams and mod history. Your settings, messages, commands and banned phrases are kept.']
};

export function purgePart(page, showCopies) {
  const choice = { what: 'detail', months: 12, onlyOnce: false, modRecords: false, viewer: '' };
  let asked = 0;
  const result = el('div', { role: 'status' }), help = el('p', { class: 'help' }), wait = el('p', { class: 'dim', text: 'You can clear data after your stream.' });
  const part = (label, key, control, more) => {
    const made = field({ label, control, help: more, save: async value => { choice[key] = value; made.show(value); settle(); } });
    made.node.querySelector('.saved').remove();
    made.show(choice[key]);
    return made.node;
  };
  const what = part('What to clear', 'what', selectControl(Object.entries(kinds).map(([id, [name]]) => [id, name])));
  const months = part('Older than', 'months', numberControl({ min: 1, max: 240, unit: 'months' }));
  const viewer = part('Twitch name', 'viewer', textControl({ max: 60 }), 'Leave empty to clear by age.');
  const onlyOnce = part('Only viewers who came once', 'onlyOnce', switchControl());
  const modRecords = part('Include mod history', 'modRecords', switchControl());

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
    const { people, rows } = await post('purge/preview', picked);
    if (mine !== asked) return;
    result.replaceChildren(el('p', { text: rows ? `${plural(rows, 'entry', 'entries')} from ${plural(people, 'person', 'people')} will be deleted.` : 'Nothing to clear.' }));
    if (rows) result.append(actions(button('Clear', () => clear(picked, people, rows), { kind: 'danger' })));
  }

  async function clear(picked, people, rows) {
    const text = `${kinds[picked.what][0]}: ${plural(rows, 'entry', 'entries')} from ${plural(people, 'person', 'people')}. A backup is made first.`;
    if (!await confirm({ title: 'Clear this data?', text, type: 'PURGE', button: 'Clear', danger: true })) return;
    const done = await post('purge', { ...picked, confirm: 'PURGE' });
    showCopies({ sizeBytes: done.sizeBytes, copies: done.copiesWithOldData });
    result.replaceChildren(el('p', { text: `Cleared ${plural(done.rows, 'entry', 'entries')} from ${plural(done.people, 'person', 'people')}.` }), oldCopies(done.copiesWithOldData));
  }

  function oldCopies(copies) {
    const node = el('div', {}, el('p', { text: plural(copies.length, 'backup') + ' still ' + (copies.length === 1 ? 'has' : 'have') + ' this data.' }));
    node.append(actions(button('Delete backups', async () => {
      if (!await confirm({ title: 'Delete ' + plural(copies.length, 'backup') + '?', text: 'The cleared data can’t be recovered after this.', button: 'Delete', danger: true })) return;
      showCopies(await post('backups/delete', { names: copies.map(c => c.name) }));
      node.replaceChildren(el('p', { text: 'Backups deleted.' }));
    }), button('Keep', () => node.remove(), { kind: 'quiet' })));
    return node;
  }

  settle();
  const form = el('div', {}, what, help, months, viewer, onlyOnce, modRecords, actions(button('Preview', preview)));
  page.watch(live, ({ isLive }) => {
    wait.hidden = !isLive;
    form.hidden = isLive;
    if (isLive) settle();
  });
  return anchor('purge', drawer('Clear old data', null, wait, form, result));
}

export function helpPart() {
  const report = reportButton('Copy the report');
  return anchor('help', drawer('Something’s wrong', 'Copy a report to send for help. Usernames are removed.',
    actions(report.button, button('Open logs folder', () => post('logs/open'), { kind: 'quiet' })), report.below));
}
