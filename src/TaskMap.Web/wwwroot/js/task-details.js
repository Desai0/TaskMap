(function () {
    'use strict';

    const root = document.getElementById('task-details-root');
    if (!root) {
        return;
    }

    const ui = window.TaskMapUi;
    const { el } = ui;
    const taskId = Number(root.getAttribute('data-task-id'));
    const projectId = Number(root.getAttribute('data-project-id'));
    const currentUserId = root.getAttribute('data-current-user-id') || '';
    const isModerator = root.getAttribute('data-is-moderator') === 'true';
    const boardUrl = root.getAttribute('data-board-url') || '/';

    // ---- Status Update ----
    const statusSelect = document.getElementById('details-status-select');
    const statusPill = document.getElementById('details-status-pill');

    function applyStatusToDom(status) {
        const normalized = ui.normalizeStatus(status);
        if (statusPill) {
            const mod = ui.STATUS_MODIFIERS[normalized] || 'backlog';
            statusPill.className = 'status-pill';
            statusPill.replaceChildren(
                el('span', { className: 'status-dot status-dot--' + mod, 'aria-hidden': 'true' }),
                el('span', { text: ui.STATUS_LABELS[normalized] || normalized })
            );
        }
        if (statusSelect) {
            statusSelect.value = normalized;
        }
    }

    if (statusSelect) {
        let lastKnownStatus = statusSelect.value;
        statusSelect.addEventListener('change', async () => {
            statusSelect.disabled = true;
            const res = await window.TaskMapAjax.request('?handler=ChangeStatus', {
                method: 'POST',
                body: { status: statusSelect.value }
            });
            statusSelect.disabled = false;

            if (res.ok && res.data) {
                lastKnownStatus = res.data.status;
                applyStatusToDom(res.data.status);
                window.TaskMapToast.show('Статус обновлён: «' + res.data.statusLabel + '».', 'success');
            } else {
                statusSelect.value = lastKnownStatus;
            }
        });
    }

    // ---- Vote Toggle ----
    const voteBtn = document.getElementById('details-vote-btn');
    const voteCountEl = document.getElementById('details-vote-count');
    if (voteBtn) {
        voteBtn.addEventListener('click', async () => {
            voteBtn.disabled = true;
            const res = await window.TaskMapAjax.request('?handler=ToggleVote', { method: 'POST', body: {} });
            voteBtn.disabled = false;

            if (res.ok && res.data) {
                voteBtn.classList.toggle('btn--voted', Boolean(res.data.voted));
                voteBtn.setAttribute('aria-pressed', String(Boolean(res.data.voted)));
                if (voteCountEl) {
                    voteCountEl.textContent = String(res.data.voteCount);
                }
            }
        });
    }

    // ---- Label Toggles ----
    const activeLabelsContainer = document.getElementById('details-active-labels');
    const labelTogglesContainer = document.getElementById('details-label-toggles');

    function renderActiveLabels(labels) {
        if (!activeLabelsContainer) {
            return;
        }
        const items = Array.isArray(labels) ? labels : [];
        if (items.length === 0) {
            activeLabelsContainer.replaceChildren(
                el('span', { className: 'muted-text', 'data-empty-labels': 'true', text: 'Пометки не назначены' })
            );
        } else {
            activeLabelsContainer.replaceChildren(
                ...items.map((lbl) => el('span', {
                    className: 'label-chip label-chip--' + ui.safeLabelColor(lbl.colorToken),
                    'data-label-id': lbl.id,
                    text: lbl.name
                }))
            );
        }

        if (labelTogglesContainer) {
            const attachedSet = new Set(items.map((l) => String(l.id)));
            labelTogglesContainer.querySelectorAll('.details-label-checkbox').forEach((cb) => {
                cb.checked = attachedSet.has(cb.getAttribute('data-label-id') || '');
            });
        }
    }

    if (labelTogglesContainer) {
        labelTogglesContainer.addEventListener('change', async (e) => {
            const cb = e.target.closest('.details-label-checkbox');
            if (!cb) {
                return;
            }
            const labelId = Number(cb.getAttribute('data-label-id'));
            cb.disabled = true;
            const res = await window.TaskMapAjax.request('?handler=ToggleLabel', {
                method: 'POST',
                body: { labelId }
            });
            cb.disabled = false;

            if (res.ok && res.data) {
                renderActiveLabels(res.data.labels || []);
                window.TaskMapToast.show(res.data.attached ? 'Пометка добавлена.' : 'Пометка удалена.', 'success');
            } else {
                cb.checked = !cb.checked;
            }
        });
    }

    // ---- Delete Task Dialog ----
    const deleteTaskBtn = document.getElementById('details-delete-task-btn');
    const deleteTaskDialog = document.getElementById('confirm-delete-task-dialog');
    if (deleteTaskBtn && deleteTaskDialog) {
        deleteTaskBtn.addEventListener('click', () => deleteTaskDialog.showModal());
        deleteTaskDialog.addEventListener('close', async () => {
            const value = deleteTaskDialog.returnValue;
            deleteTaskDialog.returnValue = '';
            if (value !== 'confirm') {
                return;
            }
            const res = await window.TaskMapAjax.request('?handler=DeleteTask', { method: 'POST', body: {} });
            if (res.ok && res.data) {
                window.location.href = res.data.redirectUrl || boardUrl;
            }
        });
    }

    // ---- Comments (XSS-safe DOM creation via el() + textContent) ----
    const commentsList = document.getElementById('comments-list');
    const commentsCountEl = document.getElementById('comments-count');
    const commentsEmptyHint = document.getElementById('comments-empty-hint');
    const commentForm = document.getElementById('comment-form');
    const commentInput = document.getElementById('comment-body-input');
    const commentSubmitBtn = document.getElementById('comment-submit-btn');

    function syncCommentsCounter() {
        if (!commentsList) {
            return;
        }
        const count = commentsList.querySelectorAll('.comment-card').length;
        if (commentsCountEl) {
            commentsCountEl.textContent = String(count);
        }
        if (commentsEmptyHint) {
            commentsEmptyHint.classList.toggle('is-hidden', count > 0);
        }
    }

    function appendCommentDom(comment) {
        if (!commentsList || !comment || commentsList.querySelector('[data-comment-id="' + comment.id + '"]')) {
            return;
        }

        const canDelete = Boolean(
            comment.canDelete || isModerator || (currentUserId && comment.authorId === currentUserId)
        );

        const li = el(
            'li',
            { className: 'comment-card', 'data-comment-id': comment.id },
            el('div', { className: 'comment-card__header' },
                el('div', { className: 'comment-card__author' },
                    el('span', {
                        className: 'avatar avatar--sm avatar--' + ui.safeAvatarColor(comment.authorAvatarToken),
                        'aria-hidden': 'true',
                        text: comment.authorInitials || ui.getInitials(comment.authorName)
                    }),
                    el('div', null,
                        el('strong', { className: 'comment-card__name', text: comment.authorName || 'Участник' }),
                        el('time', { className: 'comment-card__time', text: comment.createdAtText || ui.formatDateTime(comment.createdAt) }))),
                canDelete
                    ? el('button', {
                        type: 'button',
                        className: 'btn btn--ghost btn--xs comment-delete-btn',
                        'data-comment-id': comment.id,
                        'aria-label': 'Удалить комментарий автора ' + (comment.authorName || ''),
                        text: 'Удалить'
                    })
                    : null),
            el('p', { className: 'comment-card__body', text: comment.body || '' })
        );

        commentsList.appendChild(li);
        syncCommentsCounter();
    }

    function removeCommentDom(commentId) {
        const card = commentsList?.querySelector('[data-comment-id="' + commentId + '"]');
        if (card) {
            card.remove();
            syncCommentsCounter();
        }
    }

    async function submitComment() {
        if (!commentInput || !commentSubmitBtn) {
            return;
        }
        const body = commentInput.value.trim();
        if (!body) {
            window.TaskMapToast.show('Введите текст комментария.', 'warning');
            commentInput.focus();
            return;
        }

        commentSubmitBtn.disabled = true;
        const res = await window.TaskMapAjax.request('?handler=AddComment', {
            method: 'POST',
            body: { body }
        });
        commentSubmitBtn.disabled = false;

        if (res.ok && res.data?.comment) {
            appendCommentDom(res.data.comment);
            commentInput.value = '';
            window.TaskMapToast.show('Комментарий опубликован.', 'success');
        }
    }

    if (commentForm && commentInput) {
        commentForm.addEventListener('submit', (e) => {
            e.preventDefault();
            submitComment();
        });

        commentInput.addEventListener('keydown', (e) => {
            if (e.isComposing || e.keyCode === 229) {
                return;
            }
            if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) {
                e.preventDefault();
                submitComment();
            }
        });
    }

    if (commentsList) {
        commentsList.addEventListener('click', async (e) => {
            const btn = e.target.closest('.comment-delete-btn');
            const commentId = Number(btn?.getAttribute('data-comment-id'));
            if (!btn || !commentId) {
                return;
            }

            btn.disabled = true;
            const res = await window.TaskMapAjax.request('?handler=DeleteComment', {
                method: 'POST',
                body: { commentId }
            });

            if (res.ok) {
                removeCommentDom(commentId);
                window.TaskMapToast.show('Комментарий удалён.', 'success');
            } else {
                btn.disabled = false;
            }
        });
    }

    // ---- SignalR Live Discussion & Task Updates ----
    window.TaskMapAjax.connectHub({
        statusEl: document.getElementById('task-signalr-status'),
        onJoin: async (conn) => {
            await conn.invoke('JoinTaskGroup', taskId);
            await conn.invoke('JoinProjectGroup', projectId);
        },
        onLeave: async (conn) => {
            await conn.invoke('LeaveTaskGroup', taskId);
            await conn.invoke('LeaveProjectGroup', projectId);
        },
        handlers: {
            CommentAdded: (payload) => {
                if (payload && Number(payload.taskItemId) === taskId) {
                    appendCommentDom(payload);
                }
            },
            CommentDeleted: (payload) => {
                if (payload && Number(payload.taskId) === taskId) {
                    removeCommentDom(payload.commentId);
                }
            },
            TaskStatusChanged: (payload) => {
                if (payload && Number(payload.taskId) === taskId) {
                    applyStatusToDom(payload.newStatus);
                }
            },
            TaskLabelsUpdated: (payload) => {
                if (payload && Number(payload.taskId) === taskId) {
                    renderActiveLabels(payload.labels || []);
                }
            },
            TaskDeleted: (payload) => {
                if (payload && Number(payload.taskId) === taskId) {
                    window.TaskMapToast.show('Эта задача была удалена другим участником.', 'warning');
                    window.setTimeout(() => {
                        window.location.href = boardUrl;
                    }, 1500);
                }
            }
        }
    });
})();
