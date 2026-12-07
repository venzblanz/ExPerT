(() => {
    function getDrawerElements() {
        return {
            drawer: document.getElementById('dangoDrawer'),
            overlay: document.getElementById('dangoDrawerOverlay'),
            toggleBtn: document.querySelector('[data-drawer-toggle]')
        };
    }

    function setDrawerOpen(isOpen) {
        const { drawer, overlay, toggleBtn } = getDrawerElements();
        if (!drawer || !overlay) return;
        drawer.classList.toggle('open', isOpen);
        overlay.classList.toggle('open', isOpen);
        document.body.classList.toggle('drawer-open', isOpen);
        if (toggleBtn) {
            toggleBtn.setAttribute('aria-expanded', isOpen ? 'true' : 'false');
        }
    }

    function closeOpenPopovers(exceptEl) {
        document.querySelectorAll('details.header-popover[open]').forEach((details) => {
            if (details !== exceptEl) {
                details.removeAttribute('open');
            }
        });
    }

    // Viewport-triggered float-in reveal observer
    const prefersReducedMotion = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    let revealObserver = null;

    if (!prefersReducedMotion && 'IntersectionObserver' in window) {
        revealObserver = new IntersectionObserver(
            (entries, observer) => {
                for (const entry of entries) {
                    if (entry.isIntersecting) {
                        entry.target.classList.add('is-revealed');
                        observer.unobserve(entry.target);
                    }
                }
            },
            { threshold: 0.06, rootMargin: '0px 0px -20px 0px' }
        );
    }

    function scanRevealTargets() {
        const nodes = document.querySelectorAll('[data-reveal]:not(.is-revealed)');
        if (nodes.length === 0) return;

        if (!revealObserver) {
            nodes.forEach((el) => el.classList.add('is-revealed'));
            return;
        }

        nodes.forEach((el) => {
            if (el.dataset.revealObserved === '1') return;
            el.dataset.revealObserved = '1';
            revealObserver.observe(el);
        });
    }

    let scanQueued = false;
    function queueRevealScan() {
        if (scanQueued) return;
        scanQueued = true;
        requestAnimationFrame(() => {
            scanQueued = false;
            scanRevealTargets();
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', () => {
            scanRevealTargets();
            if (document.body) {
                new MutationObserver(queueRevealScan).observe(document.body, { childList: true, subtree: true });
            }
        });
    } else {
        scanRevealTargets();
        if (document.body) {
            new MutationObserver(queueRevealScan).observe(document.body, { childList: true, subtree: true });
        }
    }

    // Interactive skippable guided tour
    const tourSteps = [
        {
            selector: '[data-tour="burger"]',
            title: 'Menu & account drawer',
            body: 'Open this menu anytime to switch pages, visit Account & settings, rate the app, export CSV, or sign out.'
        },
        {
            selector: '[data-tour="nav"]',
            title: 'Navigate your workspace',
            body: 'Switch between your Dashboard, Expenses ledger, Categories & budgets, and your Calendar from the top pill.'
        },
        {
            selector: '[data-tour="search-bell"]',
            title: 'Instant search & notifications',
            body: 'Press Ctrl + K from anywhere to search expenses right away, or tap the bell for budget alerts and upcoming 7-day events.'
        },
        {
            selector: '[data-tour="hero-add"]',
            title: 'Log expenses & inspect daily spend',
            body: 'Click Add expense to record spending with quick-amount chips and a live budget preview. Hover or tap bars below to inspect daily totals.'
        },
        {
            selector: '[data-tour="hero-budgets"]',
            title: 'Remaining budgets deck',
            body: 'Slide through each budgeted category with the left and right arrows and keep an eye on your safe daily spending pace.'
        },
        {
            selector: '[data-tour="period-bar"]',
            title: 'Timeframes & month picker',
            body: 'Flip between This month, This week, and This year, or open the month picker to review any previous month.'
        },
        {
            selector: '[data-tour="upcoming"]',
            title: 'Upcoming events & one-click logging',
            body: 'Schedule bills, paydays, and reminders on the Calendar page. They appear right here so you can convert any bill into an expense in one click.'
        },
        {
            selector: '[data-tour="recent"]',
            title: 'Recent expenses & quick log',
            body: 'Your latest activity lives here, along with 1-tap quick log chips for frequent purchases and Repeat/Edit buttons on every row.'
        },
        {
            selector: '[data-tour="cat-budgets"]',
            title: 'Category budgets overview',
            body: 'Use the dropdown to inspect every category at once or spotlight a single category. You can replay this tour anytime in Account & settings.'
        }
    ];

    let tourState = null;

    function isElementVisible(el) {
        if (!el) return false;
        const rect = el.getBoundingClientRect();
        return rect.width > 0 && rect.height > 0;
    }

    function stopTour(markSeen) {
        if (!tourState) return;
        const { userId, backdrop, spotlight, card, onReposition, onKey } = tourState;
        if (markSeen && userId) {
            try {
                localStorage.setItem(`expert_tour_seen_${userId}`, '1');
            } catch { /* ignore storage errors */ }
        }
        window.removeEventListener('resize', onReposition);
        window.removeEventListener('scroll', onReposition, true);
        document.removeEventListener('keydown', onKey);
        backdrop.remove();
        spotlight.remove();
        card.remove();
        tourState = null;
    }

    function positionTourElements() {
        if (!tourState) return;
        const { steps, index, spotlight, card } = tourState;
        const step = steps[index];
        const target = document.querySelector(step.selector);

        const vw = window.innerWidth;
        const vh = window.innerHeight;
        const pad = 8;

        if (target && isElementVisible(target)) {
            target.classList.add('is-revealed');
            const rect = target.getBoundingClientRect();
            const top = Math.max(8, rect.top - pad);
            const left = Math.max(8, rect.left - pad);
            const width = Math.min(vw - 16, rect.width + pad * 2);
            const height = Math.min(vh - 16, rect.height + pad * 2);

            spotlight.style.display = 'block';
            spotlight.style.top = `${top}px`;
            spotlight.style.left = `${left}px`;
            spotlight.style.width = `${width}px`;
            spotlight.style.height = `${height}px`;

            const cardRect = card.getBoundingClientRect();
            const cardW = cardRect.width || Math.min(376, vw - 24);
            const cardH = cardRect.height || 220;

            let cardTop = top + height + 14;
            if (cardTop + cardH > vh - 14) {
                const above = top - cardH - 14;
                cardTop = above >= 14 ? above : Math.max(14, vh - cardH - 14);
            }

            let cardLeft = left + (width / 2) - (cardW / 2);
            cardLeft = Math.max(12, Math.min(vw - cardW - 12, cardLeft));

            card.style.top = `${cardTop}px`;
            card.style.left = `${cardLeft}px`;
        } else {
            spotlight.style.display = 'none';
            const cardRect = card.getBoundingClientRect();
            const cardW = cardRect.width || Math.min(376, vw - 24);
            const cardH = cardRect.height || 220;
            card.style.top = `${Math.max(16, (vh - cardH) / 2)}px`;
            card.style.left = `${Math.max(12, (vw - cardW) / 2)}px`;
        }
    }

    function renderTourStep() {
        if (!tourState) return;
        const { steps, index, card } = tourState;
        const step = steps[index];
        const isFirst = index === 0;
        const isLast = index === steps.length - 1;

        const target = document.querySelector(step.selector);
        if (target && isElementVisible(target)) {
            target.classList.add('is-revealed');
            const rect = target.getBoundingClientRect();
            if (rect.top < 84 || rect.bottom > window.innerHeight - 40) {
                target.scrollIntoView({ behavior: 'smooth', block: 'center' });
            }
        }

        const dotsHtml = steps.map((_, i) =>
            `<span style="height:6px;flex:1;border-radius:9999px;background:${i === index ? '#3A2014' : 'rgba(92,58,40,0.18)'};transition:background 180ms ease;"></span>`
        ).join('');

        card.innerHTML = `
            <div style="display:flex;align-items:center;justify-content:space-between;gap:0.75rem;">
                <span class="chip chip-none">Step ${index + 1} of ${steps.length}</span>
                <button type="button" data-tour-action="skip" style="font-size:0.78rem;font-weight:600;color:#7A6354;background:none;border:none;padding:0.2rem 0.4rem;">Skip tour</button>
            </div>
            <h3 style="margin-top:0.75rem;font-family:var(--font-display);font-size:1.15rem;font-weight:800;color:#241710;line-height:1.25;">${step.title}</h3>
            <p style="margin-top:0.45rem;font-size:0.86rem;line-height:1.5;color:#5E483A;">${step.body}</p>
            <div style="display:flex;gap:4px;margin-top:1rem;">${dotsHtml}</div>
            <div style="margin-top:1.1rem;display:flex;align-items:center;justify-content:space-between;gap:0.6rem;">
                <button type="button" data-tour-action="prev" class="app-btn-secondary app-btn-sm" ${isFirst ? 'disabled' : ''}>Back</button>
                <button type="button" data-tour-action="next" class="app-btn-primary app-btn-sm">${isLast ? 'Finish' : 'Next →'}</button>
            </div>
        `;

        positionTourElements();
        setTimeout(positionTourElements, 280);
    }

    function launchTourNow(userId, force, attempt) {
        if (!force && userId) {
            try {
                if (localStorage.getItem(`expert_tour_seen_${userId}`) === '1') {
                    return false;
                }
            } catch { /* ignore */ }
        }

        const availableSteps = tourSteps.filter((s) => {
            const el = document.querySelector(s.selector);
            return el && isElementVisible(el);
        });

        if (availableSteps.length === 0) {
            if (attempt < 15) {
                setTimeout(() => launchTourNow(userId, force, attempt + 1), 100);
            }
            return false;
        }

        // Clean ?tour=1 silently without firing Blazor enhanced navigation
        if (window.location.search.includes('tour=1')) {
            try {
                window.history.replaceState(null, '', window.location.pathname);
            } catch { /* ignore */ }
        }

        stopTour(false);
        setDrawerOpen(false);
        closeOpenPopovers(null);

        const backdrop = document.createElement('div');
        backdrop.className = 'tour-backdrop';
        backdrop.setAttribute('aria-hidden', 'true');

        const spotlight = document.createElement('div');
        spotlight.className = 'tour-spotlight';
        spotlight.setAttribute('aria-hidden', 'true');

        const card = document.createElement('div');
        card.className = 'tour-card';
        card.setAttribute('role', 'dialog');
        card.setAttribute('aria-modal', 'true');
        card.setAttribute('aria-label', 'Guided app walkthrough');

        document.body.appendChild(backdrop);
        document.body.appendChild(spotlight);
        document.body.appendChild(card);

        const onReposition = () => positionTourElements();
        const onKey = (e) => {
            if (!tourState) return;
            if (e.key === 'Escape') {
                e.preventDefault();
                stopTour(true);
            } else if (e.key === 'ArrowRight') {
                e.preventDefault();
                if (tourState.index < tourState.steps.length - 1) {
                    tourState.index++;
                    renderTourStep();
                } else {
                    stopTour(true);
                }
            } else if (e.key === 'ArrowLeft' && tourState.index > 0) {
                e.preventDefault();
                tourState.index--;
                renderTourStep();
            }
        };

        card.addEventListener('click', (e) => {
            const btn = e.target instanceof Element ? e.target.closest('[data-tour-action]') : null;
            if (!btn || !tourState) return;
            const action = btn.getAttribute('data-tour-action');
            if (action === 'skip') {
                stopTour(true);
            } else if (action === 'prev' && tourState.index > 0) {
                tourState.index--;
                renderTourStep();
            } else if (action === 'next') {
                if (tourState.index < tourState.steps.length - 1) {
                    tourState.index++;
                    renderTourStep();
                } else {
                    stopTour(true);
                }
            }
        });

        backdrop.addEventListener('click', () => stopTour(true));

        window.addEventListener('resize', onReposition);
        window.addEventListener('scroll', onReposition, true);
        document.addEventListener('keydown', onKey);

        tourState = {
            userId,
            steps: availableSteps,
            index: 0,
            backdrop,
            spotlight,
            card,
            onReposition,
            onKey
        };

        renderTourStep();
        return true;
    }

    window.expertTour = {
        start: (userId, force) => launchTourNow(userId, !!force, 0),
        stop: () => stopTour(true)
    };

    document.addEventListener('keydown', (e) => {
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
            e.preventDefault();
            stopTour(true);
            const headerInput = document.getElementById('headerSearchInput');
            if (headerInput && headerInput.offsetParent !== null) {
                setDrawerOpen(false);
                closeOpenPopovers(null);
                headerInput.focus();
                headerInput.select();
                return;
            }
            const drawerInput = document.getElementById('drawerSearchInput');
            if (drawerInput) {
                setDrawerOpen(true);
                setTimeout(() => {
                    drawerInput.focus();
                    drawerInput.select();
                }, 160);
            }
            return;
        }

        if (e.key === 'Escape') {
            const active = document.activeElement;
            if (active && (active.id === 'headerSearchInput' || active.id === 'drawerSearchInput')) {
                active.blur();
            }
            setDrawerOpen(false);
            closeOpenPopovers(null);
        }
    });

    document.addEventListener('click', (e) => {
        const target = e.target;
        if (!(target instanceof Element)) return;

        const toggleTrigger = target.closest('[data-drawer-toggle]');
        if (toggleTrigger) {
            e.preventDefault();
            const { drawer } = getDrawerElements();
            const isOpen = drawer ? drawer.classList.contains('open') : false;
            closeOpenPopovers(null);
            setDrawerOpen(!isOpen);
            return;
        }

        if (target.closest('[data-drawer-close]') || target.id === 'dangoDrawerOverlay') {
            setDrawerOpen(false);
            return;
        }

        if (target.closest('#dangoDrawer a')) {
            setDrawerOpen(false);
            return;
        }

        const clickedPopover = target.closest('details.header-popover');
        closeOpenPopovers(clickedPopover);
    });

    document.addEventListener('blazor:enhancedload', () => {
        if (window.location.pathname !== '/') {
            stopTour(false);
        }
        setDrawerOpen(false);
        closeOpenPopovers(null);
        queueRevealScan();
    });
})();
