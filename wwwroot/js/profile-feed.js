// Recent activity, announcements and account status for Profile's Feed tab.
// The panel components are ported from the reference dashboard; the data is
// already in our API (notifications + /me), so no extra endpoint is needed.
(function () {
    'use strict';

    const ICONS = {
        activity: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 14l4-4 3 3 6-6 3 3"/><path d="M4 20h16"/></svg>',
        megaphone: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 11v2a1 1 0 0 0 1 1h2l4 4V6L6 10H4a1 1 0 0 0-1 1z"/><path d="M14 8a4 4 0 0 1 0 8"/><path d="M17 5a8 8 0 0 1 0 14"/></svg>',
        user: '<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/></svg>',
        rank: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M8 21h8M12 17v4"/><path d="M7 4h10v5a5 5 0 0 1-10 0z"/><path d="M7 5H4v2a3 3 0 0 0 3 3M17 5h3v2a3 3 0 0 1-3 3"/></svg>',
        calendar: '<svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="16" rx="2"/><path d="M16 3v4M8 3v4M3 11h18"/></svg>',
        flame: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3c1 3 4 4 4 8a4 4 0 0 1-8 0c0-1 .5-2 1-3 0 2 1 2.5 1.5 3-.5-3 1-5 1.5-8z"/><path d="M12 21a6 6 0 0 0 6-6c0-2-1-4-2-5"/><path d="M12 21a6 6 0 0 1-6-6c0-2 1-4 2-5"/></svg>',
        coin: '<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="8"/><path d="M12 8v8M9.5 9.5h4a1.5 1.5 0 0 1 0 3h-3a1.5 1.5 0 0 0 0 3h4"/></svg>'
    };

    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    }

    function panel(title, iconSvg, live) {
        const card = el('section', 'jm-panel');
        const head = el('div', 'jm-panel-head');
        const icon = el('span', 'jm-panel-icon');
        icon.innerHTML = iconSvg;
        head.append(icon, el('h3', null, title));
        if (live) head.appendChild(el('span', 'jm-panel-live'));
        card.appendChild(head);
        return card;
    }

    function formatJoined(value) {
        if (!value) return '';
        const date = new Date(value);
        if (isNaN(date)) return value;
        return date.toLocaleDateString('en-US', {
            month: 'short', day: 'numeric', year: 'numeric'
        });
    }

    function statusRow(iconSvg, label, value) {
        const row = el('div', 'jm-status-row');
        const icon = el('span', 'jm-status-icon');
        icon.innerHTML = iconSvg;
        row.append(icon, el('span', 'jm-status-label', label), el('span', 'jm-status-value', value));
        return row;
    }

    function retryButton(handler) {
        const retry = el('button', 'jm-feed-retry', 'Try again');
        retry.type = 'button';
        retry.addEventListener('click', handler);
        return retry;
    }

    function errorNote(message) {
        const box = el('div', 'jm-panel-empty jm-feed-error');
        box.appendChild(el('strong', null, message));
        box.appendChild(retryButton(render));
        return box;
    }

    async function render() {
        const host = document.getElementById('profileFeed');
        if (!host) return;

        const dash = el('div', 'feed-dashboard');

        // ---- Activity panel ----
        const activity = panel('Activity', ICONS.activity, true);
        const list = el('ul', 'jm-activity-list');
        activity.appendChild(list);

        const foot = el('a', 'jm-panel-foot', 'View all notifications');
        foot.href = '/pages/Notifications.html';
        activity.appendChild(foot);

        // ---- Right rail ----
        const rail = el('div', 'feed-rail');

        const announcements = panel('Announcements', ICONS.megaphone, false);
        const annEmpty = el('div', 'jm-panel-empty');
        annEmpty.innerHTML = '<strong>None</strong>';
        announcements.appendChild(annEmpty);

        const status = panel('Status', ICONS.user, false);
        const statusList = el('div', 'jm-status-list');
        status.appendChild(statusList);

        rail.append(announcements, status);
        dash.append(activity, rail);
        host.replaceChildren(dash);

        // ---- Data: both calls are already used elsewhere in the app ----
        const [meResult, noteResult] = await Promise.allSettled([
            JM.me(),
            NotificationManager.getAll()
        ]);

        const meFailed = meResult.status === 'rejected';
        const notesFailed = noteResult.status === 'rejected';
        const me = meFailed ? null : meResult.value;

        // A failed call is not the same as an empty account, so it gets its
        // own message and a way to try again.
        if (meFailed && notesFailed) {
            host.replaceChildren(errorNote('Could not load your feed.'));
            return;
        }

        if (notesFailed) {
            list.replaceWith(errorNote('Could not load activity.'));
        } else {
            const notes = noteResult.value || [];

            if (notes.length === 0) {
                const empty = el('div', 'jm-panel-empty');
                empty.innerHTML = '<strong>No activity yet</strong>' +
                    '<span>Finish a lesson or a deck to start your feed.</span>';
                list.replaceWith(empty);
            } else {
                notes.slice(0, 5).forEach(function (note) {
                    const item = el('li', 'jm-activity-item');
                    item.appendChild(el('span', 'jm-activity-icon', note.icon || '\u2022'));

                    const body = el('div', 'jm-activity-body');
                    body.appendChild(el('p', null, note.message));
                    const time = document.createElement('time');
                    time.textContent = NotificationManager.formatTime(note.timestamp);
                    body.appendChild(time);

                    item.appendChild(body);
                    list.appendChild(item);
                });
            }
        }

        statusList.append(
            statusRow(ICONS.rank, 'Rank', me ? ((me.rank && me.rank.name) || 'Starter') : '\u2014'),
            statusRow(ICONS.calendar, 'Joined', formatJoined(me && me.joinedDate) || '\u2014'),
            statusRow(ICONS.flame, 'Best streak',
                me ? String(me.bestStreak || 0) + ' days' : '\u2014')
        );

        if (meFailed) status.appendChild(errorNote('Could not load your status.'));
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', render);
    } else {
        render();
    }
})();
