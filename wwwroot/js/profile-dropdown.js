// Profile Dropdown functionality
(function () {
    const profileButton = document.getElementById('profileButton');
    const dropdownMenu = document.getElementById('dropdownMenu');
    if (!profileButton || !dropdownMenu) return;   // page without the top bar

    const dropdownIcon = profileButton.querySelector('.dropdown-icon');

    profileButton.setAttribute('aria-haspopup', 'true');
    profileButton.setAttribute('aria-expanded', 'false');

    function setOpen(open) {
        dropdownMenu.classList.toggle('active', open);
        if (dropdownIcon) dropdownIcon.classList.toggle('rotated', open);
        profileButton.setAttribute('aria-expanded', String(open));
    }

    profileButton.addEventListener('click', function (e) {
        e.stopPropagation();
        setOpen(!dropdownMenu.classList.contains('active'));
    });

    // Close when clicking anywhere outside the button/menu
    document.addEventListener('click', function (e) {
        if (!e.target.closest('.profile-button') && !e.target.closest('.dropdown-menu')) {
            setOpen(false);
        }
    });

    // Close with the Escape key
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape' && dropdownMenu.classList.contains('active')) {
            setOpen(false);
            profileButton.focus();
        }
    });

    // Close after choosing an item (helps when the page doesn't fully reload)
    dropdownMenu.querySelectorAll('.dropdown-item').forEach(function (item) {
        item.addEventListener('click', function () { setOpen(false); });
    });

    // Close when coming back with the Back button (page restored from cache)
    window.addEventListener('pageshow', function (e) {
        if (e.persisted) setOpen(false);
    });

    // Teachers get a way into the teacher dashboard; students never see it.
    // The server still checks the role on every /api/quizzes call.
    if (typeof JM !== 'undefined') {
        JM.me().then(function (me) {
            if (me.role !== 'Professor' && me.role !== 'Admin') return;
            var link = document.createElement('a');
            link.href = '/teacher/html/teacher-dashboard.html';
            link.className = 'dropdown-item';
            link.setAttribute('role', 'menuitem');
            link.innerHTML = '<img src="/icons/teaching.png" alt="">Teacher';
            dropdownMenu.insertBefore(link, dropdownMenu.firstElementChild);
        }).catch(function () {
            // Signed out or offline: the normal sign-in flow handles it.
        });
    }

    // Logout: ask first, then end the server session and clear the browser copy.
    const logoutBtn = document.getElementById('logoutBtn');
    if (logoutBtn) {
        let modal = document.getElementById('jmLogoutModal');
        if (!modal) {
            modal = document.createElement('div');
            modal.id = 'jmLogoutModal';
            modal.className = 'jm-logout-overlay';
            modal.hidden = true;
            modal.innerHTML = `
                <div class="jm-logout-card" role="dialog" aria-modal="true" aria-labelledby="jmLogoutTitle" aria-describedby="jmLogoutText">
                    <img class="jm-logout-icon" src="/icons/logout-modal.png" alt="" width="56" height="56">
                    <h2 id="jmLogoutTitle">Log out of Java Master?</h2>
                    <p id="jmLogoutText">You can sign back in with your username and password.</p>
                    <p class="jm-logout-error" role="alert" hidden></p>
                    <div class="jm-logout-actions">
                        <button type="button" class="jm-logout-cancel">Cancel</button>
                        <button type="button" class="jm-logout-confirm">Log out</button>
                    </div>
                </div>`;
            document.body.appendChild(modal);
        }

        const cancel = modal.querySelector('.jm-logout-cancel');
        const confirm = modal.querySelector('.jm-logout-confirm');
        const errorLine = modal.querySelector('.jm-logout-error');
        let lastFocus = null;

        function closeLogout() {
            modal.hidden = true;
            if (lastFocus) lastFocus.focus();
        }

        function openLogout() {
            lastFocus = document.activeElement;
            errorLine.hidden = true;
            confirm.disabled = false;
            modal.hidden = false;
            cancel.focus();
        }

        cancel.addEventListener('click', closeLogout);
        modal.addEventListener('click', function (e) {
            if (e.target === modal && !confirm.disabled) closeLogout();
        });
        document.addEventListener('keydown', function (e) {
            if (modal.hidden) return;
            if (e.key === 'Escape' && !confirm.disabled) { closeLogout(); return; }
            if (e.key === 'Tab') {
                const items = [cancel, confirm].filter(function (b) { return !b.disabled; });
                if (!items.length) { e.preventDefault(); return; }
                const first = items[0], last = items[items.length - 1];
                if (e.shiftKey && (document.activeElement === first || !modal.contains(document.activeElement))) { e.preventDefault(); last.focus(); }
                else if (!e.shiftKey && (document.activeElement === last || !modal.contains(document.activeElement))) { e.preventDefault(); first.focus(); }
            }
        });

        logoutBtn.addEventListener('click', function (e) {
            e.preventDefault();
            openLogout();
        });

        confirm.addEventListener('click', async function () {
            confirm.disabled = true;
            errorLine.hidden = true;
            try {
                if (typeof JM !== 'undefined') await JM.logout();
            } catch (err) {
                // A 401 means the session was already gone, so we are signed out anyway.
                if (!err || err.status !== 401) {
                    console.error('Could not end the session cleanly', err);
                    errorLine.textContent = 'Could not log out. Check your connection and try again.';
                    errorLine.hidden = false;
                    confirm.disabled = false;
                    confirm.focus();
                    return;
                }
            }

            localStorage.removeItem('loggedInUsername');
            localStorage.removeItem('loggedInPassword');
            window.location.href = '/pages/Log in page.html';
        });
    }

    // Initialize notification badge
    window.addEventListener('DOMContentLoaded', function () {
        if (typeof NotificationManager !== 'undefined') {
            NotificationManager.updateBadge();
        }
    });
})();