// The name, page and help line of every option. Fields and the panel-wide search both read it.
// path: [page, name, help, unit]
const list = {
  'general.regularStreams': ['people', 'Streams to count as a regular', '', 'streams'],
  'general.attendMinutes': ['people', 'Minutes in chat for a stream to count', '', 'minutes'],

  'focus.workMinutes': ['settings', 'Work', '', 'minutes'],
  'focus.breakMinutes': ['settings', 'Break', '', 'minutes'],
  'focus.rounds': ['settings', 'Rounds', '0 keeps going until you stop it.', 'rounds'],
  'focus.pingJoined': ['settings', 'Ping people who joined', 'Tags everyone who used !join at each break and focus session.'],
  'focus.pauseReminders': ['settings', 'Pause timed reminders while working'],
  'focus.clearTasksOnStream': ['settings', 'Clear my task list when a stream starts'],

  'nudges.sameTitle': ['settings', 'Same title as last stream'],
  'nudges.staleInfo': ['settings', 'Stream info may be outdated'],
  'nudges.staleHours': ['settings', 'Outdated after', '', 'hours'],
  'nudges.ads': ['settings', 'Ads coming up'],
  'nudges.adMinutes': ['settings', 'Show ad pop-up', '', 'minutes before'],
  'nudges.break': ['settings', 'Time for a break'],
  'nudges.breakAfterMinutes': ['settings', 'First break reminder after', '', 'minutes live'],
  'nudges.breakRepeatMinutes': ['settings', 'Then again every', '', 'minutes'],
  'nudges.micMuted': ['settings', 'Mic is muted'],
  'nudges.micSource': ['settings', 'Mic source in OBS'],
  'nudges.micSeconds': ['settings', 'Mic reminder after', '', 'seconds muted'],
  'nudges.raid': ['settings', 'Incoming raid'],
  'nudges.followBots': ['settings', 'Possible follow bots'],
  'nudges.repeatOffender': ['settings', 'Repeat rule breaker'],
  'nudges.minGapMinutes': ['settings', 'Time between pop-ups', '', 'minutes'],

  'popups.corner': ['settings', 'Pop-up corner'],
  'popups.screen': ['settings', 'Pop-up monitor', '0 is your main monitor.'],
  'popups.sizePercent': ['settings', 'Pop-up size', '', '%'],
  'popups.seconds': ['settings', 'Pop-ups stay for', '', 'seconds'],

  'ads.before': ['says', 'Warn chat before ads'],
  'ads.beforeMinutes': ['says', 'Warn chat', '', 'minutes before'],
  'ads.start': ['says', 'Tell chat when ads start'],
  'ads.after': ['says', 'Tell chat when ads end'],

  'thanks.maxPerMinute': ['says', 'Max thank-yous per minute', 'Any extra are combined into one message.'],
  'thanks.minBits': ['says', 'Minimum bits to thank', '', 'bits'],
  'thanks.shoutoutRaiders': ['says', 'Shout out raiders'],

  'welcomes.firstTime': ['says', 'Welcome first-time chatters'],
  'welcomes.regulars': ['says', 'Welcome regulars back'],
  'welcomes.maxPerFiveMinutes': ['says', 'Max welcomes per 5 minutes'],

  'moderation.keepText': ['moderation', 'Save deleted messages'],
  'moderation.links.allowedSites': ['moderation', 'Allowed sites'],
  'moderation.links.permitSeconds': ['moderation', '!permit lasts', '', 'seconds'],
  'moderation.caps.percent': ['moderation', 'Capitals', '', '% of letters'],
  'moderation.caps.minLetters': ['moderation', 'Minimum length for caps filter', '', 'letters'],
  'moderation.repeats.times': ['moderation', 'Same message', '', 'times'],
  'moderation.repeats.seconds': ['moderation', 'Repeats within', '', 'seconds'],
  'moderation.symbols.percent': ['moderation', 'Symbols', '', '% of the message'],
  'moderation.symbols.minLength': ['moderation', 'Minimum length for symbol filter', '', 'characters'],
  'moderation.emotes.max': ['moderation', 'Max emotes per message', '', 'emotes'],

  'stats.days': ['stats', 'Compare the last', '', 'days'],
  'stats.raidAdjusted': ['stats', 'Exclude raids from viewer counts'],

  'redeems': ['alerts', 'Channel point redeems'],
  'scenes': ['alerts', 'Scene rules'],

  'general.streamTypes': ['settings', 'Stream types', ''],
  'setups': ['settings', 'Stream setups', 'Switch with !mode in chat.'],
  'general.typeByCategory': ['settings', 'Type from category', 'Sets the stream type from your category.'],
  'youTube.mirrorTitle': ['settings', 'Update YouTube title too'],
  'youTube.thank': ['settings', 'Thank YouTube members and Super Chats'],
  'general.useBotAccount': ['settings', 'Use the bot account in chat', 'When off, the bot chats from your account.'],
  'general.pollSeconds': ['settings', 'Length of a !poll', '', 'seconds'],
  'panel.passwordOn': ['settings', 'Password lock'],
  'panel.hideNumbers': ['settings', 'Hide numbers', 'Hides viewer counts and stats.'],
  'panel.clock24': ['settings', '24-hour clock'],
  'panel.dateLanguage': ['settings', 'Date format', '']
};

const filterNames = { links: 'Links', caps: 'Caps', repeats: 'Repeated messages', symbols: 'Symbol spam', emotes: 'Emote spam' };
for (const [id, name] of Object.entries(filterNames)) {
  const path = 'moderation.' + id + '.';
  list[path + 'state'] = ['moderation', name, 'Log only keeps a record without deleting anything.'];
  list[path + 'exempt'] = ['moderation', name + ': skip'];
  list[path + 'exemptPeople'] = ['moderation', name + ': skip these people'];
  list[path + 'scope'] = ['moderation', name + ': applies'];
  list[path + 'timeoutSeconds'] = ['moderation', name + ': time out for', '0 for no timeout.', 'seconds'];
  list[path + 'note'] = ['moderation', name + ': say why in chat'];
}

const alertNames = { follow: 'Follow', sub: 'Sub', resub: 'Resub', gift: 'Gift sub', giftBomb: 'Gift bomb', bits: 'Bits', raid: 'Raid', redeem: 'Redeem' };
for (const [id, name] of Object.entries(alertNames)) {
  const path = 'alerts.' + id + '.';
  list[path + 'on'] = ['alerts', name + ' alert'];
  list[path + 'image'] = ['alerts', name + ' alert: picture'];
  list[path + 'seconds'] = ['alerts', name + ' alert: on screen for', '', 'seconds'];
  list[path + 'position'] = ['alerts', name + ' alert: position'];
  list[path + 'font'] = ['alerts', name + ' alert: font'];
  list[path + 'textSize'] = ['alerts', name + ' alert: text size', '', 'px'];
  list[path + 'color'] = ['alerts', name + ' alert: text color'];
  // Only these come with a number.
  if (['resub', 'giftBomb', 'bits', 'raid'].includes(id)) list[path + 'minimum'] = ['alerts', name + ' alert: minimum amount', ''];
}

export const optionPaths = Object.keys(list);

export function describe(path) {
  const [page, name, help = '', unit = ''] = list[path];
  return { page, name, help, unit };
}

export const roleNames = {
  everyone: 'Everyone', sub: 'Subs', vip: 'VIPs', regular: 'Regulars', mod: 'Mods', editor: 'Editors', streamer: 'Laggieo'
};

const choiceNames = {
  topLeft: 'Top left', topRight: 'Top right', bottomLeft: 'Bottom left', bottomRight: 'Bottom right',
  off: 'Off', watch: 'Log only', delete: 'Delete',
  always: 'Always', live: 'While live', firstTimers: 'First-time chatters',
  message: 'Send a message', alert: 'Show an alert', popup: 'Show me a pop-up', break: 'Start a break',
  focusBreak: 'A break starts', focusWork: 'Work starts', focusEnd: 'The timer ends',
  adStart: 'Ads start', adEnd: 'Ads end', sceneLive: 'A scene is on for a while',
  english: 'English, 4 May 2025', americanEnglish: 'American English, May 4, 2025', dutch: 'Dutch', french: 'French', german: 'German',
  italian: 'Italian', portuguese: 'Portuguese', spanish: 'Spanish',
  sunday: 'Sunday', monday: 'Monday', tuesday: 'Tuesday', wednesday: 'Wednesday', thursday: 'Thursday', friday: 'Friday', saturday: 'Saturday'
};

export const choiceName = value => choiceNames[value] ?? roleNames[value] ?? value;
