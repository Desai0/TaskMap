(function () {
    'use strict';

    // Mobile navigation toggle
    const navToggle = document.getElementById('nav-toggle-btn');
    const navMenu = document.getElementById('primary-nav-menu');
    if (navToggle && navMenu) {
        navToggle.addEventListener('click', () => {
            const expanded = navToggle.getAttribute('aria-expanded') === 'true';
            navToggle.setAttribute('aria-expanded', String(!expanded));
            navMenu.classList.toggle('primary-nav--open', !expanded);
        });
    }

    // Accessible password visibility toggles
    document.querySelectorAll('[data-password-toggle]').forEach((btn) => {
        btn.addEventListener('click', () => {
            const targetId = btn.getAttribute('data-password-toggle');
            if (!targetId) {
                return;
            }
            const input = document.getElementById(targetId);
            if (!input) {
                return;
            }
            const isHidden = input.getAttribute('type') === 'password';
            input.setAttribute('type', isHidden ? 'text' : 'password');
            btn.setAttribute('aria-pressed', String(isHidden));
            btn.textContent = isHidden ? 'Скрыть пароль' : 'Показать пароль';
        });
    });

    // Progressive-enhancement light-dismiss fallback for <dialog closedby="any">
    if (typeof window.HTMLDialogElement !== 'undefined' && !('closedBy' in window.HTMLDialogElement.prototype)) {
        const isOutside = (e, dialog) => {
            const rect = dialog.getBoundingClientRect();
            return e.clientX < rect.left || e.clientX > rect.right || e.clientY < rect.top || e.clientY > rect.bottom;
        };

        document.querySelectorAll('dialog[closedby="any"]').forEach((dialog) => {
            let pressedOutside = false;
            dialog.addEventListener('pointerdown', (e) => {
                pressedOutside = isOutside(e, dialog);
            });
            dialog.addEventListener('pointerup', (e) => {
                if (pressedOutside && isOutside(e, dialog)) {
                    dialog.close();
                }
            });
        });
    }

    // Apply segmented status bar widths via CSSOM (strict CSP: zero inline style attributes)
    document.querySelectorAll('[data-bar-pct]').forEach((seg) => {
        const pct = Number(seg.getAttribute('data-bar-pct'));
        if (!Number.isNaN(pct)) {
            seg.style.width = Math.max(0, Math.min(100, pct)) + '%';
        }
    });
})();
