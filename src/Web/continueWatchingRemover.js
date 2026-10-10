/* Continue Watching Remover: adds an X to cards in the home screen's Continue Watching row.
 * Served by the Jellyfin plugin of the same name and injected into index.html. */
(function () {
    'use strict';

    if (window.__continueWatchingRemover) return;
    window.__continueWatchingRemover = true;

    // Home section types this X is added to (values of the "homesectionN" user setting).
    var TARGET_SECTIONS = ['resume'];
    // jellyfin-web's default home layout, used when a slot has no saved setting.
    var DEFAULT_SECTIONS = ['smalllibrarytiles', 'resume', 'resumeaudio', 'resumebook', 'livetv', 'nextup', 'latestmedia', 'none', 'none', 'none'];

    var style = document.createElement('style');
    style.textContent = [
        '.cwr-remove{position:absolute;top:.35em;right:.35em;z-index:10;width:1.9em;height:1.9em;padding:0;margin:0;',
        'border:0;border-radius:50%;background:rgba(0,0,0,.65);color:#fff;font:700 1.15em/1.9em sans-serif;text-align:center;',
        'cursor:pointer;opacity:0;transition:opacity .15s,background .15s,transform .15s}',
        '.card:hover .cwr-remove,.card:focus-within .cwr-remove{opacity:1}',
        // Touch screens have no hover, so keep the X visible there.
        '@media (hover:none){.cwr-remove{opacity:.8}}',
        '.cwr-remove:hover,.cwr-remove:focus{background:#c62828;opacity:1;transform:scale(1.1);outline:none}',
        '.cwr-remove[disabled]{cursor:wait;opacity:.4}',
        '.cwr-has-x .cardIndicators{right:2.6em}',
        '.cwr-removing{transition:opacity .25s,transform .25s;opacity:0;transform:scale(.9)}'
    ].join('');
    document.head.appendChild(style);

    var prefsCache = null; // { userId, promise }
    var seenSections = new WeakSet();

    function apiClient() {
        return window.ApiClient;
    }

    function loadHomeLayout(forceRefresh) {
        var client = apiClient();
        var userId = client && client.getCurrentUserId && client.getCurrentUserId();
        if (!userId) return Promise.resolve(null);

        if (forceRefresh || !prefsCache || prefsCache.userId !== userId) {
            var promise = client.getDisplayPreferences('usersettings', userId, 'emby')
                .then(function (prefs) { return (prefs && prefs.CustomPrefs) || {}; })
                .catch(function () { return {}; })
                .then(function (custom) {
                    // Same rules as jellyfin-web's homesections.loadSections.
                    var layout = [];
                    for (var i = 0; i < 10; i++) {
                        var value = custom['homesection' + i] || DEFAULT_SECTIONS[i];
                        if (value === 'folders') value = DEFAULT_SECTIONS[0];
                        layout.push(value);
                    }
                    if (document.documentElement.classList.contains('layout-tv')
                        && layout.indexOf('smalllibrarytiles') === -1
                        && layout.indexOf('librarybuttons') === -1) {
                        layout.unshift('smalllibrarytiles');
                    }
                    return layout;
                });
            prefsCache = { userId: userId, promise: promise };
        }
        return prefsCache.promise;
    }

    function forget(itemId) {
        var client = apiClient();
        return fetch(client.getUrl('ContinueWatchingRemover/Items/' + itemId + '/Forget'), {
            method: 'POST',
            headers: { Authorization: 'MediaBrowser Token="' + client.accessToken() + '"' }
        }).then(function (res) {
            if (!res.ok) throw new Error('HTTP ' + res.status);
            return res.json();
        });
    }

    function onRemoveClick(e) {
        e.preventDefault();
        e.stopPropagation();
        e.stopImmediatePropagation();

        var button = e.currentTarget;
        var card = button.closest('.card');
        var itemId = card && card.getAttribute('data-id');
        if (!itemId || button.disabled) return;

        button.disabled = true;
        forget(itemId).then(function () {
            var section = card.closest('.verticalSection');
            card.classList.add('cwr-removing');
            setTimeout(function () {
                card.remove();
                if (section && !section.querySelector('.card')) section.classList.add('hide');
            }, 250);
        }).catch(function (err) {
            button.disabled = false;
            console.error('[ContinueWatchingRemover] failed to remove ' + itemId, err);
            alert('Could not remove the item from Continue Watching (' + err.message + ').');
        });
    }

    // Keep presses on the X from reaching the card (which would open or play the item).
    function swallow(e) {
        e.stopPropagation();
    }

    function addButton(card) {
        if (card.querySelector('.cwr-remove')) return;
        var host = card.querySelector('.cardScalable') || card.querySelector('.cardBox');
        if (!host) return;

        var button = document.createElement('button');
        button.type = 'button';
        button.className = 'cwr-remove';
        button.title = 'Remove from Continue Watching';
        button.setAttribute('aria-label', 'Remove from Continue Watching');
        button.textContent = '✕';
        button.addEventListener('click', onRemoveClick);
        ['mousedown', 'pointerdown', 'touchstart', 'keydown'].forEach(function (type) {
            button.addEventListener(type, swallow);
        });

        if (getComputedStyle(host).position === 'static') host.style.position = 'relative';
        host.appendChild(button);
        card.classList.add('cwr-has-x');
    }

    var scanQueued = false;
    function scheduleScan() {
        if (scanQueued) return;
        scanQueued = true;
        requestAnimationFrame(function () {
            scanQueued = false;
            scan();
        });
    }

    function scan() {
        var containers = document.querySelectorAll('.homeSectionsContainer');
        if (!containers.length) return;

        // A new set of section elements means the home screen was (re)built, maybe with new settings.
        var refresh = false;
        containers.forEach(function (c) {
            var first = c.querySelector('.section0');
            if (first && !seenSections.has(first)) {
                seenSections.add(first);
                refresh = true;
            }
        });

        loadHomeLayout(refresh).then(function (layout) {
            if (!layout) return;
            containers.forEach(function (container) {
                layout.forEach(function (type, index) {
                    if (TARGET_SECTIONS.indexOf(type) === -1) return;
                    var section = container.querySelector(':scope > .section' + index);
                    if (!section) return;
                    section.querySelectorAll('.card[data-id]').forEach(addButton);
                });
            });
        });
    }

    new MutationObserver(scheduleScan).observe(document.documentElement, { childList: true, subtree: true });
    scheduleScan();
})();
