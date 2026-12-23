import { get } from '../api.js';
import { el } from '../dom.js';
import { anchor, drawer, filterBox, group, option } from '../parts.js';
import { commandParts } from '../says/commands.js';
import { messageParts } from '../says/messages.js';
import { timedReminders } from '../says/reminders.js';

export default async function (page) {
  const [commands, reminders] = await Promise.all([commandParts(page), get('reminders')]);
  const messages = messageParts(page);
  const part = (title, target, ...paths) => anchor(target, drawer(title, null, paths.map(path => option(page, path))));

  const builtIn = group('Built-in commands', commands.builtIns);
  const wording = group('Messages', messages.drawers);
  wording.dataset.target = 'all-messages';
  const when = group('When it speaks', timedReminders(page, reminders),
    part('Welcomes', 'about-welcomes', 'welcomes.firstTime', 'welcomes.regulars', 'welcomes.maxPerFiveMinutes'),
    part('Thank-yous', 'about-thanks', 'thanks.maxPerMinute', 'thanks.minBits', 'thanks.shoutoutRaiders'),
    part('Ads', 'about-ads', 'ads.before', 'ads.beforeMinutes', 'ads.start', 'ads.after'));

  // While she is looking for something, only the commands and messages that match stay.
  const none = el('p', { class: 'dim', text: 'Nothing matches.', hidden: true });
  const box = filterBox('Find a command or message', () => [...commands.rows(), ...messages.rows]);
  box.addEventListener('input', () => {
    when.hidden = box.value.trim() !== '';
    for (const list of [builtIn, wording]) list.hidden = !list.querySelector('.drawer:not([hidden])');
    none.hidden = !(commands.own.hidden && builtIn.hidden && wording.hidden);
  });

  page.body.append(box, none, commands.own, when, builtIn, wording);
}
