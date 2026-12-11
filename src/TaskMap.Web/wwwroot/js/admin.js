(function () {
    'use strict';

    document.querySelectorAll('form[data-ajax-role-form="true"]').forEach((form) => {
        form.addEventListener('submit', async (e) => {
            e.preventDefault();

            const submitBtn = form.querySelector('button[type="submit"]');
            if (submitBtn) {
                submitBtn.disabled = true;
            }

            const formData = new FormData(form);
            const res = await window.TaskMapAjax.request(form.getAttribute('action') || '?handler=UpdateRole', {
                method: 'POST',
                body: formData
            });

            if (submitBtn) {
                submitBtn.disabled = false;
            }

            if (res.ok && res.data) {
                const badge = document.querySelector('[data-user-role-badge="' + res.data.userId + '"]');
                if (badge) {
                    badge.textContent = res.data.role;
                    badge.className = 'role-badge role-badge--' + String(res.data.role).toLowerCase();
                }
                window.TaskMapToast.show(
                    'Роль пользователя ' + res.data.fullName + ' обновлена: ' + res.data.role + '.',
                    'success'
                );
            }
        });
    });
})();
