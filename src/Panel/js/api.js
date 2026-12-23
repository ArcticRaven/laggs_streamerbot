// Every call to the bot goes through here. Refusals arrive as an Error whose message can be shown to her.
let key = sessionStorage.getItem('key');
let session = sessionStorage.getItem('session');
const afterPost = [];
let passwordChange;

export class Locked extends Error {}
export class NoKey extends Error {}
export class Away extends Error {}

// The bot's address carries the key after the #, which never leaves the browser.
export function takeKey() {
  const found = /^#([0-9a-f]{64})$/.exec(location.hash);
  if (!found) return;
  key = found[1];
  sessionStorage.setItem('key', key);
  history.replaceState(null, '', location.pathname);
}

export const panelAddress = () => location.origin + '/#' + key;
export const onPosted = run => afterPost.push(run);

function headers() {
  const all = { Authorization: 'Bearer ' + key };
  if (session) all['X-Session'] = session;
  return all;
}

async function request(path, options) {
  await passwordChange;
  return send(path, options);
}

async function send(path, options = {}) {
  let reply;
  try {
    reply = await fetch('/api/' + path, { ...options, headers: headers(), cache: 'no-store' });
  } catch (e) {
    if (e.name === 'AbortError') throw e;
    throw new Away('The bot isn’t answering right now.');
  }
  if (reply.ok) return reply;
  if (reply.status === 401) throw new NoKey('This page doesn’t have the right key.');
  if (reply.status === 423) {
    dispatchEvent(new Event('locked'));
    throw new Locked('The panel is locked.');
  }
  if (reply.status === 400) throw new Error((await reply.json()).error);
  if (reply.status === 404) throw new Error('This version of the bot can’t do that.');
  throw new Error('That didn’t work. The bot’s log has the details.');
}

export const get = async path => (await request(path)).json();

export async function post(path, body = {}) {
  const reply = await (await request(path, { method: 'POST', body: JSON.stringify(body) })).json();
  afterPost.forEach(run => run());
  return reply;
}

export async function upload(path, file) {
  return (await request(path, { method: 'POST', body: file })).json();
}

export async function unlock(password) {
  const reply = await fetch('/api/unlock', { method: 'POST', headers: headers(), body: JSON.stringify({ password }) });
  if (!reply.ok) return false;
  session = (await reply.json()).session;
  sessionStorage.setItem('session', session);
  return true;
}

// The lock counts as soon as the bot has the password, so other calls wait until this page is unlocked again.
export function setPassword(password) {
  const change = send('password/set', { method: 'POST', body: JSON.stringify({ password }) }).then(() => unlock(password));
  passwordChange = change.catch(() => {});
  return change;
}

// Reads the bot's line stream until it ends. handle gets each { name, data }.
export async function listen(handle) {
  const reader = (await request('events')).body.pipeThrough(new TextDecoderStream()).getReader();
  let rest = '';
  for (;;) {
    const { value, done } = await reader.read();
    if (done) return;
    const lines = (rest + value).split('\n');
    rest = lines.pop();
    for (const line of lines) if (line) handle(JSON.parse(line));
  }
}
