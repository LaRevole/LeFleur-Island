// Unified control bridge for LeFleur Island embedded music players:
// Syncs Like, Repeat, and Shuffle buttons across Yandex Music, VK Music, YouTube Music,
// YouTube, Spotify, SoundCloud, Deezer, and Apple Music without stealing focus.
(function () {
    'use strict';
    if (window.__islandMusic) return;

    function detectSite() {
        var host = (location.hostname || '').toLowerCase();
        if (host.indexOf('yandex') >= 0 || host.indexOf('ya.ru') >= 0) return 'yandex';
        if (host.indexOf('vk.') >= 0) return 'vk';
        if (host.indexOf('music.youtube') >= 0) return 'ytmusic';
        if (host.indexOf('youtube') >= 0) return 'youtube';
        if (host.indexOf('spotify') >= 0) return 'spotify';
        if (host.indexOf('soundcloud') >= 0) return 'soundcloud';
        if (host.indexOf('deezer') >= 0) return 'deezer';
        if (host.indexOf('apple') >= 0) return 'apple';
        return 'other';
    }

    var SELECTORS = {
        yandex: {
            like: [
                '[class*="PlayerBar" i] [data-test-id="LIKE_BUTTON"]',
                '[class*="PlayerBar" i] button[class*="LikeButton" i]',
                '[class*="PlayerBar" i] button[aria-label="Нравится" i]',
                '[class*="PlayerBar" i] button[aria-label*="Убрать отметку" i]',
                '[class*="PlayerBar" i] button[aria-label*="Удалить отметку" i]',
                '[class*="PlayerBar" i] button[aria-label*="Like" i]',
                '[data-test-id="LIKE_BUTTON"]',
                '.player-controls button.d-like',
                'button.d-like'
            ],
            repeat: [
                '[class*="PlayerBar" i] [data-test-id="REPEAT_BUTTON"]',
                '[data-test-id="REPEAT_BUTTON"]',
                '[class*="PlayerBar" i] [data-component*="Repeat" i]',
                '[class*="PlayerBar" i] button[class*="Repeat" i]',
                'button[class*="RepeatButton" i]',
                'button.player-controls__btn_repeat',
                '[class*="PlayerBar" i] button[aria-label*="Повтор" i]',
                '[class*="PlayerBar" i] button[aria-label*="Repeat" i]'
            ],
            shuffle: [
                '[class*="PlayerBar" i] [data-test-id="SHUFFLE_BUTTON"]',
                '[data-test-id="SHUFFLE_BUTTON"]',
                '[class*="PlayerBar" i] [data-component*="Shuffle" i]',
                '[class*="PlayerBar" i] button[class*="Shuffle" i]',
                'button[class*="ShuffleButton" i]',
                'button.player-controls__btn_shuffle',
                '[class*="PlayerBar" i] button[aria-label*="Перемеш" i]',
                '[class*="PlayerBar" i] button[aria-label*="Случайн" i]',
                '[class*="PlayerBar" i] button[aria-label*="По порядку" i]',
                '[class*="PlayerBar" i] button[aria-label*="Shuffle" i]',
                'button[aria-label*="Перемеш" i]',
                'button[aria-label*="Случайн" i]',
                'button[aria-label*="Shuffle" i]'
            ]
        },
        vk: {
            like: [
                '[data-testid="audio-player-like-button"]',
                '[data-testid*="AudioPlayer" i] [data-testid*="like" i]',
                '[data-testid*="AudioPlayer" i] [data-testid*="add" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Добавить" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Удалить" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Нравится" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Убрать" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Добавлено" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Add" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Remove" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Like" i]',
                '.audio_page_player_add',
                '.top_audio_player_btn_add',
                '.audio_page_player button[aria-label*="Добавить" i]',
                '.audio_page_player button[aria-label*="Удалить" i]',
                '.audio_page_player [role="button"][aria-label*="Добавить" i]',
                '.audio_page_player [role="button"][aria-label*="Удалить" i]'
            ],
            repeat: [
                '[data-testid="audio-player-repeat-button"]',
                '[data-testid*="AudioPlayer" i] [data-testid*="repeat" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Повтор" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Repeat" i]',
                '.audio_page_player_btn_repeat',
                '.top_audio_player_btn_repeat',
                '.audio_page_player button[aria-label*="Повтор" i]',
                '.audio_page_player [role="button"][aria-label*="Повтор" i]',
                '[class*="audio_page_player" i] [class*="repeat" i]'
            ],
            shuffle: [
                '[data-testid="audio-player-shuffle-button"]',
                '[data-testid*="AudioPlayer" i] [data-testid*="shuffle" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Перемеш" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Случайн" i]',
                '[class*="AudioPlayer" i] button[aria-label*="Shuffle" i]',
                '.audio_page_player_btn_shuffle',
                '.top_audio_player_btn_shuffle',
                '.audio_page_player button[aria-label*="Перемеш" i]',
                '.audio_page_player button[aria-label*="Случайн" i]',
                '.audio_page_player [role="button"][aria-label*="Перемеш" i]',
                '[class*="audio_page_player" i] [class*="shuffle" i]'
            ]
        },
        ytmusic: {
            like: [
                'ytmusic-player-bar #like-button-renderer ytmusic-like-button-renderer button[aria-pressed]',
                'ytmusic-player-bar tp-yt-paper-icon-button.like',
                'ytmusic-player-bar button[aria-label*="Нравится" i]',
                'ytmusic-player-bar button[aria-label*="Like" i]'
            ],
            repeat: [
                'ytmusic-player-bar tp-yt-paper-icon-button.repeat',
                'ytmusic-player-bar button[aria-label*="Повтор" i]',
                'ytmusic-player-bar button[aria-label*="Repeat" i]'
            ],
            shuffle: [
                'ytmusic-player-bar tp-yt-paper-icon-button.shuffle',
                'ytmusic-player-bar button[aria-label*="Перемеш" i]',
                'ytmusic-player-bar button[aria-label*="Shuffle" i]'
            ]
        },
        youtube: {
            like: [
                'like-button-view-model button',
                '#segmented-like-button button'
            ],
            repeat: [],
            shuffle: []
        },
        spotify: {
            like: [
                '[data-testid="add-button"]',
                '[data-testid="HeartButton"]',
                'footer button[aria-label*="Save to Your Library" i]',
                'footer button[aria-label*="Remove from Your Library" i]',
                'footer button[aria-label*="Добавить в медиатеку" i]',
                'footer button[aria-label*="Удалить из медиатеки" i]'
            ],
            repeat: ['[data-testid="control-button-repeat"]'],
            shuffle: ['[data-testid="control-button-shuffle"]']
        },
        soundcloud: {
            like: ['.playbackSoundBadge__like', '.playControls button.sc-button-like'],
            repeat: ['.playControls .repeatControl'],
            shuffle: ['.playControls .shuffleControl']
        },
        deezer: {
            like: ['[data-testid="add_to_favorite_button"]', '#page_player button[aria-label*="Favorite" i]', '#page_player button[aria-label*="Избранн" i]'],
            repeat: ['[data-testid="repeat_button_off"]', '[data-testid="repeat_button_all"]', '[data-testid="repeat_button_one"]', '#page_player button[aria-label*="Repeat" i]'],
            shuffle: ['[data-testid="shuffle_button"]', '#page_player button[aria-label*="Shuffle" i]']
        },
        apple: {
            like: ['button[aria-label*="Favorite" i]', 'button[aria-label*="Love" i]', 'button[aria-label*="Избранн" i]'],
            repeat: ['button[aria-label*="Repeat" i]', 'button[aria-label*="Повтор" i]'],
            shuffle: ['button[aria-label*="Shuffle" i]', 'button[aria-label*="Перемеш" i]']
        }
    };

    function isDisabled(el) {
        if (!el) return true;
        return Boolean(el.disabled || el.getAttribute('aria-disabled') === 'true');
    }

    function asClickable(el) {
        if (!el) return null;
        var tag = (el.tagName || '').toUpperCase();
        if (tag === 'BUTTON' || tag === 'A' || tag === 'INPUT' || el.getAttribute('role') === 'button') return el;
        try {
            var inside = el.querySelector && el.querySelector('button, [role="button"], a');
            if (inside) return inside;
            var up = el.closest && el.closest('button, [role="button"], a');
            if (up) return up;
        } catch (e) {}
        return el;
    }

    function isInTrackRow(el) {
        try {
            return Boolean(el && el.closest && el.closest('.audio_row, [data-audio], [class*="AudioRow" i], [class*="TrackRow" i]'));
        } catch (e) { return false; }
    }

    function labelOf(el) {
        if (!el) return '';
        var parts = [
            el.getAttribute('aria-label') || '',
            el.getAttribute('title') || '',
            el.getAttribute('data-tooltip-text') || ''
        ];
        try {
            var hidden = el.querySelectorAll('.blind_label, .vkuiVisuallyHidden, [class*="VisuallyHidden" i]');
            for (var i = 0; i < hidden.length; i++) parts.push(hidden[i].textContent || '');
        } catch (e) {}
        return parts.join(' ').replace(/\s+/g, ' ').trim().toLowerCase();
    }

    function isDislikeElement(el) {
        var tid = (el.getAttribute('data-test-id') || el.getAttribute('data-testid') || '').toLowerCase();
        var cls = (el.className || '').toString().toLowerCase();
        var lbl = labelOf(el);
        return tid.indexOf('dislike') >= 0 || cls.indexOf('dislike') >= 0 ||
            lbl.indexOf('dislike') >= 0 || lbl.indexOf('не нравится') >= 0 || lbl.indexOf('дизлайк') >= 0;
    }

    function vkButtonMatches(btn, kind) {
        var tid = (btn.getAttribute('data-testid') || btn.getAttribute('data-test-id') || '').toLowerCase();
        var cls = (typeof btn.className === 'string' ? btn.className : '').toLowerCase();
        var lbl = labelOf(btn);

        var iconText = '';
        try {
            var icons = btn.querySelectorAll('svg, use');
            for (var k = 0; k < icons.length; k++) {
                var ic = icons[k];
                var icCls = (typeof ic.className === 'string' ? ic.className : (ic.className && ic.className.baseVal) || '').toLowerCase();
                var icHref = (ic.getAttribute('xlink:href') || ic.getAttribute('href') || '').toLowerCase();
                iconText += ' ' + icCls + ' ' + icHref;
            }
        } catch (e) {}

        var meta = tid + ' ' + cls + ' ' + lbl + ' ' + iconText;
        if (meta.indexOf('playlist') >= 0 || meta.indexOf('плейлист') >= 0 ||
            meta.indexOf('queue') >= 0 || meta.indexOf('очеред') >= 0 ||
            meta.indexOf('volume') >= 0 || meta.indexOf('mute') >= 0 ||
            meta.indexOf('close') >= 0 || meta.indexOf('закрыт') >= 0 ||
            meta.indexOf('share') >= 0 || meta.indexOf('поделит') >= 0 ||
            meta.indexOf('more') >= 0 || meta.indexOf('menu') >= 0 ||
            meta.indexOf('текст') >= 0 || meta.indexOf('lyrics') >= 0) return false;

        if (kind === 'repeat') return meta.indexOf('repeat') >= 0 || lbl.indexOf('повтор') >= 0;
        if (kind === 'shuffle') return meta.indexOf('shuffle') >= 0 || lbl.indexOf('перемеш') >= 0 || lbl.indexOf('случайн') >= 0;
        if (kind === 'like') {
            if (isDislikeElement(btn)) return false;
            return tid.indexOf('like') >= 0 || tid.indexOf('favorite') >= 0 || tid.indexOf('add') >= 0 ||
                cls.indexOf('player_add') >= 0 || cls.indexOf('btn_add') >= 0 ||
                iconText.indexOf('like') >= 0 || iconText.indexOf('heart') >= 0 ||
                iconText.indexOf('vkuiicon--add') >= 0 || iconText.indexOf('vkuiicon--done') >= 0 ||
                iconText.indexOf('vkuiicon--check') >= 0 || iconText.indexOf('vkuiicon--favorite') >= 0 ||
                lbl.indexOf('нравит') >= 0 || lbl.indexOf('добав') >= 0 || lbl.indexOf('удалит') >= 0 ||
                lbl.indexOf('убрат') >= 0 || lbl.indexOf('мои аудио') >= 0 || lbl.indexOf('моей музык') >= 0 ||
                lbl.indexOf('избранн') >= 0;
        }
        return false;
    }

    function findVkToolbarContainer() {
        try {
            var all = document.querySelectorAll('button, [role="button"]');
            for (var i = 0; i < all.length; i++) {
                var b = all[i];
                if (!b || isInTrackRow(b)) continue;
                var lbl = labelOf(b);
                var iconHtml = '';
                try { iconHtml = b.innerHTML.toLowerCase(); } catch (e) {}
                var isNavCtrl = /(следующ|предыдущ|пауза|воспр|next|prev|skip_next|skip_prev|pause_)/i.test(lbl + ' ' + iconHtml);
                if (!isNavCtrl) continue;
                var cur = b.parentElement;
                for (var depth = 0; depth < 5 && cur && cur !== document.body; depth++) {
                    var cnt = cur.querySelectorAll('button, [role="button"]').length;
                    if (cnt >= 4 && cnt <= 18 && !isInTrackRow(cur)) return cur;
                    cur = cur.parentElement;
                }
            }
        } catch (e) {}
        return null;
    }

    function pickBestFromButtons(btns, kind, isVk) {
        var enabledFallback = null;
        for (var i = 0; i < btns.length; i++) {
            var btn = asClickable(btns[i]);
            if (!btn || (isVk && isInTrackRow(btn))) continue;
            if (!vkButtonMatches(btn, kind)) continue;
            var vis = btn.offsetParent !== null || btn.getClientRects().length > 0;
            if (vis && !isDisabled(btn)) return btn;
            if (!isDisabled(btn) && !enabledFallback) enabledFallback = btn;
        }
        return enabledFallback;
    }

    function findVkPlayerButton(kind) {
        try {
            var scopes = document.querySelectorAll(
                '.audio_page_player, .top_audio_player, [data-testid*="AudioPlayer" i], [class*="AudioPlayer" i], [class*="StickyPlayer" i], [class*="Playback" i], [class*="PlayerBar" i]'
            );
            var enabledFallback = null;
            for (var s = 0; s < scopes.length; s++) {
                if (isInTrackRow(scopes[s])) continue;
                var matched = pickBestFromButtons(scopes[s].querySelectorAll('button, [role="button"], .audio_page_player_ctrl'), kind, true);
                if (matched) {
                    var vis = matched.offsetParent !== null || matched.getClientRects().length > 0;
                    if (vis && !isDisabled(matched)) return matched;
                    if (!enabledFallback) enabledFallback = matched;
                }
            }
            if (enabledFallback) return enabledFallback;

            var toolbar = findVkToolbarContainer();
            if (toolbar) {
                var fromToolbar = pickBestFromButtons(toolbar.querySelectorAll('button, [role="button"]'), kind, true);
                if (fromToolbar) return fromToolbar;
            }

            // Global fallback for hashed CSS module toolbars: strict VK player phrases only (skip track rows).
            var allBtns = document.querySelectorAll('button, [role="button"]');
            for (var i = 0; i < allBtns.length; i++) {
                var btn = asClickable(allBtns[i]);
                if (!btn || isInTrackRow(btn) || isDisabled(btn)) continue;
                var lbl = labelOf(btn);
                var html = '';
                try { html = (btn.innerHTML || '').toLowerCase(); } catch (e) {}
                var ok = false;
                if (kind === 'repeat') ok = lbl.indexOf('повтор') >= 0 || lbl.indexOf('repeat') >= 0 || html.indexOf('repeat') >= 0;
                else if (kind === 'shuffle') ok = lbl.indexOf('перемеш') >= 0 || lbl.indexOf('случайн') >= 0 || lbl.indexOf('shuffle') >= 0 || html.indexOf('shuffle') >= 0;
                else if (kind === 'like' && !isDislikeElement(btn))
                    ok = lbl.indexOf('нравится') >= 0 || lbl.indexOf('мои аудио') >= 0 || lbl.indexOf('моей музык') >= 0 || lbl.indexOf('избранн') >= 0;
                if (ok) return btn;
            }
        } catch (e) {}
        return null;
    }

    function findButtonBySvgHint(site, kind) {
        if (site === 'yandex' && (kind === 'shuffle' || kind === 'repeat')) {
            try {
                var scope = document.querySelector('[class*="PlayerBar" i]') || document;
                var uses = scope.querySelectorAll('button use');
                for (var i = 0; i < uses.length; i++) {
                    var href = (uses[i].getAttribute('xlink:href') || uses[i].getAttribute('href') || '').toLowerCase();
                    if (href.indexOf(kind) >= 0) {
                        var b = uses[i].closest('button');
                        if (b) return b;
                    }
                }
            } catch (e) {}
            return null;
        }
        if (site === 'vk') return findVkPlayerButton(kind);
        return null;
    }

    function findBtn(kind) {
        var site = detectSite();
        var list = (SELECTORS[site] && SELECTORS[site][kind]) || [];
        var hiddenEnabled = null;
        var visibleFallback = null;
        var anyFallback = null;
        for (var i = 0; i < list.length; i++) {
            var els;
            try { els = document.querySelectorAll(list[i]); } catch (e) { continue; }
            for (var j = 0; j < els.length; j++) {
                var el = asClickable(els[j]);
                if (!el) continue;
                if (site === 'vk' && isInTrackRow(el)) continue;
                if (kind === 'like' && isDislikeElement(el)) continue;
                var visible = el.offsetParent !== null || el.getClientRects().length > 0;
                var disabled = isDisabled(el);
                if (visible && !disabled) return el;
                if (!disabled && !hiddenEnabled) hiddenEnabled = el;
                if (visible && !visibleFallback) visibleFallback = el;
                if (!anyFallback) anyFallback = el;
            }
        }
        return findButtonBySvgHint(site, kind) || hiddenEnabled || visibleFallback || anyFallback;
    }

    function hasFilledLikeVisual(el) {
        try {
            var nodes = el.querySelectorAll('svg, use, span');
            for (var i = 0; i < nodes.length; i++) {
                var n = nodes[i];
                var cls = (typeof n.className === 'string' ? n.className : (n.className && n.className.baseVal) || '').toLowerCase();
                if (cls.indexOf('liked') >= 0 && cls.indexOf('unliked') < 0) return true;
                if (cls.indexOf('vkuiicon--done') >= 0 || cls.indexOf('vkuiicon--check') >= 0) return true;
                if ((cls.indexOf('vkuiicon--like_') >= 0 || cls.indexOf('vkuiicon--favorite_') >= 0) && cls.indexOf('outline') < 0) return true;
                var href = (n.getAttribute('xlink:href') || n.getAttribute('href') || '').toLowerCase();
                if (href.indexOf('liked') >= 0 || href.indexOf('heart_filled') >= 0 || href.indexOf('like_filled') >= 0 ||
                    href.indexOf('done_') >= 0 || href.indexOf('check_') >= 0) return true;
            }
        } catch (e) {}
        return false;
    }

    function rgbChroma(colorStr) {
        if (!colorStr) return 0;
        var m = colorStr.match(/rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)(?:\s*,\s*([\d.]+))?\s*\)/i);
        if (!m) return 0;
        if (m[4] !== undefined && parseFloat(m[4]) < 0.1) return 0;
        var r = parseInt(m[1], 10), g = parseInt(m[2], 10), b = parseInt(m[3], 10);
        return Math.max(r, g, b) - Math.min(r, g, b);
    }

    function hasVkAccentVisual(el) {
        try {
            if (typeof getComputedStyle !== 'function') return false;
            var targets = [el];
            var svg = el.querySelector && el.querySelector('svg, path');
            if (svg) targets.push(svg);
            for (var i = 0; i < targets.length; i++) {
                var st = getComputedStyle(targets[i]);
                if (rgbChroma(st.color) >= 55 || rgbChroma(st.fill) >= 55) return true;
            }
        } catch (e) {}
        return false;
    }

    function readActive(el, kind) {
        if (!el || isDisabled(el)) return null;
        var pressed = el.getAttribute('aria-pressed');
        if (pressed === 'true' || pressed === 'mixed') return true;
        if (pressed === 'false') return false;
        var checked = el.getAttribute('aria-checked');
        if (checked === 'true' || checked === 'mixed') return true;
        if (checked === 'false') return false;
        var cls = (el.className || '').toString().toLowerCase();
        var lbl = labelOf(el);
        if (el.getAttribute('data-active') === 'true' || el.getAttribute('data-liked') === 'true' || el.getAttribute('data-selected') === 'true') return true;
        if (cls.indexOf('active') >= 0 || cls.indexOf('selected') >= 0 || cls.indexOf('--pressed') >= 0 ||
            (cls.indexOf('liked') >= 0 && cls.indexOf('unliked') < 0) ||
            /(?:^|[\s_-])added(?:$|[\s_-])/.test(cls) ||
            cls.indexOf('_on') >= 0 || cls.indexOf('m-shuffling') >= 0 || cls.indexOf('m-all') >= 0 || cls.indexOf('m-one') >= 0 ||
            cls.indexOf('audio_page_player_btn_enabled') >= 0 || cls.indexOf('d-like_on') >= 0) return true;
        try {
            if (el.querySelector('[class*="--active" i], [class*="_active" i], [class*="btn_enabled" i]')) return true;
        } catch (e) {}
        if (lbl.indexOf('убрать') >= 0 || lbl.indexOf('удалить') >= 0 || lbl.indexOf('снять') >= 0 ||
            lbl.indexOf('добавлено') >= 0 || lbl.indexOf('не повторять') >= 0 || lbl.indexOf('не перемеш') >= 0 ||
            lbl.indexOf('remove') >= 0 || lbl.indexOf('delete') >= 0 || lbl.indexOf('отключить') >= 0 || lbl.indexOf('disable') >= 0 ||
            lbl.indexOf('выключить') >= 0 || lbl.indexOf('unfavorite') >= 0 || lbl.indexOf('unlike') >= 0) return true;
        if (kind === 'like' && hasFilledLikeVisual(el)) return true;
        if (detectSite() === 'vk' && hasVkAccentVisual(el)) return true;
        return false;
    }

    function readRepeat(el) {
        if (!el || isDisabled(el)) return null;
        var site = detectSite();
        var cls = (el.className || '').toString().toLowerCase();
        var tid = (el.getAttribute('data-test-id') || el.getAttribute('data-testid') || '').toLowerCase();
        var lbl = labelOf(el);
        var checked = el.getAttribute('aria-checked');
        var pressed = el.getAttribute('aria-pressed');
        var useEl = el.querySelector('use, svg');
        var href = useEl ? (useEl.getAttribute('xlink:href') || useEl.getAttribute('href') || '').toLowerCase() : '';
        var svgCls = useEl ? (typeof useEl.className === 'string' ? useEl.className : (useEl.className && useEl.className.baseVal) || '').toLowerCase() : '';
        if (tid === 'repeat_button_one' || checked === 'mixed' || cls.indexOf('m-one') >= 0 ||
            cls.indexOf('_one') >= 0 || cls.indexOf('--one') >= 0 || cls.indexOf('repeat-one') >= 0 ||
            cls.indexOf('repeatone') >= 0 || href.indexOf('repeat_one') >= 0 || href.indexOf('repeatone') >= 0 ||
            svgCls.indexOf('repeat_1') >= 0 || svgCls.indexOf('repeat-one') >= 0) return 'track';
        if (cls.indexOf('active') >= 0 && (lbl.indexOf('один') >= 0 || lbl.indexOf('трек') >= 0 || lbl.indexOf('one') >= 0 || lbl.indexOf(' 1') >= 0)) return 'track';
        if ((pressed === 'true' || el.getAttribute('data-repeat') === 'one') &&
            (lbl.indexOf('один') >= 0 || lbl.indexOf('трек') >= 0 || lbl.indexOf('one') >= 0)) return 'track';
        var on = readActive(el, 'repeat');
        if (!on) return 'none';
        if (site === 'vk' && (cls.indexOf('audio_page_player_btn_repeat') >= 0 || cls.indexOf('top_audio_player_btn_repeat') >= 0 ||
            lbl.indexOf('текущ') >= 0 || lbl.indexOf('композиц') >= 0 || lbl.indexOf('трек') >= 0 || lbl.indexOf('эту') >= 0)) return 'track';
        return 'list';
    }

    function readTrackUrl(site) {
        try {
            if (site === 'yandex') {
                var containers = document.querySelectorAll('[class*="PlayerBar" i], footer, [class*="Bar_root" i]');
                for (var c = 0; c < containers.length; c++) {
                    var links = containers[c].querySelectorAll('a[href*="/track/"]');
                    for (var i = 0; i < links.length; i++) {
                        var href = links[i].getAttribute('href') || '';
                        var m = href.match(/\/(?:album\/\d+\/)?track\/\d+/);
                        if (m) return 'https://' + location.hostname + m[0];
                    }
                }
                // Modern Yandex Music uses hashed CSS-module classes: check bottom-bar links near viewport bottom.
                var allLinks = document.querySelectorAll('a[href*="/track/"]');
                var h = window.innerHeight || 0;
                for (var j = 0; j < allLinks.length; j++) {
                    var r = allLinks[j].getBoundingClientRect ? allLinks[j].getBoundingClientRect() : null;
                    if (r && h > 200 && r.top >= h - 180 && r.height > 0) {
                        var href2 = allLinks[j].getAttribute('href') || '';
                        var m2 = href2.match(/\/(?:album\/\d+\/)?track\/\d+/);
                        if (m2) return 'https://' + location.hostname + m2[0];
                    }
                }
                var cur = location.pathname.match(/^\/(?:album\/\d+\/)?track\/\d+/);
                if (cur) return 'https://' + location.hostname + cur[0];
            }
        } catch (e) {}
        return null;
    }

    function normalizeTokens(s) {
        return String(s || '').toLowerCase()
            .replace(/ё/g, 'е')
            .replace(/[^a-zа-я0-9]+/gi, ' ')
            .trim()
            .split(/\s+/)
            .filter(function (t) { return t.length >= 2; });
    }

    function playTrack(artist, title) {
        var site = detectSite();
        if (site !== 'yandex') return false;
        try {
            var path = location.pathname || '';
            if (/\/(?:album\/\d+\/)?track\/\d+/.test(path)) {
                var pageSelectors = [
                    '[class*="PageHeader" i] button[data-test-id="PLAY_BUTTON"]',
                    '[class*="PageHeader" i] button[aria-label*="Слушать" i]',
                    '[class*="PageHeader" i] button[aria-label*="Воспроизвести" i]',
                    '[class*="PageHeader" i] button[aria-label*="Play" i]',
                    'main button[data-test-id="PLAY_BUTTON"]',
                    'main button[class*="PlayButton" i]',
                    'main button[aria-label*="Слушать" i]',
                    'main button[aria-label*="Воспроизвести" i]',
                    'button[aria-label*="Слушать" i]'
                ];
                for (var i = 0; i < pageSelectors.length; i++) {
                    var btn = document.querySelector(pageSelectors[i]);
                    if (btn && !isDisabled(btn)) {
                        var lbl = labelOf(btn);
                        if (lbl.indexOf('пауз') >= 0 || lbl.indexOf('pause') >= 0) return true;
                        if (clickEl(btn)) return true;
                    }
                }
                var mainBtns = document.querySelectorAll('main button, [role="main"] button');
                for (var m = 0; m < mainBtns.length; m++) {
                    var mb = mainBtns[m];
                    if (!mb || isDisabled(mb) || isDislikeElement(mb)) continue;
                    var t = ((mb.textContent || '') + ' ' + labelOf(mb)).toLowerCase();
                    if (t.indexOf('слушать') >= 0 || t.indexOf('воспроизвести') >= 0 || t === 'play') {
                        if (t.indexOf('пауз') >= 0 || t.indexOf('pause') >= 0) return true;
                        if (clickEl(mb)) return true;
                    }
                }
            }

            var titleTokens = normalizeTokens(title);
            var artistTokens = normalizeTokens(artist);
            if (titleTokens.length === 0) return false;
            var rows = document.querySelectorAll('[data-test-id="TRACK"], [class*="Track_root" i], [class*="HorizontalCard" i], [class*="CommonTrack" i], .d-track');
            var bestRow = null;
            var bestScore = 0;
            for (var r = 0; r < rows.length; r++) {
                var row = rows[r];
                var txt = (row.textContent || '').toLowerCase().replace(/ё/g, 'е');
                if (!txt) continue;
                var matchedTitle = 0;
                for (var t = 0; t < titleTokens.length; t++)
                    if (txt.indexOf(titleTokens[t]) >= 0) matchedTitle++;
                if (matchedTitle === 0 || matchedTitle * 2 < titleTokens.length) continue;
                var score = matchedTitle * 10;
                for (var a = 0; a < artistTokens.length; a++)
                    if (txt.indexOf(artistTokens[a]) >= 0) score += 6;
                if (row.querySelector('a[href*="/track/"]')) score += 3;
                if (score > bestScore) { bestScore = score; bestRow = row; }
            }
            if (bestRow) {
                var playSelectors = [
                    'button[data-test-id*="PLAY" i]',
                    'button[aria-label*="Слушать" i]',
                    'button[aria-label*="Воспроизвести" i]',
                    'button[aria-label*="Play" i]',
                    '[class*="PlayButton" i]',
                    '[class*="Cover" i] button',
                    'button'
                ];
                for (var p = 0; p < playSelectors.length; p++) {
                    var pbtn = bestRow.querySelector(playSelectors[p]);
                    if (pbtn && !isDisabled(pbtn) && !isDislikeElement(pbtn)) {
                        if (clickEl(pbtn)) return true;
                    }
                }
                bestRow.dispatchEvent(new MouseEvent('dblclick', { bubbles: true, cancelable: true, view: window }));
                return true;
            }
        } catch (e) {}
        return false;
    }

    var lastJson = '';
    function sync(force) {
        try {
            var site = detectSite();
            var likeBtn = findBtn('like');
            var repeatBtn = findBtn('repeat');
            var shuffleBtn = findBtn('shuffle');
            var liked = readActive(likeBtn, 'like');
            var repeat = readRepeat(repeatBtn);
            var shuffle = readActive(shuffleBtn, 'shuffle');

            if (site === 'vk' && window.__islandVkBridge) {
                var vk = window.__islandVkBridge;
                var br = vk.getRepeat ? vk.getRepeat() : null;
                if (br !== null && (repeat === null || (repeat === 'none' && br !== 'none'))) repeat = br;

                var bs = vk.getShuffle ? vk.getShuffle() : null;
                if (bs !== null && (shuffle === null || (shuffle === false && bs === true))) shuffle = bs;

                var bl = vk.getLiked ? vk.getLiked() : null;
                if (bl !== null && (liked === null || (liked === false && bl === true))) liked = bl;
            }

            var timeline = readSiteTimeline(site);
            var payload = {
                type: 'music-controls',
                site: site,
                liked: liked,
                repeat: repeat,
                shuffle: shuffle,
                volume: readSiteVolume(site),
                position: timeline ? timeline.position : null,
                duration: timeline ? timeline.duration : null,
                playing: timeline ? timeline.playing : null,
                canSeek: timeline ? timeline.canSeek : false,
                trackUrl: readTrackUrl(site)
            };
            var json = JSON.stringify(payload);
            if (force || json !== lastJson) {
                lastJson = json;
                if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage)
                    window.chrome.webview.postMessage(json);
            }
            return payload;
        } catch (e) { return null; }
    }

    function describeEl(el) {
        if (!el) return 'null';
        var tag = el.tagName || '?';
        var cls = (typeof el.className === 'string' ? el.className : '').trim().slice(0, 60);
        var lbl = labelOf(el).slice(0, 40);
        var tid = (el.getAttribute('data-testid') || el.getAttribute('data-test-id') || '').slice(0, 40);
        return tag + (tid ? '[testid=' + tid + ']' : '') + (cls ? '.' + cls.replace(/\s+/g, '.') : '') + (lbl ? '(' + lbl + ')' : '');
    }

    function clickEl(el) {
        var target = asClickable(el);
        if (!target || isDisabled(target)) return false;
        try {
            var rect = target.getBoundingClientRect ? target.getBoundingClientRect() : { left: 0, top: 0, width: 0, height: 0 };
            var cx = rect.left + rect.width / 2;
            var cy = rect.top + rect.height / 2;
            var opts = { bubbles: true, cancelable: true, view: window, button: 0, buttons: 1, clientX: cx, clientY: cy };
            if (typeof PointerEvent === 'function')
                target.dispatchEvent(new PointerEvent('pointerdown', Object.assign({ pointerId: 1, isPrimary: true, pointerType: 'mouse' }, opts)));
            target.dispatchEvent(new MouseEvent('mousedown', opts));
            if (typeof PointerEvent === 'function')
                target.dispatchEvent(new PointerEvent('pointerup', Object.assign({ pointerId: 1, isPrimary: true, pointerType: 'mouse' }, opts)));
            target.dispatchEvent(new MouseEvent('mouseup', opts));
        } catch (e) {}
        if (typeof target.click === 'function') target.click();
        else target.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window }));
        return true;
    }

    function clickKind(kind) {
        var site = detectSite();
        var btn = findBtn(kind);
        var acted = false;
        var via = 'none';
        if (btn && !isDisabled(btn)) {
            acted = clickEl(btn);
            via = 'dom:' + describeEl(btn);
        } else if (site === 'vk' && window.__islandVkBridge) {
            var vk = window.__islandVkBridge;
            if (kind === 'repeat' && vk.cycleRepeat) { acted = !!vk.cycleRepeat(); via = 'vkBridge:repeat'; }
            else if (kind === 'shuffle' && vk.toggleShuffle) { acted = !!vk.toggleShuffle(); via = 'vkBridge:shuffle'; }
        }
        var extra = '';
        if (site === 'vk' && window.__islandVkBridge && window.__islandVkBridge.inspect)
            extra = ' | ' + window.__islandVkBridge.inspect();
        window.__islandMusic.lastInfo = 'site=' + site + ', kind=' + kind + ', via=' + via + ', acted=' + acted + extra;
        if (!acted) return false;
        setTimeout(function () { sync(true); }, 120);
        setTimeout(function () { sync(true); }, 450);
        return true;
    }

    var VOLUME_SLIDERS = {
        yandex: [
            '[class*="Volume" i] [role="slider"]',
            '[class*="Volume" i] input[type="range"]',
            '[class*="ChangeVolume" i] [role="slider"]',
            '[class*="ChangeVolume" i] input[type="range"]',
            '[data-test-id*="VOLUME" i] [role="slider"]',
            '[data-test-id*="VOLUME" i] input[type="range"]',
            'input[type="range"][aria-label*="Громк" i]',
            '[role="slider"][aria-label*="Громк" i]'
        ],
        vk: [
            '[class*="AudioPlayer" i] [class*="volume" i] [role="slider"]',
            '[class*="AudioPlayer" i] [class*="volume" i] input[type="range"]',
            '.audio_page_player_volume_slider',
            '.top_audio_player_volume_slider'
        ],
        ytmusic: [
            'ytmusic-player-bar #volume-slider',
            'ytmusic-player-bar tp-yt-paper-slider#volume-slider',
            'ytmusic-player-bar [aria-label*="Volume" i][role="slider"]',
            'ytmusic-player-bar [aria-label*="Громк" i][role="slider"]'
        ],
        youtube: [
            '.ytp-volume-panel',
            '.ytp-volume-slider'
        ],
        spotify: [
            '[data-testid="volume-bar"] input[type="range"]',
            '[data-testid="volume-bar"] [data-testid="progress-bar"]',
            '[data-testid="volume-bar"]'
        ],
        soundcloud: [
            '.volume__sliderWrapper',
            '.volume__sliderBackground',
            '.volume [role="slider"]'
        ],
        deezer: [
            '[data-testid="volume-slider"] input[type="range"]',
            '[data-testid="volume-slider"] [role="slider"]',
            '#page_player [aria-label*="Volume" i]'
        ],
        apple: [
            'input[type="range"][aria-label*="Volume" i]',
            'input[type="range"][aria-label*="Громк" i]',
            '[role="slider"][aria-label*="Volume" i]'
        ]
    };

    function findMediaElement() {
        try {
            var els = document.querySelectorAll('audio, video');
            var fallback = null;
            for (var i = 0; i < els.length; i++) {
                var el = els[i];
                if (!el) continue;
                if (!el.paused && el.readyState > 0) return el;
                if (!fallback && (el.currentSrc || el.src || el.readyState > 0)) fallback = el;
            }
            return fallback;
        } catch (e) {}
        return null;
    }

    function readMediaVolume() {
        var el = findMediaElement();
        if (!el || !isFinite(el.volume)) return null;
        return el.muted ? 0 : Math.max(0, Math.min(1, el.volume));
    }

    function findVolumeSlider(site) {
        var list = VOLUME_SLIDERS[site] || [];
        for (var i = 0; i < list.length; i++) {
            try {
                var els = document.querySelectorAll(list[i]);
                for (var j = 0; j < els.length; j++) {
                    var el = els[j];
                    if (el && (el.offsetParent !== null || el.getClientRects().length > 0)) return el;
                }
            } catch (e) {}
        }
        return null;
    }

    function readSliderNumber(el) {
        if (!el) return null;
        try {
            if (el.tagName === 'INPUT') {
                var max = parseFloat(el.max || '1');
                var min = parseFloat(el.min || '0');
                var val = parseFloat(el.value);
                if (isFinite(val) && isFinite(max) && max > min)
                    return Math.max(0, Math.min(1, (val - min) / (max - min)));
            }
            var now = el.getAttribute('aria-valuenow');
            if (now !== null && now !== '') {
                var v = parseFloat(now);
                var amax = parseFloat(el.getAttribute('aria-valuemax') || (v > 1 ? '100' : '1'));
                var amin = parseFloat(el.getAttribute('aria-valuemin') || '0');
                if (isFinite(v) && isFinite(amax) && amax > amin)
                    return Math.max(0, Math.min(1, (v - amin) / (amax - amin)));
            }
        } catch (e) {}
        return null;
    }

    function readSiteVolume(site) {
        if (site === 'vk' && window.__islandVkBridge && window.__islandVkBridge.getVolume) {
            var vv = window.__islandVkBridge.getVolume();
            if (vv !== null) return Math.round(vv * 1000) / 1000;
        }
        var sv = readSliderNumber(findVolumeSlider(site));
        if (sv !== null) return Math.round(sv * 1000) / 1000;
        var mv = readMediaVolume();
        return mv !== null ? Math.round(mv * 1000) / 1000 : null;
    }

    function setDomSliderVolume(el, v) {
        if (!el) return false;
        try {
            if (el.tagName === 'INPUT') {
                var max = parseFloat(el.max || '1');
                var min = parseFloat(el.min || '0');
                var targetVal = min + (max - min) * v;
                var desc = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value');
                if (desc && desc.set) desc.set.call(el, String(targetVal));
                else el.value = String(targetVal);
                el.dispatchEvent(new Event('input', { bubbles: true }));
                el.dispatchEvent(new Event('change', { bubbles: true }));
                return true;
            }
            var rect = el.getBoundingClientRect ? el.getBoundingClientRect() : null;
            if (rect && rect.width > 0 && rect.height > 0) {
                var vertical = el.getAttribute('aria-orientation') === 'vertical' || rect.height > rect.width * 1.5;
                var cx = vertical ? rect.left + rect.width / 2 : rect.left + Math.max(1, Math.min(rect.width - 1, rect.width * v));
                var cy = vertical ? rect.bottom - Math.max(1, Math.min(rect.height - 1, rect.height * v)) : rect.top + rect.height / 2;
                var opts = { bubbles: true, cancelable: true, view: window, button: 0, buttons: 1, clientX: cx, clientY: cy };
                if (typeof PointerEvent === 'function')
                    el.dispatchEvent(new PointerEvent('pointerdown', Object.assign({ pointerId: 1, isPrimary: true, pointerType: 'mouse' }, opts)));
                el.dispatchEvent(new MouseEvent('mousedown', opts));
                if (typeof PointerEvent === 'function')
                    el.dispatchEvent(new PointerEvent('pointermove', Object.assign({ pointerId: 1, isPrimary: true, pointerType: 'mouse' }, opts)));
                el.dispatchEvent(new MouseEvent('mousemove', opts));
                if (typeof PointerEvent === 'function')
                    el.dispatchEvent(new PointerEvent('pointerup', Object.assign({ pointerId: 1, isPrimary: true, pointerType: 'mouse' }, opts)));
                el.dispatchEvent(new MouseEvent('mouseup', opts));
                el.dispatchEvent(new MouseEvent('click', opts));
                return true;
            }
        } catch (e) {}
        return false;
    }

    function setSiteVolume(v) {
        var val = Math.max(0, Math.min(1, Number(v)));
        if (!isFinite(val)) return false;
        var site = detectSite();
        var acted = false;
        if (site === 'vk' && window.__islandVkBridge && window.__islandVkBridge.setVolume) {
            acted = !!window.__islandVkBridge.setVolume(val);
        }
        var slider = findVolumeSlider(site);
        if (slider && setDomSliderVolume(slider, val)) acted = true;
        try {
            var els = document.querySelectorAll('audio, video');
            for (var i = 0; i < els.length; i++) {
                if (els[i].currentSrc || els[i].src || els[i].readyState > 0) {
                    els[i].volume = val;
                    els[i].muted = val <= 0.001;
                    acted = true;
                }
            }
        } catch (e) {}
        window.__islandMusic.lastInfo = 'site=' + site + ', kind=volume, val=' + val.toFixed(2) + ', acted=' + acted;
        if (acted) setTimeout(function () { sync(true); }, 100);
        return acted;
    }

    var SEEK_SLIDERS = {
        yandex: [
            '[class*="PlayerBar" i] [data-test-id="TIMECODE_SLIDER"]',
            '[class*="PlayerBar" i] [data-test-id*="PROGRESS" i] [role="slider"]',
            '[class*="PlayerBar" i] [class*="Progress" i] [role="slider"]',
            '[class*="PlayerBar" i] [class*="Progress" i] input[type="range"]',
            '[class*="PlayerBar" i] [class*="Slider" i] input[type="range"]'
        ]
    };

    function parseClockText(text) {
        if (!text) return null;
        var m = String(text).trim().match(/^(\d{1,2}):(\d{2})(?::(\d{2}))?$/);
        if (!m) return null;
        if (m[3] !== undefined) return parseInt(m[1], 10) * 3600 + parseInt(m[2], 10) * 60 + parseInt(m[3], 10);
        return parseInt(m[1], 10) * 60 + parseInt(m[2], 10);
    }

    function findSeekSlider(site) {
        var list = SEEK_SLIDERS[site] || [];
        for (var i = 0; i < list.length; i++) {
            try {
                var els = document.querySelectorAll(list[i]);
                for (var j = 0; j < els.length; j++) {
                    var el = els[j];
                    if (!el) continue;
                    var cls = (typeof el.className === 'string' ? el.className : '').toLowerCase();
                    var lbl = labelOf(el);
                    if (cls.indexOf('volume') >= 0 || lbl.indexOf('громк') >= 0 || lbl.indexOf('volume') >= 0) continue;
                    if (el.offsetParent !== null || el.getClientRects().length > 0) return el;
                }
            } catch (e) {}
        }
        return null;
    }

    function readSiteTimeline(site) {
        var el = findMediaElement();
        var slider = findSeekSlider(site);
        var pos = null, dur = null, playing = el ? !el.paused : null;
        if (el && isFinite(el.duration) && el.duration > 0 && el.duration < 86400) {
            dur = el.duration;
            pos = isFinite(el.currentTime) ? el.currentTime : 0;
        }
        if (slider) {
            var maxAttr = parseFloat(slider.max || slider.getAttribute('aria-valuemax') || '0');
            var minAttr = parseFloat(slider.min || slider.getAttribute('aria-valuemin') || '0');
            var nowAttr = parseFloat(slider.tagName === 'INPUT' ? slider.value : (slider.getAttribute('aria-valuenow') || '0'));
            if (dur === null && isFinite(maxAttr) && maxAttr > 1) {
                dur = maxAttr;
                pos = isFinite(nowAttr) ? Math.max(0, Math.min(dur, nowAttr)) : 0;
            }
            if (site === 'yandex' && (dur === null || dur <= 0) && isFinite(maxAttr) && maxAttr > minAttr) {
                try {
                    var bar2 = document.querySelector('[class*="PlayerBar" i]') || document;
                    var times2 = bar2.querySelectorAll('[class*="Timecode" i], [data-test-id*="TIME" i], time');
                    var parsed2 = [];
                    for (var k = 0; k < times2.length; k++) {
                        var sec2 = parseClockText(times2[k].textContent);
                        if (sec2 !== null) parsed2.push(sec2);
                    }
                    if (parsed2.length >= 2 && parsed2[1] > 0) {
                        dur = parsed2[1];
                        pos = isFinite(nowAttr) ? Math.max(0, Math.min(1, (nowAttr - minAttr) / (maxAttr - minAttr))) * dur : parsed2[0];
                    }
                } catch (e) {}
            }
        }
        if (site === 'yandex' && (dur === null || dur <= 0)) {
            try {
                var bar = document.querySelector('[class*="PlayerBar" i]') || document;
                var times = bar.querySelectorAll('[class*="Timecode" i], [data-test-id*="TIME" i], time');
                var parsed = [];
                for (var i = 0; i < times.length; i++) {
                    var sec = parseClockText(times[i].textContent);
                    if (sec !== null) parsed.push(sec);
                }
                if (parsed.length >= 2 && parsed[1] > 0) {
                    pos = parsed[0];
                    dur = parsed[1];
                }
            } catch (e) {}
        }
        if (dur === null || dur <= 0) return null;
        var canSeek = Boolean(slider) || Boolean(el && ((el.seekable && el.seekable.length > 0) || isFinite(el.duration)));
        return {
            position: Math.round(Math.max(0, Math.min(dur, pos || 0)) * 10) / 10,
            duration: Math.round(dur * 10) / 10,
            playing: playing,
            canSeek: canSeek
        };
    }

    function seekSite(seconds) {
        var sec = Number(seconds);
        if (!isFinite(sec) || sec < 0) return false;
        var site = detectSite();
        var timeline = readSiteTimeline(site);
        var dur = timeline ? timeline.duration : 0;
        var targetSec = dur > 0 ? Math.max(0, Math.min(dur, sec)) : sec;
        var acted = false;
        var slider = findSeekSlider(site);
        if (slider && dur > 0) {
            acted = setDomSliderVolume(slider, Math.max(0, Math.min(1, targetSec / dur)));
        }
        var el = findMediaElement();
        if (el && isFinite(el.duration) && el.duration > 0) {
            try {
                el.currentTime = Math.max(0, Math.min(el.duration, targetSec));
                acted = true;
            } catch (e) {}
        }
        window.__islandMusic.lastInfo = 'site=' + site + ', kind=seek, sec=' + targetSec.toFixed(1) + ', acted=' + acted;
        if (acted) setTimeout(function () { sync(true); }, 120);
        return acted;
    }

    window.__islandMusic = {
        lastInfo: '',
        findVkToolbar: findVkToolbarContainer,
        sync: sync,
        toggleLike: function () { return clickKind('like'); },
        cycleRepeat: function () { return clickKind('repeat'); },
        toggleShuffle: function () { return clickKind('shuffle'); },
        getVolume: function () { return readSiteVolume(detectSite()); },
        setVolume: setSiteVolume,
        seek: seekSite,
        playTrack: playTrack
    };

    document.addEventListener('click', function () { setTimeout(sync, 160); }, true);
    setInterval(sync, 900);
    setTimeout(function () { sync(true); }, 900);
    setTimeout(function () { sync(true); }, 2500);
})();
