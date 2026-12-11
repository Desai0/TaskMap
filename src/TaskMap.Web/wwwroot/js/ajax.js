(function () {
    'use strict';

    const STATUS_LIST = ['Backlog', 'Todo', 'InProgress', 'InReview', 'Done'];
    const STATUS_LABELS = {
        Backlog: 'Бэклог',
        Todo: 'К выполнению',
        InProgress: 'В работе',
        InReview: 'На ревью',
        Done: 'Готово'
    };
    const STATUS_MODIFIERS = {
        Backlog: 'backlog',
        Todo: 'todo',
        InProgress: 'inprogress',
        InReview: 'inreview',
        Done: 'done'
    };

    const PRIORITY_LIST = ['Low', 'Medium', 'High', 'Critical'];
    const PRIORITY_LABELS = {
        Low: 'Низкий',
        Medium: 'Средний',
        High: 'Высокий',
        Critical: 'Критический'
    };
    const PRIORITY_MODIFIERS = {
        Low: 'low',
        Medium: 'medium',
        High: 'high',
        Critical: 'critical'
    };

    const SAFE_LABEL_COLORS = new Set(['red', 'blue', 'green', 'amber', 'purple', 'teal', 'slate']);
    const SAFE_AVATAR_COLORS = new Set(['blue', 'emerald', 'violet', 'amber', 'rose', 'slate']);

    function normalizeFromList(value, list, fallback) {
        if (typeof value === 'number' && list[value]) {
            return list[value];
        }
        if (typeof value === 'string') {
            const match = list.find((item) => item.toLowerCase() === value.toLowerCase());
            if (match) {
                return match;
            }
        }
        return fallback;
    }

    function safeToken(token, allowed, fallback) {
        const lower = String(token || '').toLowerCase();
        return allowed.has(lower) ? lower : fallback;
    }

    function getInitials(name) {
        const parts = String(name || '').trim().split(/\s+/).filter(Boolean);
        if (parts.length === 0) {
            return '??';
        }
        if (parts.length === 1) {
            return parts[0].slice(0, 2).toUpperCase();
        }
        return (parts[0][0] + parts[1][0]).toUpperCase();
    }

    function formatDateTime(isoValue) {
        if (!isoValue) {
            return '';
        }
        const date = new Date(isoValue);
        if (Number.isNaN(date.getTime())) {
            return '';
        }
        const pad = (n) => String(n).padStart(2, '0');
        return pad(date.getDate()) + '.' + pad(date.getMonth() + 1) + '.' + date.getFullYear() + ' ' +
            pad(date.getHours()) + ':' + pad(date.getMinutes());
    }

    function el(tag, attrs, ...children) {
        const node = document.createElement(tag);
        if (attrs) {
            Object.entries(attrs).forEach(([key, val]) => {
                if (val === null || val === undefined || val === false) {
                    return;
                }
                if (key === 'className') {
                    node.className = val;
                } else if (key === 'text') {
                    node.textContent = String(val);
                } else {
                    node.setAttribute(key, val === true ? '' : String(val));
                }
            });
        }
        children.forEach((child) => {
            if (child === null || child === undefined || child === false) {
                return;
            }
            node.append(typeof child === 'string' ? document.createTextNode(child) : child);
        });
        return node;
    }

    function svgIcon(id) {
        const svgNs = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(svgNs, 'svg');
        svg.setAttribute('class', 'icon');
        svg.setAttribute('aria-hidden', 'true');
        const use = document.createElementNS(svgNs, 'use');
        use.setAttribute('href', '/icons/sprite.svg#' + id);
        svg.appendChild(use);
        return svg;
    }

    function getCsrfToken() {
        const meta = document.querySelector('meta[name="csrf-token"]');
        return meta ? meta.getAttribute('content') || '' : '';
    }

    function isAuthenticated() {
        const meta = document.querySelector('meta[name="user-authenticated"]');
        return meta && meta.getAttribute('content') === 'true';
    }

    function showToast(message, type) {
        const kind = type || 'info';
        const isError = kind === 'error' || kind === 'warning';
        const region = document.getElementById(isError ? 'alert-region' : 'toast-region');
        if (!region) {
            return;
        }

        const closeBtn = el('button', {
            type: 'button',
            className: 'toast__close',
            'aria-label': 'Закрыть уведомление',
            text: '×'
        });

        const toast = el(
            'div',
            { className: 'toast toast--' + kind },
            el('span', { className: 'toast__text', text: message }),
            closeBtn
        );

        closeBtn.addEventListener('click', () => toast.remove());
        region.appendChild(toast);

        window.setTimeout(() => {
            if (toast.isConnected) {
                toast.remove();
            }
        }, isError ? 6000 : 4000);
    }

    function updateUnreadBadge(count) {
        const badge = document.getElementById('header-unread-badge');
        if (!badge) {
            return;
        }
        const safeCount = Math.max(0, Number(count) || 0);
        badge.setAttribute('data-unread-badge', String(safeCount));
        badge.textContent = String(safeCount);
        badge.classList.toggle('badge-counter--hidden', safeCount === 0);
    }

    function incrementUnreadBadge() {
        const badge = document.getElementById('header-unread-badge');
        if (!badge) {
            return;
        }
        const current = Number(badge.getAttribute('data-unread-badge') || '0');
        updateUnreadBadge(current + 1);
    }

    async function request(url, options) {
        const opts = options || {};
        const method = (opts.method || 'POST').toUpperCase();
        const headers = new Headers(opts.headers || {});
        headers.set('X-Requested-With', 'XMLHttpRequest');

        if (method !== 'GET' && method !== 'HEAD') {
            const token = getCsrfToken();
            if (token) {
                headers.set('X-CSRF-TOKEN', token);
            }
        }

        let body = opts.body;
        if (body !== undefined && body !== null && !(body instanceof FormData) && typeof body !== 'string') {
            headers.set('Content-Type', 'application/json');
            body = JSON.stringify(body);
        }

        try {
            const response = await fetch(url, {
                method,
                headers,
                body,
                credentials: 'same-origin'
            });

            let data = null;
            const contentType = response.headers.get('content-type') || '';
            if (contentType.includes('application/json')) {
                try {
                    data = await response.json();
                } catch {
                    data = null;
                }
            }

            if (!response.ok) {
                const serverError = data && typeof data.error === 'string' ? data.error : '';
                const fallbacks = {
                    401: ['Требуется вход в систему. Пожалуйста, войдите, чтобы выполнить это действие.', 'warning'],
                    403: ['Доступ запрещён (403): недостаточно прав для выполнения действия.', 'error'],
                    400: ['Проверьте корректность введённых данных.', 'error'],
                    404: ['Запрошенный ресурс не найден.', 'error']
                };
                const [fallbackMsg, level] = fallbacks[response.status] || ['Ошибка сервера (' + response.status + '). Попробуйте позже.', 'error'];
                showToast(serverError || fallbackMsg, level);
            }

            return { ok: response.ok, status: response.status, data };
        } catch {
            showToast('Сетевая ошибка: не удалось связаться с сервером.', 'error');
            return { ok: false, status: 0, data: null };
        }
    }

    function connectHub({ statusEl, onJoin, onLeave, handlers }) {
        if (!isAuthenticated() || typeof window.signalR === 'undefined') {
            return null;
        }

        const setStatus = (state, text) => {
            if (!statusEl) {
                return;
            }
            statusEl.className = 'signalr-pill signalr-pill--' + state;
            statusEl.textContent = text;
        };

        const connection = new window.signalR.HubConnectionBuilder()
            .withUrl('/hubs/project-board')
            .withAutomaticReconnect([0, 2000, 5000, 10000])
            .configureLogging(window.signalR.LogLevel.Warning)
            .build();

        Object.entries(handlers || {}).forEach(([eventName, fn]) => {
            connection.on(eventName, fn);
        });

        connection.on('PersonalNotification', (payload) => {
            incrementUnreadBadge();
            if (payload && payload.message) {
                showToast(payload.message, 'info');
            }
        });

        connection.onreconnecting(() => setStatus('reconnecting', 'Переподключение...'));

        connection.onreconnected(async () => {
            setStatus('online', 'Подключено');
            if (onJoin) {
                try {
                    await onJoin(connection);
                } catch {
                    // Retried on next reconnect
                }
            }
        });

        connection.onclose(() => setStatus('offline', 'Офлайн'));

        connection.start()
            .then(() => {
                setStatus('online', 'Подключено');
                return onJoin ? onJoin(connection) : undefined;
            })
            .catch(() => setStatus('offline', 'Офлайн'));

        if (onLeave) {
            window.addEventListener('beforeunload', () => {
                if (connection.state === window.signalR.HubConnectionState.Connected) {
                    Promise.resolve(onLeave(connection)).catch(() => {});
                }
            });
        }

        return connection;
    }

    window.TaskMapUi = {
        STATUS_LIST,
        STATUS_LABELS,
        STATUS_MODIFIERS,
        PRIORITY_LIST,
        PRIORITY_LABELS,
        PRIORITY_MODIFIERS,
        normalizeStatus: (v) => normalizeFromList(v, STATUS_LIST, 'Backlog'),
        normalizePriority: (v) => normalizeFromList(v, PRIORITY_LIST, 'Medium'),
        safeLabelColor: (t) => safeToken(t, SAFE_LABEL_COLORS, 'slate'),
        safeAvatarColor: (t) => safeToken(t, SAFE_AVATAR_COLORS, 'blue'),
        getInitials,
        formatDateTime,
        el,
        svgIcon
    };
    window.TaskMapToast = { show: showToast };
    window.TaskMapBadge = { update: updateUnreadBadge, increment: incrementUnreadBadge };
    window.TaskMapAjax = { getCsrfToken, isAuthenticated, request, connectHub };
})();
