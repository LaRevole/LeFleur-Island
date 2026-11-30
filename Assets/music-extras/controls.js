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
                '[class*="AudioPlayerBlock"] button[aria-label*="Добавить" i]',
                '[class*="AudioPlayerBlock"] button[aria-label*="Удалить" i]',
                '.audio_page_player_add',
                '.top_audio_player_btn_add'
            ],
            repeat: [
                '[data-testid="audio-player-repeat-button"]',
                '.audio_page_player_btn_repeat',
                'button[aria-label*="Повтор" i]'
            ],
            shuffle: [
                '[data-testid="audio-player-shuffle-button"]',
                '.audio_page_player_btn_shuffle',
                'button[aria-label*="Перемеш" i]',
                'button[aria-label*="Случайн" i]'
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

    function isDislikeElement(el) {
        var tid = (el.getAttribute('data-test-id') || el.getAttribute('data-testid') || '').toLowerCase();
        var cls = (el.className || '').toString().toLowerCase();
        var lbl = ((el.getAttribute('aria-label') || '') + ' ' + (el.getAttribute('title') || '')).toLowerCase();
        return tid.indexOf('dislike') >= 0 || cls.indexOf('dislike') >= 0 ||
            lbl.indexOf('dislike') >= 0 || lbl.indexOf('не нравится') >= 0 || lbl.indexOf('дизлайк') >= 0;
    }

    function findButtonBySvgHint(site, kind) {
        if (site !== 'yandex' || (kind !== 'shuffle' && kind !== 'repeat')) return null;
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

    function findBtn(kind) {
        var site = detectSite();
        var list = (SELECTORS[site] && SELECTORS[site][kind]) || [];
        var fallback = null;
        for (var i = 0; i < list.length; i++) {
            var els;
            try { els = document.querySelectorAll(list[i]); } catch (e) { continue; }
            for (var j = 0; j < els.length; j++) {
                var el = els[j];
                if (!el) continue;
                if (kind === 'like' && isDislikeElement(el)) continue;
                var visible = el.offsetParent !== null || el.getClientRects().length > 0;
                if (visible && !isDisabled(el)) return el;
                if (!fallback) fallback = el;
            }
        }
        return fallback || findButtonBySvgHint(site, kind);
    }

    function hasFilledLikeVisual(el) {
        try {
            var nodes = el.querySelectorAll('svg, use, span');
            for (var i = 0; i < nodes.length; i++) {
                var n = nodes[i];
                var cls = (typeof n.className === 'string' ? n.className : (n.className && n.className.baseVal) || '').toLowerCase();
                if (cls.indexOf('liked') >= 0 && cls.indexOf('unliked') < 0) return true;
                var href = (n.getAttribute('xlink:href') || n.getAttribute('href') || '').toLowerCase();
                if (href.indexOf('liked') >= 0 || href.indexOf('heart_filled') >= 0 || href.indexOf('like_filled') >= 0) return true;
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
        var lbl = ((el.getAttribute('aria-label') || '') + ' ' + (el.getAttribute('title') || '')).toLowerCase();
        if (el.getAttribute('data-active') === 'true' || el.getAttribute('data-liked') === 'true') return true;
        if (cls.indexOf('active') >= 0 || cls.indexOf('selected') >= 0 ||
            (cls.indexOf('liked') >= 0 && cls.indexOf('unliked') < 0) ||
            cls.indexOf('_on') >= 0 || cls.indexOf('m-shuffling') >= 0 || cls.indexOf('m-all') >= 0 || cls.indexOf('m-one') >= 0 ||
            cls.indexOf('audio_page_player_btn_enabled') >= 0 || cls.indexOf('d-like_on') >= 0) return true;
        if (lbl.indexOf('убрать') >= 0 || lbl.indexOf('удалить') >= 0 || lbl.indexOf('снять') >= 0 ||
            lbl.indexOf('remove') >= 0 || lbl.indexOf('отключить') >= 0 || lbl.indexOf('disable') >= 0 ||
            lbl.indexOf('выключить') >= 0 || lbl.indexOf('unfavorite') >= 0 || lbl.indexOf('unlike') >= 0) return true;
        if (kind === 'like' && hasFilledLikeVisual(el)) return true;
        return false;
    }

    function readRepeat(el) {
        if (!el || isDisabled(el)) return null;
        var cls = (el.className || '').toString().toLowerCase();
        var tid = (el.getAttribute('data-test-id') || el.getAttribute('data-testid') || '').toLowerCase();
        var lbl = ((el.getAttribute('aria-label') || '') + ' ' + (el.getAttribute('title') || '')).toLowerCase();
        var checked = el.getAttribute('aria-checked');
        var pressed = el.getAttribute('aria-pressed');
        var useEl = el.querySelector('use');
        var href = useEl ? (useEl.getAttribute('xlink:href') || useEl.getAttribute('href') || '').toLowerCase() : '';
        if (tid === 'repeat_button_one' || checked === 'mixed' || cls.indexOf('m-one') >= 0 ||
            cls.indexOf('_one') >= 0 || cls.indexOf('--one') >= 0 || cls.indexOf('repeat-one') >= 0 ||
            cls.indexOf('repeatone') >= 0 || href.indexOf('repeat_one') >= 0 || href.indexOf('repeatone') >= 0) return 'track';
        if (cls.indexOf('active') >= 0 && (lbl.indexOf('один') >= 0 || lbl.indexOf('трек') >= 0 || lbl.indexOf('one') >= 0 || lbl.indexOf(' 1') >= 0)) return 'track';
        if ((pressed === 'true' || el.getAttribute('data-repeat') === 'one') &&
            (lbl.indexOf('один') >= 0 || lbl.indexOf('трек') >= 0 || lbl.indexOf('one') >= 0)) return 'track';
        var on = readActive(el, 'repeat');
        return on ? 'list' : 'none';
    }

    var lastJson = '';
    function sync(force) {
        try {
            var likeBtn = findBtn('like');
            var repeatBtn = findBtn('repeat');
            var shuffleBtn = findBtn('shuffle');
            var payload = {
                type: 'music-controls',
                site: detectSite(),
                liked: readActive(likeBtn, 'like'),
                repeat: readRepeat(repeatBtn),
                shuffle: readActive(shuffleBtn, 'shuffle')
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

    function clickKind(kind) {
        var btn = findBtn(kind);
        if (!btn || isDisabled(btn)) return false;
        btn.click();
        setTimeout(function () { sync(true); }, 120);
        setTimeout(function () { sync(true); }, 450);
        return true;
    }

    window.__islandMusic = {
        sync: sync,
        toggleLike: function () { return clickKind('like'); },
        cycleRepeat: function () { return clickKind('repeat'); },
        toggleShuffle: function () { return clickKind('shuffle'); }
    };

    document.addEventListener('click', function () { setTimeout(sync, 160); }, true);
    setInterval(sync, 1800);
    setTimeout(function () { sync(true); }, 900);
    setTimeout(function () { sync(true); }, 2500);
})();
