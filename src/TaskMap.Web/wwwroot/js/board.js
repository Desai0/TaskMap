(function () {
    'use strict';

    const root = document.getElementById('board-root');
    if (!root) {
        return;
    }

    const ui = window.TaskMapUi;
    const { el } = ui;
    const projectId = Number(root.getAttribute('data-project-id'));
    const projectKey = root.getAttribute('data-project-key') || 'TASK';

    // ---- Roadmap CSSOM Positioning (strict CSP: zero inline style attributes in HTML) ----
    document.querySelectorAll('[data-left-pct]').forEach((node) => {
        const left = Number(node.getAttribute('data-left-pct'));
        if (!Number.isNaN(left)) {
            node.style.left = Math.max(0, Math.min(100, left)) + '%';
        }
    });

    document.querySelectorAll('[data-roadmap-bar]').forEach((bar) => {
        const start = Number(bar.getAttribute('data-start-pct'));
        const width = Number(bar.getAttribute('data-width-pct'));
        if (!Number.isNaN(start)) {
            bar.style.left = Math.max(0, Math.min(96, start)) + '%';
        }
        if (!Number.isNaN(width)) {
            bar.style.width = Math.max(4, Math.min(100, width)) + '%';
        }
    });

    // ---- Accessible Tabs (Kanban <-> Roadmap) ----
    const tabs = Array.from(document.querySelectorAll('[role="tab"]'));
    function activateTab(tab, moveFocus) {
        tabs.forEach((t) => {
            const selected = t === tab;
            t.setAttribute('aria-selected', String(selected));
            t.setAttribute('tabindex', selected ? '0' : '-1');
            const panelId = t.getAttribute('aria-controls');
            const panel = panelId ? document.getElementById(panelId) : null;
            if (panel) {
                panel.hidden = !selected;
            }
        });

        if (moveFocus) {
            tab.focus();
        }

        const url = new URL(window.location.href);
        url.searchParams.set('view', tab.id === 'tab-roadmap' ? 'roadmap' : 'kanban');
        window.history.replaceState({}, '', url.toString());
    }

    tabs.forEach((tab, index) => {
        tab.addEventListener('click', () => activateTab(tab, false));
        tab.addEventListener('keydown', (e) => {
            const offsets = { ArrowRight: 1, ArrowLeft: -1 };
            if (e.key in offsets) {
                e.preventDefault();
                activateTab(tabs[(index + offsets[e.key] + tabs.length) % tabs.length], true);
            } else if (e.key === 'Home') {
                e.preventDefault();
                activateTab(tabs[0], true);
            } else if (e.key === 'End') {
                e.preventDefault();
                activateTab(tabs[tabs.length - 1], true);
            }
        });
    });

    // Keyboard shortcuts matching keycap hints: '/' focuses search, '1'/'2' switch Kanban/Roadmap
    document.addEventListener('keydown', (e) => {
        if (e.ctrlKey || e.metaKey || e.altKey || e.isComposing) {
            return;
        }
        const active = document.activeElement;
        if (active && (['INPUT', 'TEXTAREA', 'SELECT'].includes(active.tagName) || active.isContentEditable)) {
            return;
        }
        if (document.querySelector('dialog[open]')) {
            return;
        }
        if (e.key === '/' && searchInput) {
            e.preventDefault();
            searchInput.focus();
            searchInput.select();
        } else if (e.key === '1' && tabs[0]) {
            activateTab(tabs[0], false);
        } else if (e.key === '2' && tabs[1]) {
            activateTab(tabs[1], false);
        }
    });

    // ---- Column Counters & Filtering ----
    const searchInput = document.getElementById('board-search-input');
    const priorityFilter = document.getElementById('board-priority-filter');
    const filterForm = document.getElementById('board-filter-form');
    const resetFiltersBtn = document.getElementById('board-reset-filters-btn');
    const labelFilterButtons = Array.from(document.querySelectorAll('[data-filter-label]'));
    let activeLabelFilter = labelFilterButtons.find((b) => b.classList.contains('filter-chip--active'))?.getAttribute('data-filter-label') || '';

    function updateColumnCounts() {
        ui.STATUS_LIST.forEach((status) => {
            const zone = document.querySelector('[data-dropzone="' + status + '"]');
            const counter = document.querySelector('[data-column-count="' + status + '"]');
            if (zone && counter) {
                counter.textContent = String(Array.from(zone.querySelectorAll('.task-card')).filter((c) => !c.hidden).length);
            }
        });
    }

    function applyFilters() {
        const query = (searchInput ? searchInput.value : '').trim().toLowerCase();
        const priority = priorityFilter ? priorityFilter.value.toLowerCase() : '';

        const matches = (node) => {
            const text = (node.getAttribute('data-search-text') || '').toLowerCase();
            const itemPriority = (node.getAttribute('data-priority') || '').toLowerCase();
            const labelIds = (node.getAttribute('data-label-ids') || '').split(',').filter(Boolean);
            return (!query || text.includes(query))
                && (!priority || itemPriority === priority)
                && (!activeLabelFilter || labelIds.includes(activeLabelFilter));
        };

        document.querySelectorAll('.task-card, .roadmap-row').forEach((node) => {
            node.hidden = !matches(node);
        });
        updateColumnCounts();
    }

    if (filterForm) {
        filterForm.addEventListener('submit', (e) => {
            e.preventDefault();
            applyFilters();
        });
    }
    if (searchInput) {
        searchInput.addEventListener('input', applyFilters);
    }
    if (priorityFilter) {
        priorityFilter.addEventListener('change', applyFilters);
    }

    labelFilterButtons.forEach((btn) => {
        btn.addEventListener('click', () => {
            activeLabelFilter = btn.getAttribute('data-filter-label') || '';
            labelFilterButtons.forEach((b) => {
                const isActive = b === btn;
                b.classList.toggle('filter-chip--active', isActive);
                b.setAttribute('aria-pressed', String(isActive));
            });
            applyFilters();
        });
    });

    if (resetFiltersBtn) {
        resetFiltersBtn.addEventListener('click', () => {
            if (searchInput) {
                searchInput.value = '';
            }
            if (priorityFilter) {
                priorityFilter.value = '';
            }
            activeLabelFilter = '';
            labelFilterButtons.forEach((b) => {
                const isAll = (b.getAttribute('data-filter-label') || '') === '';
                b.classList.toggle('filter-chip--active', isAll);
                b.setAttribute('aria-pressed', String(isAll));
            });
            applyFilters();
        });
    }

    applyFilters();

    // ---- Move Task & Drag-and-Drop ----
    function moveCardInDom(taskId, targetStatus) {
        const card = document.querySelector('.task-card[data-task-id="' + taskId + '"]');
        const dropzone = document.querySelector('[data-dropzone="' + targetStatus + '"]');
        if (card && dropzone) {
            card.setAttribute('data-status', targetStatus);
            dropzone.appendChild(card);
            const select = card.querySelector('select[data-action="move-select"]');
            if (select) {
                select.value = targetStatus;
            }
        }

        const roadmapStatus = document.querySelector('[data-roadmap-status="' + taskId + '"]');
        if (roadmapStatus) {
            const mod = ui.STATUS_MODIFIERS[targetStatus] || 'backlog';
            roadmapStatus.className = 'status-pill';
            roadmapStatus.replaceChildren(
                el('span', { className: 'status-dot status-dot--' + mod, 'aria-hidden': 'true' }),
                el('span', { text: ui.STATUS_LABELS[targetStatus] || targetStatus })
            );
        }

        updateColumnCounts();
    }

    async function requestMoveTask(taskId, targetStatus, previousStatus) {
        moveCardInDom(taskId, targetStatus);
        const zone = document.querySelector('[data-dropzone="' + targetStatus + '"]');
        const position = zone ? Math.max(0, zone.querySelectorAll('.task-card').length - 1) : 0;

        const res = await window.TaskMapAjax.request('?handler=MoveTask', {
            method: 'POST',
            body: { taskId, status: targetStatus, position }
        });

        if (res.ok) {
            window.TaskMapToast.show('Задача #' + taskId + ' перемещена в «' + (ui.STATUS_LABELS[targetStatus] || targetStatus) + '».', 'success');
        } else if (previousStatus) {
            moveCardInDom(taskId, previousStatus);
        }
    }

    let draggedTaskId = null;
    let draggedFromStatus = null;
    const kanbanBoard = document.getElementById('kanban-board');

    if (kanbanBoard) {
        kanbanBoard.addEventListener('dragstart', (e) => {
            const card = e.target.closest('.task-card[draggable="true"]');
            if (!card) {
                return;
            }
            draggedTaskId = Number(card.getAttribute('data-task-id'));
            draggedFromStatus = card.getAttribute('data-status');
            card.classList.add('task-card--dragging');
            if (e.dataTransfer) {
                e.dataTransfer.effectAllowed = 'move';
                e.dataTransfer.setData('text/plain', String(draggedTaskId));
            }
        });

        kanbanBoard.addEventListener('dragend', (e) => {
            e.target.closest('.task-card')?.classList.remove('task-card--dragging');
            document.querySelectorAll('.kanban-column--drag-over').forEach((col) => col.classList.remove('kanban-column--drag-over'));
            draggedTaskId = null;
            draggedFromStatus = null;
        });

        document.querySelectorAll('.kanban-column').forEach((column) => {
            column.addEventListener('dragover', (e) => {
                if (!draggedTaskId) {
                    return;
                }
                e.preventDefault();
                if (e.dataTransfer) {
                    e.dataTransfer.dropEffect = 'move';
                }
                column.classList.add('kanban-column--drag-over');
            });

            column.addEventListener('dragleave', (e) => {
                if (!column.contains(e.relatedTarget)) {
                    column.classList.remove('kanban-column--drag-over');
                }
            });

            column.addEventListener('drop', (e) => {
                e.preventDefault();
                column.classList.remove('kanban-column--drag-over');
                if (!draggedTaskId) {
                    return;
                }
                const targetStatus = column.getAttribute('data-status');
                if (targetStatus && targetStatus !== draggedFromStatus) {
                    requestMoveTask(draggedTaskId, targetStatus, draggedFromStatus);
                }
            });
        });

        kanbanBoard.addEventListener('change', (e) => {
            const select = e.target.closest('select[data-action="move-select"]');
            if (!select) {
                return;
            }
            const taskId = Number(select.getAttribute('data-task-id'));
            const prevStatus = select.closest('.task-card')?.getAttribute('data-status') || null;
            if (taskId && select.value && select.value !== prevStatus) {
                requestMoveTask(taskId, select.value, prevStatus);
            }
        });
    }

    // ---- Labels & Task DOM Updates ----
    function renderTaskLabels(taskId, labels) {
        const list = labels || [];
        const container = document.querySelector('[data-card-labels="' + taskId + '"]');
        if (container) {
            container.replaceChildren(
                ...list.map((lbl) => el('span', {
                    className: 'label-chip label-chip--' + ui.safeLabelColor(lbl.colorToken),
                    'data-label-id': lbl.id,
                    text: lbl.name
                }))
            );
        }

        const idsAttr = list.map((l) => String(l.id)).join(',');
        const card = document.querySelector('.task-card[data-task-id="' + taskId + '"]');
        if (card) {
            card.setAttribute('data-label-ids', idsAttr);
            const title = card.querySelector('.task-card__link')?.textContent || '';
            card.setAttribute('data-search-text', (title + ' ' + list.map((l) => l.name).join(' ')).toLowerCase());
        }

        const row = document.querySelector('.roadmap-row[data-roadmap-task-id="' + taskId + '"]');
        if (row) {
            row.setAttribute('data-label-ids', idsAttr);
        }

        applyFilters();
    }

    function removeTaskFromDom(taskId) {
        document.querySelector('.task-card[data-task-id="' + taskId + '"]')?.remove();
        document.querySelector('.roadmap-row[data-roadmap-task-id="' + taskId + '"]')?.remove();
        updateColumnCounts();
    }

    // ---- Dialogs: Label Picker & Delete Confirmation ----
    const labelDialog = document.getElementById('label-picker-dialog');
    const labelDialogSubtitle = document.getElementById('label-picker-subtitle');
    let activeLabelTaskId = null;

    if (labelDialog) {
        labelDialog.addEventListener('change', async (e) => {
            const checkbox = e.target.closest('.dialog-label-checkbox');
            if (!checkbox || !activeLabelTaskId) {
                return;
            }
            const labelId = Number(checkbox.getAttribute('data-label-id'));
            checkbox.disabled = true;

            const res = await window.TaskMapAjax.request('?handler=ToggleLabel', {
                method: 'POST',
                body: { taskId: activeLabelTaskId, labelId }
            });

            checkbox.disabled = false;
            if (res.ok && res.data) {
                renderTaskLabels(activeLabelTaskId, res.data.labels || []);
                window.TaskMapToast.show(res.data.attached ? 'Пометка добавлена к задаче.' : 'Пометка снята с задачи.', 'success');
            } else {
                checkbox.checked = !checkbox.checked;
            }
        });

        labelDialog.addEventListener('close', () => {
            labelDialog.returnValue = '';
            activeLabelTaskId = null;
        });
    }

    const deleteDialog = document.getElementById('confirm-delete-dialog');
    const deleteDialogText = document.getElementById('confirm-delete-text');
    let pendingDeleteTaskId = null;

    if (deleteDialog) {
        deleteDialog.addEventListener('close', async () => {
            const action = deleteDialog.returnValue;
            deleteDialog.returnValue = '';
            const taskId = pendingDeleteTaskId;
            pendingDeleteTaskId = null;

            if (action !== 'confirm' || !taskId) {
                return;
            }

            const res = await window.TaskMapAjax.request('?handler=DeleteTask', {
                method: 'POST',
                body: { taskId }
            });

            if (res.ok) {
                removeTaskFromDom(taskId);
                window.TaskMapToast.show('Задача #' + taskId + ' удалена.', 'success');
            }
        });
    }

    // ---- Delegated Click Actions on Board ----
    root.addEventListener('click', async (e) => {
        const actionEl = e.target.closest('[data-action]');
        if (!actionEl) {
            return;
        }
        const action = actionEl.getAttribute('data-action');
        const taskId = Number(actionEl.getAttribute('data-task-id'));
        if (!taskId) {
            return;
        }

        if (action === 'vote') {
            actionEl.disabled = true;
            const res = await window.TaskMapAjax.request('?handler=ToggleVote', {
                method: 'POST',
                body: { taskId }
            });
            actionEl.disabled = false;

            if (res.ok && res.data) {
                actionEl.classList.toggle('vote-btn--active', Boolean(res.data.voted));
                actionEl.setAttribute('aria-pressed', String(Boolean(res.data.voted)));
                const countEl = document.querySelector('[data-vote-count="' + taskId + '"]');
                if (countEl) {
                    countEl.textContent = String(res.data.voteCount);
                }
            }
        } else if (action === 'open-labels' && labelDialog) {
            activeLabelTaskId = taskId;
            const title = actionEl.getAttribute('data-task-title') || ('#' + taskId);
            if (labelDialogSubtitle) {
                labelDialogSubtitle.textContent = 'Задача #' + taskId + ': ' + title;
            }
            const card = document.querySelector('.task-card[data-task-id="' + taskId + '"]');
            const attachedIds = new Set((card?.getAttribute('data-label-ids') || '').split(',').filter(Boolean));
            labelDialog.querySelectorAll('.dialog-label-checkbox').forEach((cb) => {
                cb.checked = attachedIds.has(cb.getAttribute('data-label-id') || '');
            });
            labelDialog.showModal();
        } else if (action === 'delete-task' && deleteDialog) {
            pendingDeleteTaskId = taskId;
            const title = actionEl.getAttribute('data-task-title') || ('#' + taskId);
            if (deleteDialogText) {
                deleteDialogText.textContent = 'Задача «' + title + '» (#' + taskId + ') будет удалена без возможности восстановления.';
            }
            deleteDialog.showModal();
        }
    });

    // ---- Dynamic Card Builder for Live SignalR TaskCreated (XSS-safe) ----
    function buildLiveTaskCard(payload) {
        const status = ui.normalizeStatus(payload.status);
        const priority = ui.normalizePriority(payload.priority);
        const labels = Array.isArray(payload.labels) ? payload.labels : [];

        const assigneeNode = payload.assigneeName
            ? el('span', { className: 'assignee-chip' },
                el('span', {
                    className: 'avatar avatar--xs avatar--' + ui.safeAvatarColor(payload.assigneeAvatarToken),
                    'aria-hidden': 'true',
                    text: ui.getInitials(payload.assigneeName)
                }),
                el('span', { text: payload.assigneeName }))
            : el('span', { className: 'muted-text', text: 'Без исполнителя' });

        const article = el(
            'article',
            {
                className: 'task-card task-card--live-new',
                'data-task-id': payload.id,
                'data-status': status,
                'data-priority': priority,
                'data-label-ids': labels.map((l) => String(l.id)).join(','),
                'data-search-text': (String(payload.title || '') + ' ' + String(payload.assigneeName || '') + ' ' + labels.map((l) => l.name).join(' ')).toLowerCase()
            },
            el('div', { className: 'task-card__top' },
                el('span', {
                    className: 'priority-badge priority-badge--' + (ui.PRIORITY_MODIFIERS[priority] || 'medium'),
                    text: ui.PRIORITY_LABELS[priority] || priority
                }),
                el('span', { className: 'task-card__id', text: projectKey + '-' + payload.id })),
            el('h3', { className: 'task-card__title' },
                el('a', {
                    className: 'task-card__link',
                    href: '/Tasks/Details/' + payload.id,
                    text: payload.title || ('Задача #' + payload.id)
                })),
            el('div', { className: 'chip-row task-card__labels', 'data-card-labels': payload.id },
                ...labels.map((lbl) => el('span', {
                    className: 'label-chip label-chip--' + ui.safeLabelColor(lbl.colorToken),
                    'data-label-id': lbl.id,
                    text: lbl.name
                }))),
            el('div', { className: 'task-card__meta' }, assigneeNode),
            el('div', { className: 'task-card__footer' },
                el('div', { className: 'task-card__counters' },
                    el('button', {
                        type: 'button',
                        className: 'vote-btn',
                        'data-action': 'vote',
                        'data-task-id': payload.id,
                        'aria-pressed': 'false'
                    },
                        ui.svgIcon('chevron-up'),
                        el('span', { 'data-vote-count': payload.id, text: payload.voteCount || 0 })),
                    el('a', { className: 'meta-link', href: '/Tasks/Details/' + payload.id },
                        ui.svgIcon('message-square'),
                        el('span', { 'data-comment-count': payload.id, text: payload.commentCount || 0 }))))
        );

        return { article, status };
    }

    // ---- SignalR Live Synchronization ----
    const onlineCountEl = document.getElementById('board-online-count');
    const onlineUsersEl = document.getElementById('board-online-users');

    window.TaskMapAjax.connectHub({
        statusEl: document.getElementById('board-signalr-status'),
        onJoin: (conn) => conn.invoke('JoinProjectGroup', projectId),
        onLeave: (conn) => conn.invoke('LeaveProjectGroup', projectId),
        handlers: {
            OnlineUsersUpdated: (payload) => {
                if (!payload || Number(payload.projectId) !== projectId) {
                    return;
                }
                const list = Array.isArray(payload.users) ? payload.users : [];
                if (onlineCountEl) {
                    onlineCountEl.textContent = String(list.length);
                }
                if (onlineUsersEl) {
                    onlineUsersEl.textContent = list.map((u) => u.fullName).filter(Boolean).join(', ');
                }
            },
            UserJoinedProject: (payload) => {
                if (payload && Number(payload.projectId) === projectId && payload.fullName) {
                    window.TaskMapToast.show(payload.fullName + ' подключился(ась) к доске.', 'info');
                }
            },
            TaskCreated: (payload) => {
                if (!payload || Number(payload.projectId) !== projectId) {
                    return;
                }
                if (document.querySelector('.task-card[data-task-id="' + payload.id + '"]')) {
                    return;
                }
                const built = buildLiveTaskCard(payload);
                const dropzone = document.querySelector('[data-dropzone="' + built.status + '"]');
                if (dropzone) {
                    dropzone.prepend(built.article);
                    applyFilters();
                }
                window.TaskMapToast.show('Создана новая задача: «' + payload.title + '».', 'info');
            },
            TaskStatusChanged: (payload) => {
                if (payload && Number(payload.projectId) === projectId) {
                    moveCardInDom(payload.taskId, ui.normalizeStatus(payload.newStatus));
                }
            },
            TaskLabelsUpdated: (payload) => {
                if (payload && Number(payload.projectId) === projectId) {
                    renderTaskLabels(payload.taskId, payload.labels || []);
                }
            },
            TaskUpdated: (payload) => {
                const t = payload?.task;
                if (!t || Number(t.projectId) !== projectId) {
                    return;
                }
                const cardLink = document.querySelector('.task-card[data-task-id="' + t.id + '"] .task-card__link');
                if (cardLink && t.title) {
                    cardLink.textContent = t.title;
                }
                const rowLink = document.querySelector('.roadmap-row[data-roadmap-task-id="' + t.id + '"] .roadmap-row__link');
                if (rowLink && t.title) {
                    rowLink.textContent = t.title;
                }
                if (t.labels) {
                    renderTaskLabels(t.id, t.labels);
                }
            },
            TaskDeleted: (payload) => {
                if (payload && Number(payload.projectId) === projectId) {
                    removeTaskFromDom(payload.taskId);
                    window.TaskMapToast.show('Задача #' + payload.taskId + ' была удалена.', 'info');
                }
            },
            CommentAdded: (payload) => {
                if (payload && Number(payload.projectId) === projectId) {
                    const node = document.querySelector('[data-comment-count="' + payload.taskItemId + '"]');
                    if (node) {
                        node.textContent = String((Number(node.textContent) || 0) + 1);
                    }
                }
            },
            CommentDeleted: (payload) => {
                if (payload && Number(payload.projectId) === projectId) {
                    const node = document.querySelector('[data-comment-count="' + payload.taskId + '"]');
                    if (node) {
                        node.textContent = String(Math.max(0, (Number(node.textContent) || 0) - 1));
                    }
                }
            }
        }
    });
})();
