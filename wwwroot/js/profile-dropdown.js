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

        // Logout: ask for confirmation first, then clear session data and redirect
    const logoutBtn = document.getElementById('logoutBtn');
    if (logoutBtn) {
        const logoutUrl = logoutBtn.getAttribute('href') || '/';

        // Modal styles (injected so no page CSS needs editing)
        const modalStyle = document.createElement('style');
        modalStyle.textContent = `
            .logout-modal-overlay {
                 position: fixed;
                inset: 0;
                z-index: 10000;
                display: flex;
                align-items: center;
                justify-content: center;
                padding: 24px;
                background: rgba(0, 0, 0, 0.7);
                opacity: 0;
                visibility: hidden;
                transition: opacity 0.2s ease, visibility 0.2s ease;
            }
            .logout-modal-overlay.open {
                opacity: 1;
                visibility: visible;
            }
            .logout-modal {
                width: min(100%, 420px);
                background: #3b2f2b;
                border-radius: 28px;
                padding: 40px 36px 32px;
                text-align: center;
                color: #ffffff;
                font-family: 'Bricolage Grotesque', sans-serif;
                box-shadow: 0 24px 60px rgba(0, 0, 0, 0.6);
                transform: translateY(12px) scale(0.97);
                transition: transform 0.2s ease;
            }
            .logout-modal-overlay.open .logout-modal {
                transform: translateY(0) scale(1);
            }

            .logout-modal-icon {
                 width: 56px;
                 height: 56px;
                 margin: 0 auto 18px;
                 display: block;
                 color: #e8452f;
}
            .logout-modal h2 {
                margin: 0 0 12px;
                font-size: 1.6rem;
                font-weight: 700;
                color: #ffffff;
            }
            .logout-modal p {
                margin: 0 0 28px;
                font-size: 0.95rem;
                line-height: 1.45;
                color: #e6dfd9;
            }
            .logout-modal-actions {
                display: flex;
                flex-direction: column;
                gap: 14px;
            }
            .logout-modal-actions button {
                width: 100%;
                height: 48px;
                border: none;
                border-radius: 999px;
                font-family: inherit;
                font-size: 1rem;
                font-weight: 700;
                color: #ffffff;
                cursor: pointer;
                transition: background-color 0.2s, transform 0.1s;
            }
            .logout-modal-actions button:active {
                transform: scale(0.98);
            }
            .logout-cancel {
                background: #6b6561;
            }
            .logout-cancel:hover {
                border-color: #7d7771;
            }
            .logout-confirm {
                background: #e03a2f;
            }
            .logout-confirm:hover {
                background: #f0493d;
            }
            .logout-modal-actions button:focus-visible {
                outline: 2px solid #FFA500;
                outline-offset: 2px;
            }
        `;
        document.head.appendChild(modalStyle);

        // Modal markup
        const overlay = document.createElement('div');
        overlay.className = 'logout-modal-overlay';
        overlay.innerHTML = `
            <div class="logout-modal" role="dialog" aria-modal="true" aria-labelledby="logoutModalTitle">
        <img class="logout-modal-icon" src="/icons/logout-modal.png" alt="">
        <path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/>
        <polyline points="16 17 21 12 16 7"/>
        <line x1="21" y1="12" x2="9" y2="12"/>
        </svg>
        <h2 id="logoutModalTitle">Logout Account?</h2>
        <p>Are you sure you want to logout? You need to login again to access your account.</p>
        <div class="logout-modal-actions">
        <button type="button" class="logout-confirm">Yes, Logout.</button>
        <button type="button" class="logout-cancel">No, Keep me logged in.</button>
    </div>
</div>
        `;
        document.body.appendChild(overlay);

        const cancelBtn = overlay.querySelector('.logout-cancel');
        const confirmBtn = overlay.querySelector('.logout-confirm');

        function openLogoutModal() {
            overlay.classList.add('open');
            cancelBtn.focus();
        }

        function closeLogoutModal() {
            overlay.classList.remove('open');
            profileButton.focus();
        }

        // Clicking "Log out" in the dropdown opens the modal instead of leaving
        logoutBtn.addEventListener('click', function (e) {
            e.preventDefault();
            setOpen(false);
            openLogoutModal();
        });

        cancelBtn.addEventListener('click', closeLogoutModal);

        // Click on the dark background closes it
        overlay.addEventListener('click', function (e) {
            if (e.target === overlay) closeLogoutModal();
        });

        // Escape closes it, Tab stays inside the modal
        document.addEventListener('keydown', function (e) {
            if (!overlay.classList.contains('open')) return;
            if (e.key === 'Escape') {
                closeLogoutModal();
            } else if (e.key === 'Tab') {
                e.preventDefault();
                (document.activeElement === cancelBtn ? confirmBtn : cancelBtn).focus();
            }
        });

        // Confirmed: same cleanup as before, then go
            confirmBtn.addEventListener('click', function () {
            localStorage.removeItem('loggedInPassword');
            JMSession.logout();
        });
    }

    // Initialize notification badge
    window.addEventListener('DOMContentLoaded', function () {
        if (typeof NotificationManager !== 'undefined') {
            NotificationManager.updateBadge();
        }
    });
})();