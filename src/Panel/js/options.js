// The name, page and help line of every option. Fields and the panel-wide search both read it.
// path: [page, name, help, unit]
const list = {
  'general.regularStreams': ['people', 'Streams to count as a regular', '', 'streams'],
  'general.attendMinutes': ['people', 'Time needed for a stream to count', '', 'minutes'],

  'focus.workMinutes': ['settings', 'Work', '', 'minutes'],
  'focus.breakMinutes': ['settings', 'Break', '', 'minutes'],
  'focus.rounds': ['settings', 'Rounds', '0 means until you stop it.', 'rounds'],
  'focus.pingJoined': ['settings', 'Ping people who joined', 'Tags everyone who used !join when a break or work phase starts.'],
  'focus.pauseReminders': ['settings', 'Hold timed reminders during work'],
  'focus.clearTasksOnStream': ['settings', 'Clear my task list when a stream starts'],

  'nudges.sameTitle': ['settings', 'Same title as last stream'],
  'nudges.staleInfo': ['settings', 'Stream info hasn’t changed for a while'],
  'nudges.staleHours': ['settings', 'Stream info is old after', '', 'hours'],
  'nudges.ads': ['settings', 'Ads are coming'],
  'nudges.adMinutes': ['settings', 'Ad nudge comes', '', 'minutes before'],
  'nudges.break': ['settings', 'Break is due'],
  'nudges.breakAfterMinutes': ['settings', 'First break nudge after', '', 'minutes live'],
  'nudges.breakRepeatMinutes': ['settings', 'Then again every', '', 'minutes'],
  'nudges.micMuted': ['settings', 'Mic is muted'],
  'nudges.micSource': ['settings', 'Mic source in OBS'],
  'nudges.micSeconds': ['settings', 'Mic nudge after', '', 'seconds muted'],
  'nudges.raid': ['settings', 'A raid arrived'],
  'nudges.followBots': ['settings', 'Possible follow bots'],
  'nudges.repeatOffender': ['settings', 'One person keeps getting caught'],
  'nudges.minGapMinutes': ['settings', 'Shortest gap between nudges', 'Nudges in the gap wait on Home.', 'minutes'],

  'popups.corner': ['settings', 'Pop-up corner'],
  'popups.screen': ['settings', 'Pop-up screen', '0 is your main screen.'],
  'popups.sizePercent': ['settings', 'Pop-up size', '', '%'],
  'popups.seconds': ['settings', 'Pop-ups stay for', '', 'seconds'],

  'ads.before': ['says', 'Say when ads are coming'],
  'ads.beforeMinutes': ['says', 'Ad warning comes', '', 'minutes before'],
  'ads.start': ['says', 'Say when ads start'],
  'ads.after': ['says', 'Say when ads are over'],

  'thanks.maxPerMinute': ['says', 'Most thank-yous a minute', 'Extra names are thanked together in one line.'],
  'thanks.minBits': ['says', 'Smallest cheer to thank', '', 'bits'],
  'thanks.shoutoutRaiders': ['says', 'Shout out raiders'],

  'welcomes.firstTime': ['says', 'Welcome first-time chatters'],
  'welcomes.regulars': ['says', 'Welcome regulars back'],
  'welcomes.maxPerFiveMinutes': ['says', 'Most welcomes in 5 minutes'],

  'moderation.keepText': ['moderation', 'Keep the text of removed messages'],
  'moderation.links.allowedSites': ['moderation', 'Sites anyone may link to'],
  'moderation.links.permitSeconds': ['moderation', 'A permit lasts', '', 'seconds'],
  'moderation.caps.percent': ['moderation', 'Capitals', '', '% of letters'],
  'moderation.caps.minLetters': ['moderation', 'Shortest message to check for capitals', '', 'letters'],
  'moderation.repeats.times': ['moderation', 'Same message', '', 'times'],
  'moderation.repeats.seconds': ['moderation', 'Repeats count within', '', 'seconds'],
  'moderation.symbols.percent': ['moderation', 'Symbols', '', '% of the message'],
  'moderation.symbols.minLength': ['moderation', 'Shortest message to check for symbols', '', 'characters'],
  'moderation.emotes.max': ['moderation', 'Most emotes in one message', '', 'emotes'],

  'stats.days': ['stats', 'Compare streams from the last', '', 'days'],
  'stats.raidAdjusted': ['stats', 'Leave raids out of viewer numbers'],

  'redeems': ['alerts', 'Channel point redeems'],
  'scenes': ['alerts', 'Scene rules'],

  'general.streamTypes': ['settings', 'Stream types', 'Used to compare streams in Stats.'],
  'setups': ['settings', 'Stream setups', 'For !mode in chat. Blank parts are left as they are.'],
  'general.typeByCategory': ['settings', 'Type from category', 'Sets the stream type when the category changes.'],
  'youTube.mirrorTitle': ['settings', 'Copy title changes to YouTube'],
  'youTube.thank': ['settings', 'Thank YouTube members and Super Chats'],
  'general.useBotAccount': ['settings', 'Chat as the bot account', 'Off means the bot chats as you.'],
  'general.pollSeconds': ['settings', 'Length of a !poll', '', 'seconds'],
  'panel.passwordOn': ['settings', 'Password lock'],
  'panel.hideNumbers': ['settings', 'Hide numbers', 'Blanks viewer counts and stats, for when OBS itself is on stream.'],
  'panel.clock24': ['settings', '24-hour clock'],
  'panel.dateLanguage': ['settings', 'Language of dates', 'For the panel and for dates in chat.']
};

const filterNames = { links: 'Links', caps: 'Caps', repeats: 'Repeated messages', symbols: 'Symbol spam', emotes: 'Emote spam' };
for (const [id, name] of Object.entries(filterNames)) {
  const path = 'moderation.' + id + '.';
  list[path + 'state'] = ['moderation', name, 'Watch writes down what would be deleted and deletes nothing.'];
  list[path + 'exempt'] = ['moderation', name + ': never check'];
  list[path + 'exemptPeople'] = ['moderation', name + ': never check these people'];
  list[path + 'scope'] = ['moderation', name + ': check'];
  list[path + 'timeoutSeconds'] = ['moderation', name + ': also time out for', '0 means no timeout.', 'seconds'];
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
  if (['resub', 'giftBomb', 'bits', 'raid'].includes(id)) list[path + 'minimum'] = ['alerts', name + ' alert: smallest amount', '0 means every one.'];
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
  off: 'Off', watch: 'Watch', delete: 'Delete',
  always: 'Always', live: 'Only while live', firstTimers: 'Only first-time chatters',
  message: 'Send a message', alert: 'Show an alert', popup: 'Show me a pop-up', break: 'Start a break',
  focusBreak: 'A break starts', focusWork: 'Work starts', focusEnd: 'The timer ends',
  adStart: 'Ads start', adEnd: 'Ads are over', sceneLive: 'A scene stays on',
  english: 'English, 4 May 2025', americanEnglish: 'American English, May 4, 2025', dutch: 'Dutch', french: 'French', german: 'German',
  italian: 'Italian', portuguese: 'Portuguese', spanish: 'Spanish',
  sunday: 'Sunday', monday: 'Monday', tuesday: 'Tuesday', wednesday: 'Wednesday', thursday: 'Thursday', friday: 'Friday', saturday: 'Saturday'
};

export const choiceName = value => choiceNames[value] ?? roleNames[value] ?? value;
