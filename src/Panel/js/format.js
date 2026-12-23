// Dates, times and numbers the way she reads them.
import { el } from './dom.js';
import { settings } from './store.js';

const locales = {
  english: 'en-GB', americanEnglish: 'en-US', dutch: 'nl-NL', french: 'fr-FR', german: 'de-DE',
  italian: 'it-IT', portuguese: 'pt-BR', spanish: 'es-ES'
};
const locale = () => locales[settings.value('panel.dateLanguage')];
const hour12 = () => !settings.value('panel.clock24');

export const time = when => new Date(when).toLocaleTimeString(locale(), { hour: 'numeric', minute: '2-digit', hour12: hour12() });
export const date = when => new Date(when).toLocaleDateString(locale(), { day: 'numeric', month: 'short', year: 'numeric' });
export const dateTime = when => date(when) + ', ' + time(when);
export const count = number => number.toLocaleString();
export const plural = (number, one, many = one + 's') => count(number) + ' ' + (number === 1 ? one : many);

export function ago(when) {
  const minutes = Math.floor((Date.now() - new Date(when)) / 60000);
  if (minutes < 1) return 'just now';
  if (minutes < 60) return minutes + ' min ago';
  if (minutes < 60 * 24) return Math.floor(minutes / 60) + ' h ago';
  if (minutes < 60 * 24 * 14) return plural(Math.floor(minutes / 1440), 'day') + ' ago';
  return date(when);
}

export function span(minutes) {
  if (minutes < 60) return minutes + ' min';
  const hours = Math.floor(minutes / 60), rest = minutes % 60;
  return rest ? hours + ' h ' + rest + ' min' : hours + ' h';
}

export function clock(seconds) {
  const left = Math.max(0, Math.ceil(seconds)), hours = Math.floor(left / 3600);
  const minutes = Math.floor(left % 3600 / 60), two = n => String(n).padStart(2, '0');
  return hours ? hours + ':' + two(minutes) + ':' + two(left % 60) : minutes + ':' + two(left % 60);
}

// Viewer counts and stats: blank while Hide numbers is on.
export const number = text => el('span', { class: 'num', text });

// Any number inside a sentence is blanked too while Hide numbers is on.
export const figures = text => el('span', {}, text.split(/([+-]?\d[\d.,:]*%?(?<![.,:]))/).map((part, i) => i % 2 ? number(part) : part));
