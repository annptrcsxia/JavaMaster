async function api(path, options = {}) {
    const res = await fetch('/api' + path, {
        headers: { 'Content-Type': 'application/json' },
        ...options
    });
    const data = await res.json().catch(() => ({}));
    if (res.status === 401 && !path.startsWith('/auth/')) {
        window.location.replace('/');   // not logged in, or the session ended
    }
    if (!res.ok) {
        const err = new Error(data.error || 'Something went wrong.');
        err.status = res.status;
        err.data = data;
        throw err;
    }
    return data;
}

const JM = {
    me:          ()               => api('/me'),
    signup:      (username, password) => api('/auth/signup', { method: 'POST', body: JSON.stringify({ username, password }) }),
    login:       async (username, password, remember) => {
        const payload = await api('/auth/login', { method: 'POST', body: JSON.stringify({ username, password, remember }) });
        // onboarding is remembered in the browser (onboarded_<name>), which session.js keeps on purpose
        payload.hasCompletedOnboarding = localStorage.getItem('onboarded_' + username.toLowerCase()) === 'true';
        return payload;
    },
    logout:      ()               => api('/auth/logout', { method: 'POST' }),
    shop:        ()               => api('/shop'),
    buy:         (code, packSize) => api('/shop/buy', { method: 'POST', body: JSON.stringify({ code, packSize }) }),
    daily:       ()               => api('/daily'),
    dailyAnswer: (answer)         => api('/daily/answer', { method: 'POST', body: JSON.stringify({ answer }) }),
    repair:      ()               => api('/streak/repair', { method: 'POST' }),
    decks:        ()               => api('/decks'),
    deck:         (id)             => api('/decks/' + id),
    createDeck:   (deck)           => api('/decks', { method: 'POST', body: JSON.stringify(deck) }),
    deckByCode:   (code)           => api('/decks/code/' + encodeURIComponent(code)),
    updateDeck:   (id, deck)       => api('/decks/' + id, { method: 'PUT', body: JSON.stringify(deck) }),
    setDeckShare: (id, share)      => api('/decks/' + id + '/share', { method: 'PATCH', body: JSON.stringify({ share }) }),
    leaderboard:  (id)             => api('/decks/' + id + '/leaderboard'),
    archiveDeck:  (id, archived)   => api('/decks/' + id + '/archive', { method: 'PATCH', body: JSON.stringify({ archived }) }),
    deleteDeck:   (id)             => api('/decks/' + id, { method: 'DELETE' })
};