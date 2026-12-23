import { get } from '../api.js';
import { doneCount, steps } from '../first-run.js';
import { group, lazyDrawer } from '../parts.js';
import { updates } from '../store.js';
import { updateCard } from '../update-card.js';
import { firstSteps } from '../settings/first-steps.js';
import { focusPart, popupPart } from '../settings/popups.js';
import { account, check, gameList, panelPart, setups, streamTypes, withWindows, youTube } from '../settings/setup.js';
import { backupPart, helpPart, oneMoreStep, purgePart, restartPart, versionPart } from '../settings/updates.js';

export default async function (page) {
  const [startup, games, copies, news] = await Promise.all(['startup', 'games', 'backups', 'updates'].map(get));
  updates.set(news);
  const backups = backupPart(page, copies);
  const first = lazyDrawer(doneCount() === steps.length ? 'First steps' : 'First steps, ' + (steps.length - doneCount()) + ' to go', firstSteps);
  first.dataset.target = 'firstrun';

  page.body.append(
    updateCard(page, { always: true }), oneMoreStep(page),
    group(null, first),
    group('Your stream', setups(page), streamTypes(page), focusPart(page), popupPart(page)),
    group('Connections', check(), account(page), youTube(page), games.length > 0 && gameList(games)),
    group('Bot and panel', panelPart(page), versionPart(page), backups.node, purgePart(page, backups.show), restartPart(withWindows(startup)), helpPart()));
}
