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
    deleteDeck:   (id)             => api('/decks/' + id, { method: 'DELETE' }),

    quizzes:       ()                => api('/quizzes'),
    quiz:          (id)              => api('/quizzes/' + id),
    createQuiz:    (quiz)            => api('/quizzes', { method: 'POST', body: JSON.stringify(quiz) }),
    updateQuiz:    (id, quiz)        => api('/quizzes/' + id, { method: 'PUT', body: JSON.stringify(quiz) }),
    scheduleQuiz:  (id, scheduledAt) => api('/quizzes/' + id + '/schedule', { method: 'POST', body: JSON.stringify({ scheduledAt }) }),
    setQuizStatus: (id, status)      => api('/quizzes/' + id + '/status', { method: 'POST', body: JSON.stringify({ status }) }),
    archiveQuiz:   (id, archived)    => api('/quizzes/' + id + '/archive', { method: 'PATCH', body: JSON.stringify({ archived }) }),
    quizPlayers:   (id)              => api('/quizzes/' + id + '/players'),

    joinQuiz:      (code, name)      => api('/play/join', { method: 'POST', body: JSON.stringify({ code, name }) }),
    playState:     (playerId)        => api('/play/' + playerId + '/state'),
    quizPreview:   (code)            => api('/play/preview/' + encodeURIComponent(code)),
    answerQuiz:    (playerId, index, choice, answer) => api('/play/' + playerId + '/answer', { method: 'POST', body: JSON.stringify({ index, choice: choice || 0, answer }) }),

    startQuizQuestion:  (id, index)  => api('/quizzes/' + id + '/question', { method: 'POST', body: JSON.stringify({ index }) }),
    revealQuizQuestion: (id)         => api('/quizzes/' + id + '/reveal', { method: 'POST' }),
    quizLive:           (id)         => api('/quizzes/' + id + '/live')
};