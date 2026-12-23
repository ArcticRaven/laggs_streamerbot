// Follows, subs, gifts, bits and raids in words, after a name: "gifted 5 subs".
import { count, plural } from './format.js';

export function supportText({ kind, amount, detail }) {
  switch (kind) {
    case 'follow': return 'followed';
    case 'sub': return 'subscribed';
    case 'resub': return 'resubscribed, ' + plural(amount, 'month');
    case 'gift': return detail ? 'gifted a sub to ' + detail : 'gifted a sub';
    case 'giftbomb': return 'gifted ' + plural(amount, 'sub');
    case 'cheer': return 'cheered ' + plural(amount, 'bit');
    case 'raid_in': return 'raided with ' + count(amount);
    case 'member': return detail === 'gifted' ? 'gifted ' + plural(amount, 'membership') : 'became a YouTube member';
    case 'superchat': return detail ? 'sent a Super Chat, ' + detail : 'sent a Super Chat';
  }
  return kind;
}
