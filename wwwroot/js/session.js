/* Clears everything that belongs to the logged-in user, except data the login page needs. */
window.JMSession = {
    KEEP: ['registeredUsers'],        // exact keys to keep
    KEEP_PREFIX: ['onboarded_'],      // keys starting with these are kept

    clear: function () {
        const self = this;
        Object.keys(localStorage).forEach(function (key) {
            const keep = self.KEEP.includes(key) ||
                         self.KEEP_PREFIX.some(function (p) { return key.indexOf(p) === 0; });
            if (!keep) localStorage.removeItem(key);
        });
        sessionStorage.clear();
    },

    /* Ends the server session (cookie), then clears the browser data. */
    logout: function () {
        var done = function () {
            JMSession.clear();
            window.location.href = '/';
        };
        fetch('/api/auth/logout', { method: 'POST' }).then(done, done);
    },

    /* Ends the server session (cookie), then clears the browser data. */
    logout: function () {
        var done = function () {
            JMSession.clear();
            window.location.href = '/';
        };
        fetch('/api/auth/logout', { method: 'POST' }).then(done, done);
    },

    requireLogin: function () {
        if (!localStorage.getItem('loggedInUsername')) {
            window.location.replace('/');
        }
    }
};

document.addEventListener('click', function (e) {
    var link = e.target.closest && e.target.closest('#logoutBtn');
    if (!link) return;
    if (document.querySelector('.logout-modal-overlay')) return; // modal handles it
    e.preventDefault();
    JMSession.logout();
}, true);