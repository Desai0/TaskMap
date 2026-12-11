(function () {
    'use strict';

    const list = document.getElementById('notifications-list');
    const markAllBtn = document.getElementById('mark-all-read-btn');
    const unreadCounter = document.getElementById('profile-unread-count');

    function syncUnreadCount(unreadCount) {
        const count = Math.max(0, Number(unreadCount) || 0);
        if (unreadCounter) {
            unreadCounter.textContent = String(count);
        }
        if (markAllBtn) {
            markAllBtn.disabled = count === 0;
        }
        if (window.TaskMapBadge) {
            window.TaskMapBadge.update(count);
        }
    }

    function markItemAsReadDom(item) {
        item.classList.remove('notification-item--unread');
        item.classList.add('notification-item--read');
        const actions = item.querySelector('.notification-item__actions');
        if (actions) {
            actions.replaceChildren();
            const badge = document.createElement('span');
            badge.className = 'read-badge';
            badge.textContent = 'Прочитано';
            actions.appendChild(badge);
        }
    }

    if (list) {
        list.addEventListener('click', async (e) => {
            const btn = e.target.closest('.mark-read-btn');
            if (!btn) {
                return;
            }
            const notificationId = Number(btn.getAttribute('data-notification-id'));
            if (!notificationId) {
                return;
            }

            btn.disabled = true;
            const res = await window.TaskMapAjax.request('?handler=MarkNotificationRead', {
                method: 'POST',
                body: { notificationId }
            });

            if (res.ok && res.data) {
                const item = btn.closest('.notification-item');
                if (item) {
                    markItemAsReadDom(item);
                }
                syncUnreadCount(res.data.unreadCount);
                window.TaskMapToast.show('Уведомление отмечено как прочитанное.', 'success');
            } else {
                btn.disabled = false;
            }
        });
    }

    if (markAllBtn) {
        markAllBtn.addEventListener('click', async () => {
            markAllBtn.disabled = true;
            const res = await window.TaskMapAjax.request('?handler=MarkAllRead', {
                method: 'POST',
                body: {}
            });

            if (res.ok && res.data) {
                document.querySelectorAll('.notification-item--unread').forEach(markItemAsReadDom);
                syncUnreadCount(res.data.unreadCount);
                window.TaskMapToast.show('Все уведомления отмечены как прочитанные.', 'success');
            } else {
                markAllBtn.disabled = false;
            }
        });
    }
})();
