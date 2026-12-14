// notification-manager.js - server-backed notifications for Java Master
(function () {
    'use strict';

    // Pages that show a notification list listen for this event instead of
    // asking the API on their own. The detail carries the latest list and the
    // unread total, so the list, the pill and the bell stay on the same values.
    const CHANGE_EVENT = 'jm:notifications-changed';

    let lastSnapshot = null;
    let lastUnread = null;
    let lastSignature = null;      // null until the first response is applied
    let pollTimer = null;
    let requestSeq = 0;            // every request gets a higher number
    let appliedSeq = 0;            // responses up to this number were applied

    function normalize(data) {
        const notifications = (data && data.notifications || []).map(n => ({
            id: n.id,
            message: n.message,
            icon: n.icon,
            type: n.type,
            timestamp: n.createdAt,
            read: n.isRead
        }));

        return {
            notifications,
            // The server sends the account's unread total. The list is only a
            // fallback, so an older API still shows a correct badge.
            unread: typeof data?.unread === 'number'
                ? data.unread
                : notifications.filter(n => !n.read).length,
            signature: signatureOf(notifications)
        };
    }

    // Changes whenever something the list shows changes, including a delete
    // followed by a new notification that leaves the unread count alone. The
    // rows are sorted first so an unstable tie in the server's ordering does
    // not announce the same list again on every poll.
    function signatureOf(list) {
        return list.map(n => n.id + (n.read ? ':read' : ':unread')).sort().join(',');
    }

    function requestSnapshot() {
        const seq = ++requestSeq;
        // Use the shared API helper so an expired cookie follows the same
        // login redirect and error shape as the rest of the app.
        return api('/notifications').then(data => ({
            seq,
            snapshot: normalize(data)
        }));
    }

    function setBadge(unread) {
        const badge = document.getElementById('notificationBadge');
        if (badge) badge.classList.toggle('hidden', unread === 0);
    }

    function playNotificationSound() {
        if (localStorage.getItem('notificationSoundsEnabled') === 'false') return;
        const sound = new Audio('/sounds/hint_sound-efx.wav');
        sound.volume = 0.35;
        sound.play().catch(() => { /* autoplay may be blocked */ });
    }

    function announce(snapshot, reason) {
        window.dispatchEvent(new CustomEvent(CHANGE_EVENT, {
            detail: {
                reason,
                notifications: snapshot.notifications,
                unread: snapshot.unread,
                signature: snapshot.signature
            }
        }));
    }

    // Reads the newest applied response. A response that started before one we
    // already applied is dropped, so a slow poll cannot put the page back on
    // older data.
    async function readSnapshot() {
        const { seq, snapshot } = await requestSnapshot();
        if (seq > appliedSeq) {
            appliedSeq = seq;
            lastSnapshot = snapshot;
            lastSignature = snapshot.signature;
            lastUnread = snapshot.unread;
            setBadge(snapshot.unread);
        }
        return lastSnapshot || snapshot;
    }

    async function updateBadge(options = {}) {
        try {
            const { seq, snapshot } = await requestSnapshot();
            // A newer response already landed and announced its own result, so
            // hand back that data rather than older rows.
            if (seq <= appliedSeq) return lastSnapshot;
            appliedSeq = seq;
            lastSnapshot = snapshot;

            const changed = snapshot.signature !== lastSignature;
            const unreadChanged = lastUnread !== null && snapshot.unread !== lastUnread;
            const increased = lastUnread !== null && snapshot.unread > lastUnread;

            lastSignature = snapshot.signature;
            lastUnread = snapshot.unread;
            setBadge(snapshot.unread);

            // A new notification appeared since the last check. Do not play the
            // sound when the learner marks something unread themselves.
            if (!options.silent && increased && snapshot.unread > 0) playNotificationSound();

            // Announce when either the visible rows or the account's unread
            // total changed. The total can move while the newest 50 rows stay
            // the same (an older notification was read elsewhere), and the open
            // list still needs the new pill. A mutation forces the announcement.
            if (changed || unreadChanged || options.force)
                announce(snapshot, options.reason || 'poll');

            return snapshot;
        } catch (e) {
            console.error('Could not refresh notifications', e);
            return null;
        }
    }

    // A change is not finished until the list and the bell agree again, so each
    // one re-reads the account's notifications once on success. If that read
    // fails, the caller still learns the change was saved and can say so
    // instead of showing the old list as if nothing happened.
    async function change(path, options, reason) {
        const result = await api(path, options);
        const snapshot = await updateBadge({ silent: true, force: true, reason });
        return { result, snapshot };
    }

    window.NotificationManager = {
        // The latest list plus the account's unread total.
        async getSummary() {
            return readSnapshot();
        },

        async getAll() {
            const snapshot = await readSnapshot();
            return snapshot.notifications;
        },

        async getUnreadCount() {
            const snapshot = await readSnapshot();
            return snapshot.unread;
        },

        markAllRead() {
            return change('/notifications/read', { method: 'POST' }, 'read-all');
        },

        markRead(id) {
            return change('/notifications/' + encodeURIComponent(id) + '/read',
                { method: 'POST' }, 'read');
        },

        markUnread(id) {
            return change('/notifications/' + encodeURIComponent(id) + '/unread',
                { method: 'POST' }, 'unread');
        },

        deleteOne(id) {
            return change('/notifications/' + encodeURIComponent(id),
                { method: 'DELETE' }, 'delete');
        },

        clearAll() {
            return change('/notifications', { method: 'DELETE' }, 'clear-all');
        },

        updateBadge,

        formatTime(timestamp) {
            const now = new Date();
            const notifTime = new Date(timestamp);
            const diffMs = now - notifTime;
            const diffMins = Math.floor(diffMs / 60000);
            const diffHours = Math.floor(diffMs / 3600000);
            const diffDays = Math.floor(diffMs / 86400000);

            if (diffMins < 1) return 'Just now';
            if (diffMins < 60) return `${diffMins} minute${diffMins > 1 ? 's' : ''} ago`;
            if (diffHours < 24) return `${diffHours} hour${diffHours > 1 ? 's' : ''} ago`;
            if (diffDays < 7) return `${diffDays} day${diffDays > 1 ? 's' : ''} ago`;
            return notifTime.toLocaleDateString();
        }
    };

    // Near-live updates without a WebSocket: check while the tab is visible.
    function startPolling() {
        if (pollTimer) return;
        NotificationManager.updateBadge({ silent: true });   // show the badge on load, not 20s later
        pollTimer = setInterval(function () {
            if (document.visibilityState === 'visible') NotificationManager.updateBadge();
        }, 20000);

        document.addEventListener('visibilitychange', function () {
            if (document.visibilityState === 'visible') NotificationManager.updateBadge();
        });
    }

    window.addEventListener('DOMContentLoaded', startPolling);
})();
