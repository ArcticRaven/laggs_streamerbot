// Which messages a command can answer with, for the Commands page. A star takes every key that starts that way.
import { messages } from './store.js';

const wording = {
  addcom: ['customSaved', 'customTaken', 'customHelp'],
  category: ['streamInfoCategory*'],
  cleardone: ['tasksDoneCleared'],
  cleartasks: ['tasksCleared'],
  clip: ['commandsClip*'],
  commands: ['commandsList'],
  cowork: ['focusCowork'],
  delcom: ['customRemoved', 'customMissing', 'customBuiltIn'],
  done: ['taskDone', 'taskWhich', 'taskViewer'],
  edit: ['taskEdited', 'taskTooLong', 'taskWhich'],
  editcom: ['customSaved', 'customSavedOff', 'customMissing', 'customBuiltIn', 'customHelp'],
  editor: ['commandsEditor*'],
  endstream: ['endstream*'],
  focus: ['focusWork', 'focusBreak', 'focusPing*', 'focusDone*', 'focusAlready', 'focusHelp'],
  followage: ['followage*'],
  forgetme: ['forget*'],
  join: ['focusJoined'],
  leave: ['focusLeft'],
  lurk: ['commandsLurk'],
  marker: ['commandsMarker*'],
  mod: ['commandsMod*'],
  mode: ['streamInfoMode*'],
  mutebot: ['commandsMute*'],
  note: ['moderationNoName', 'moderationNoteSaved', 'moderationNoteHelp', 'moderationNoteLong', 'moderationWhisperOnly'],
  notes: ['moderationNoName', 'moderationTotals', 'moderationNoNotes'],
  phrase: ['phrase*'],
  pause: ['focusPaused', 'focusAlreadyPaused'],
  permit: ['moderationPermit*', 'moderationNoName'],
  poll: ['commandsPoll*'],
  psst: ['psst*'],
  rememberme: ['remember*'],
  remind: ['remind*'],
  remove: ['taskRemoved', 'taskWhich'],
  resume: ['focusResumed', 'focusNotPaused'],
  rules: ['commandsRules'],
  so: ['shoutout*'],
  sos: ['sos*'],
  stats: ['stats*'],
  stopfocus: ['focusStopped'],
  tags: ['streamInfoTags*'],
  task: ['taskAdded', 'taskFull', 'taskTooLong', 'taskNoText', 'taskViewer'],
  tasks: ['taskList*'],
  timer: ['focusStatus*', 'focusNone'],
  title: ['streamInfoTitle*'],
  undo: ['streamInfoUndo*'],
  unlurk: ['commandsUnlurk'],
  unmutebot: ['commandsUnmute'],
  uptime: ['commandsUptime*'],
  watchtime: ['watchtime*']
};

export function wordingFor(command) {
  const keys = [...messages.items.keys()];
  return (wording[command] ?? []).flatMap(name =>
    name.endsWith('*') ? keys.filter(k => k.startsWith(name.slice(0, -1))) : keys.filter(k => k === name));
}
