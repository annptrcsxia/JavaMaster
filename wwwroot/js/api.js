async function api(path, options = {}) {
    const res = await fetch('/api' + path, {
        headers: { 'Content-Type': 'application/json' },
        ...options
    });
    const data = await res.json().catch(() => ({}));

    // A missing or expired cookie means "not signed in". Send the learner to
    // the login page, except on public pages, auth calls, and the settings
    // actions where a 401 means "current password is wrong".
    const credentialCheck = path === '/me/password'
        || path === '/me/delete'
        || path === '/me/username';
    if (res.status === 401 && !path.startsWith('/auth/') && !credentialCheck && !isPublicPage()) {
        window.location.replace('/pages/Log in page.html');
    }

    if (!res.ok) {
        const err = new Error(data.error || 'Something went wrong.');
        err.status = res.status;
        err.data = data;
        throw err;
    }
    return data;
}

function isPublicPage() {
    // Browsers keep spaces in a pathname percent-encoded, so decode it before
    // matching "Log in page.html" and "Sign up page.html".
    let path = window.location.pathname;
    try { path = decodeURIComponent(path); } catch (e) { /* keep the raw path */ }
    // Only the landing page and the two sign-in pages are open to visitors.
    // Home is the learner dashboard and needs an account, so a 401 there
    // still sends the visitor to the login page.
    return path === '/' ||
        /index\.html$/i.test(path) ||
        /Log in page\.html$/i.test(path) ||
        /Sign up page\.html$/i.test(path);
}

// The teacher pages live under /teacher/ and share this file. The learner
// pages must not pick up the teacher-only behaviour further down.
function isTeacherPage() {
    return window.location.pathname.toLowerCase().indexOf('/teacher/') === 0;
}

const changedPreferences = new Set();

const JM = {
    me:          ()               => api('/me'),
    signup:      (username, password) => api('/auth/signup', { method: 'POST', body: JSON.stringify({ username, password }) }),
    login:       (username, password, remember) => api('/auth/login', { method: 'POST', body: JSON.stringify({ username, password, remember }) }),
    logout:      ()               => api('/auth/logout', { method: 'POST' }),
    savePreferences(prefs) {
        Object.keys(prefs).forEach(key => changedPreferences.add(key));
        return api('/me/preferences', { method: 'PATCH', body: JSON.stringify(prefs) });
    },
    changeUsername:  (currentPassword, newUsername) => api('/me/username', { method: 'POST', body: JSON.stringify({ currentPassword, newUsername }) }),
    changePassword:  (currentPassword, newPassword) => api('/me/password', { method: 'POST', body: JSON.stringify({ currentPassword, newPassword }) }),
    deleteAccount:   (password)   => api('/me/delete', { method: 'POST', body: JSON.stringify({ password }) }),
    shop:        ()               => api('/shop'),
    buy:         (code, packSize) => api('/shop/buy', { method: 'POST', body: JSON.stringify({ code, packSize }) }),
    daily:       ()               => api('/daily'),
    dailyAnswer: (answer)         => api('/daily/answer', { method: 'POST', body: JSON.stringify({ answer }) }),
    repair:      ()               => api('/streak/repair', { method: 'POST' }),
    saveProfile: (profile)        => api('/me/profile', { method: 'PATCH', body: JSON.stringify(profile) }),
    useItem:     (code, quantity) => api('/me/items/use', { method: 'POST', body: JSON.stringify({ code, quantity }) }),
    notifications: ()             => api('/notifications'),
    markNotificationsRead: ()     => api('/notifications/read', { method: 'POST' }),
    clearNotifications: ()        => api('/notifications', { method: 'DELETE' }),
    decks:        ()               => api('/decks'),
    deck:         (id)             => api('/decks/' + encodeURIComponent(id)),
    createDeck:   (deck)           => api('/decks', { method: 'POST', body: JSON.stringify(deck) }),
    deckByCode:   (code)           => api('/decks/code/' + encodeURIComponent(code)),
    updateDeck:   (id, deck)       => api('/decks/' + encodeURIComponent(id), { method: 'PATCH', body: JSON.stringify(deck) }),
    setDeckShare: (id, share)      => api('/decks/' + encodeURIComponent(id) + '/share', { method: 'PATCH', body: JSON.stringify({ share }) }),
    studyDeck:    (id)             => api('/decks/' + encodeURIComponent(id) + '/study'),
    checkDeck:    (id, answer)     => api('/decks/' + encodeURIComponent(id) + '/check', { method: 'POST', body: JSON.stringify(answer) }),
    revealDeck:   (id, card)       => api('/decks/' + encodeURIComponent(id) + '/reveal', { method: 'POST', body: JSON.stringify(card) }),
    hintDeck:     (id, card)       => api('/decks/' + encodeURIComponent(id) + '/hint', { method: 'POST', body: JSON.stringify(card) }),
    completeDeck: (id, sessionId)  => api('/decks/' + encodeURIComponent(id) + '/complete', { method: 'POST', body: JSON.stringify({ sessionId }) }),
    deckLeaderboard: (id)          => api('/decks/' + encodeURIComponent(id) + '/leaderboard'),
    archiveDeck:  (id, archived)   => api('/decks/' + encodeURIComponent(id) + '/archive', { method: 'PATCH', body: JSON.stringify({ archived }) }),
    deleteDeck:   (id)             => api('/decks/' + encodeURIComponent(id), { method: 'DELETE' }),

    // Teacher quiz builder (Professor/Admin only)
    quizzes:       ()                => api('/quizzes'),
    quiz:          (id)              => api('/quizzes/' + encodeURIComponent(id)),
    createQuiz:    (quiz)            => api('/quizzes', { method: 'POST', body: JSON.stringify(quiz) }),
    updateQuiz:    (id, quiz)        => api('/quizzes/' + encodeURIComponent(id), { method: 'PUT', body: JSON.stringify(quiz) }),
    scheduleQuiz:  (id, scheduledAt) => api('/quizzes/' + encodeURIComponent(id) + '/schedule', { method: 'POST', body: JSON.stringify({ scheduledAt }) }),
    setQuizStatus: (id, status)      => api('/quizzes/' + encodeURIComponent(id) + '/status', { method: 'POST', body: JSON.stringify({ status }) }),
    archiveQuiz:   (id, archived)    => api('/quizzes/' + encodeURIComponent(id) + '/archive', { method: 'PATCH', body: JSON.stringify({ archived }) }),
    quizPlayers:   (id)              => api('/quizzes/' + encodeURIComponent(id) + '/players'),
    quizLive:      (id)              => api('/quizzes/' + encodeURIComponent(id) + '/live'),
    startQuizQuestion:  (id, index)  => api('/quizzes/' + encodeURIComponent(id) + '/question', { method: 'POST', body: JSON.stringify({ index }) }),
    revealQuizQuestion: (id)         => api('/quizzes/' + encodeURIComponent(id) + '/reveal', { method: 'POST' }),

    // Live quiz play (student)
    joinQuiz:      (code, name)      => api('/play/join', { method: 'POST', body: JSON.stringify({ code, name }) }),
    playState:     (playerId)        => api('/play/' + encodeURIComponent(playerId) + '/state'),
    quizPreview:   (code)            => api('/play/preview/' + encodeURIComponent(code)),
    answerQuiz:    (playerId, index, choice, answer) =>
        api('/play/' + encodeURIComponent(playerId) + '/answer',
            { method: 'POST', body: JSON.stringify({ index, choice: choice || 0, answer }) })
};

/*
  The chosen avatar and sound settings belong to the account, not the browser.
  Every signed-in page reads them once, so a new device uses the saved settings
  without first opening Settings. The profile page sets its own avatar, so it
  opts out of the avatar part with JM_OWNS_AVATAR.
*/
function applyAccountPreferences(me) {
    if (!me || !me.preferences) return;
    // An account read that started before a preference change can be stale.
    const keys = {
        musicOn: 'backgroundMusicEnabled',
        sfxOn: 'soundEffectsEnabled',
        notifSoundOn: 'notificationSoundsEnabled'
    };
    for (const [field, key] of Object.entries(keys)) {
        if (!changedPreferences.has(field)) localStorage.setItem(key, me.preferences[field] !== false);
    }
    window.dispatchEvent(new Event('jm:preferences-applied'));
}

async function syncNavbarProfile() {
    if (isPublicPage()) return;
    const el = document.getElementById('navbarAvatar');
    try {
        const me = await JM.me();
        applyAccountPreferences(me);
        if (!window.JM_OWNS_AVATAR && el && me.avatar) el.src = me.avatar;
    } catch (e) {
        console.error('Could not load the profile from the server', e);
    }
}

window.addEventListener('DOMContentLoaded', function () {
    syncNavbarProfile();
});

/* ============================================================
   Teacher pages
   ============================================================ */

function goToStudentProfile() {
    window.location.replace('/pages/Profile.html');
}

// The teacher pages do not all ship a toast element, so this one is built
// here and removed again on its own.
function showTeacherStatus(message) {
    let el = document.getElementById('jmTeacherStatus');
    if (!el) {
        el = document.createElement('p');
        el.id = 'jmTeacherStatus';
        el.setAttribute('role', 'status');
        el.setAttribute('aria-live', 'polite');
        el.style.cssText = 'position:fixed;bottom:24px;left:50%;transform:translateX(-50%);' +
            'margin:0;padding:10px 20px;border-radius:12px;background:#f4e7cf;color:#33261e;' +
            'font-size:14px;font-weight:600;font-family:inherit;line-height:1.4;' +
            'box-shadow:0 10px 26px rgba(0,0,0,.32);z-index:1200;';
        document.body.appendChild(el);
    }
    el.textContent = message;
    clearTimeout(showTeacherStatus.timer);
    showTeacherStatus.timer = setTimeout(function () { el.remove(); }, 6000);
}

// A page only for teachers waits for this before it reads any data. It hands
// back the account for a Professor or an Admin, and null when the visitor may
// not stay: a 401 has already sent them to the login page, and a learner is
// sent back to their profile. A real failure is thrown so the page can show
// its own message.
const JMTeacher = {
    async requireRole() {
        let me;
        try {
            me = await JM.me();
        } catch (err) {
            if (err && err.status === 401) return null;
            if (err && err.status === 403) { goToStudentProfile(); return null; }
            throw err;
        }

        if (me && (me.role === 'Professor' || me.role === 'Admin')) return me;

        goToStudentProfile();
        return null;
    }
};

window.JMTeacher = JMTeacher;

// One logout for every teacher page. The link keeps its href so it still goes
// somewhere if this file fails to load; here it ends the session first and
// only moves to the login page once the server has confirmed it.
if (isTeacherPage()) {
    document.addEventListener('click', async function (e) {
        const link = e.target.closest ? e.target.closest('.dropdown-item.logout') : null;
        if (!link) return;

        e.preventDefault();
        if (link.dataset.signingOut === '1') return;
        link.dataset.signingOut = '1';

        try {
            await JM.logout();
        } catch (err) {
            console.error('Could not end the session cleanly', err);
            // A 401 means the cookie was already gone, so the browser is
            // signed out either way. Anything else (offline, server error)
            // keeps the teacher on the page with a message.
            if (!err || err.status !== 401) {
                delete link.dataset.signingOut;
                showTeacherStatus('Could not log you out. Check your connection and try again.');
                return;
            }
        }

        // Older builds kept the name and password in the browser. Nothing
        // reads them now, so clear whatever is still there.
        try {
            localStorage.removeItem('loggedInUsername');
            localStorage.removeItem('loggedInPassword');
        } catch (err) { /* storage can be blocked; the session is over either way */ }

        window.location.replace('/pages/Log in page.html');
    });
}
