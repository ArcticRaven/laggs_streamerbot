// In menu order: what she opens every stream first, what she sets once last.
export const pages = [
  { id: 'home', name: 'Home', load: () => import('./pages/home.js') },
  { id: 'people', name: 'People', load: () => import('./pages/people.js') },
  { id: 'moderation', name: 'Moderation', load: () => import('./pages/moderation.js') },
  { id: 'stats', name: 'Stats', load: () => import('./pages/stats.js') },
  { id: 'says', name: 'What the bot says', load: () => import('./pages/says.js') },
  { id: 'alerts', name: 'Alerts', load: () => import('./pages/alerts.js') },
  { id: 'settings', name: 'Settings', load: () => import('./pages/settings.js') }
];

// Addresses from before these pages were folded together: [page, part to open].
export const moved = {
  commands: ['says'], messages: ['says', 'all-messages'], timers: ['says', 'timed-reminders'],
  firstrun: ['settings', 'firstrun'], setup: ['settings'], updates: ['settings', 'version']
};

// Parts of a page the search can open, besides options, commands and messages: [page, part, name, other words].
export const places = [
  ['home', 'category', 'Pinned categories', 'last streamed pin game'],
  ['home', 'tasks', 'My tasks', 'to do list'],
  ['home', 'focus', 'Focus timer', 'work break pomodoro'],
  ['home', 'bot', 'The bot', 'mute quiet pause pop-ups welcomes restart'],
  ['people', 'mods', 'Mods', 'moderators'],
  ['people', 'editors', 'Editors', ''],
  ['people', 'enders', 'Who can end the stream', 'endstream emergency'],
  ['people', 'regulars', 'Regulars', ''],
  ['people', 'ignored', 'Ignored accounts', 'other bots'],
  ['moderation', 'lists', 'Word lists', 'banned blocked words'],
  ['moderation', 'filters', 'Links, caps and spam', 'filters'],
  ['moderation', 'allowed', 'Always allowed', 'never deleted'],
  ['moderation', 'try', 'Try a message', 'test'],
  ['moderation', 'import', 'Bring in a list', 'import file twitch blocked terms'],
  ['stats', 'compare', 'Compare streams', 'moments'],
  ['stats', 'planner', 'Planner', 'week schedule suggestions'],
  ['stats', 'experiments', 'Experiments', ''],
  ['stats', 'goals', 'Goals', ''],
  ['stats', 'community', 'Community', 'regulars missing lately'],
  ['stats', 'export', 'Save everything', 'export spreadsheet'],
  ['stats', 'count', 'What to count', 'what the words mean typical usual range'],
  ['says', 'your-commands', 'Commands', 'your own built-in'],
  ['says', 'timed-reminders', 'Timed reminders', 'timers'],
  ['says', 'all-messages', 'Messages', 'wording'],
  ['says', 'about-welcomes', 'Welcomes', ''],
  ['says', 'about-thanks', 'Thank-yous', 'follows subs bits raids'],
  ['says', 'about-ads', 'Ads', ''],
  ['alerts', 'overlay', 'Show alerts in OBS', 'overlay browser source address'],
  ['alerts', 'pictures', 'Pictures', 'images'],
  ['settings', 'firstrun', 'First steps', 'get everything working'],
  ['settings', 'focus', 'Focus timer', 'rounds'],
  ['settings', 'popups', 'Pop-ups for you', 'nudges mic corner look timers'],
  ['settings', 'check', 'Is everything connected?', 'connections check setup'],
  ['settings', 'chat', 'Chat account', 'bot account poll'],
  ['settings', 'youtube', 'YouTube', ''],
  ['settings', 'panel', 'This panel', 'clock dates password open in browser'],
  ['settings', 'version', 'Updates', 'new version go back earlier updates'],
  ['settings', 'backup', 'Backup', 'copies restore'],
  ['settings', 'purge', 'Clear old data', 'delete'],
  ['settings', 'restart', 'Restart', 'windows starts'],
  ['settings', 'help', 'Something’s wrong', 'report logs help']
];
