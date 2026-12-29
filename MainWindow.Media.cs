using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Shapes;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Music: now playing, lyrics, app volume, equalizer and the liquid wave.</summary>
public partial class MainWindow
{
    private readonly MediaService _media = new();
    private readonly AudioService _audio = new();
    private readonly LyricsService _lyrics = new();
    private MediaSnapshot? _lastMedia;
    private Lyrics? _currentLyrics;
    private string _lyricsKey = "";
    private DateTimeOffset _songSince;
    /// <summary>Lyrics follow this clock, not the player's rare and jumpy reports.</summary>
    private readonly PlaybackClock _lyricsClock = new();
    private int _lyricIndex = int.MinValue;
    private bool _eqRunning;
    private bool _volumeUpdating;

    private async Task InitMediaAsync()
    {
        _media.StickyFocus = _settings.KaraokePriority;
        RefreshMusicWaveVisibility();
        _media.Changed += () => Dispatcher.BeginInvoke(UpdateMediaUi);
        ArtRecord.Toggled += () => { ResumeEmbeddedMusicIfNeeded(); _ = _media.TogglePlayPause(); };
        void WireSeekSlider(Views.JellySlider slider, System.Windows.Controls.TextBlock elapsed, System.Windows.Controls.TextBlock remaining)
        {
            slider.Format = v => EffectiveMediaTimeline(_lastMedia) is { Duration.TotalSeconds: > 0 } tl ? FormatTime(TimeSpan.FromSeconds(v * tl.Duration.TotalSeconds)) : "0:00";
            slider.Released += v =>
            {
                if (EffectiveMediaTimeline(_lastMedia) is not { Duration: var dur } || dur <= TimeSpan.Zero) return;
                var to = TimeSpan.FromSeconds(dur.TotalSeconds * v);
                // pictures and tests: the demo song moves, the user's real player is left alone
                if (_demoMedia != null) { _demoMedia = _demoMedia with { Position = to, PositionUpdatedAt = DateTimeOffset.Now }; UpdateMediaUi(); return; }
                _lyricsClock.Seeked(to, System.Diagnostics.Stopwatch.GetTimestamp());
                _ = SeekMediaAsync(to);
            };
            // while the thumb is held, the time on the left is where the song will jump to
            slider.ValueChanged += (_, e) =>
            {
                if (!slider.IsDragging || EffectiveMediaTimeline(_lastMedia) is not { Duration: var dur } || dur <= TimeSpan.Zero) return;
                var at = TimeSpan.FromSeconds(e.NewValue * dur.TotalSeconds);
                elapsed.Text = FormatTime(at);
                remaining.Text = "-" + FormatTime(dur - at);
            };
        }
        WireSeekSlider(SeekSlider, Elapsed, Remaining);
        WireSeekSlider(BarSeekSlider, BarElapsed, BarRemaining);
        VolumeSlider.Released += v => CommitVolume((float)v, forceWeb: true);
        Safely("music player", InitMusicPlayer);
        try { await _media.InitAsync(); } catch { /* media API unavailable */ }
        UpdateMediaUi();
    }

    private BitmapImage? _lastArt;
    private bool _artCoverSynced;
    private DateTime? _pausedSince;
    private static readonly TimeSpan PausedHideAfter = TimeSpan.FromMinutes(2);

    private bool PausedTooLong => _pausedSince is DateTime p && DateTime.Now - p > PausedHideAfter;

    /// <summary>What plays or is paused, even long paused: the music widget is a player and keeps showing it (the island hides it after a while).</summary>
    private MediaSnapshot? _playerMedia;

    private void UpdateMediaUi()
    {
        var m = _demoIdle ? null : _demoMedia ?? _media.Current;
        _playerMedia = m;
        // a forgotten paused tab shouldn't sit on the island forever
        if (m != null && !m.IsPlaying)
        {
            _pausedSince ??= DateTime.Now;
            if (PausedTooLong) m = null;
        }
        else _pausedSince = null;
        bool wasPlaying = _lastMedia?.IsPlaying == true;
        if (wasPlaying && m?.IsPlaying != true)
            _musicStoppedAt = Environment.TickCount64 - _media.AskedAt < 3000 ? 0 : Environment.TickCount64;   // a pause asked here is meant at once
        _lastMedia = m;
        bool playing = m?.IsPlaying == true;
        bool hasTrack = m != null && (m.Title.Length > 0 || m.Artist.Length > 0);

        TrackTitle.Text = HomeTrack.Text = BarTitle.Text = hasTrack ? (m!.Title.Length > 0 ? m.Title : L.T("Без названия")) : L.T("Ничего не играет");
        TrackArtist.Text = HomeArtist.Text = BarArtist.Text = hasTrack ? m!.Artist : L.T("Включите музыку в любом плеере");
        ShowTrackSource(hasTrack ? (_settings.KaraokePriority ? "🔒 " + m!.SourceApp : m!.SourceApp) : "");

        // a cover shown changes once the new one stays (a player's own icon a moment before the song's cover never shows)
        if (_lastArt != null && _artCoverSynced && !ReferenceEquals(m?.Art, _lastArt) && MusicOn) WaitForCover(m?.Art);
        else { _coverWait?.Stop(); ShowCover(m?.Art); }

        ArtRecord.SetPlaying(playing);
        bool effectsOn = playing && !_hidden && !_fullscreenHidden && !_gameFront;
        TintShadow(effectsOn ? _albumColor : null);   // the shadow glows in the cover's colour while it plays
        TrackTitle.Playing = playing;
        MusicBars.SetPlaying(playing);
        PlayPauseButton.Content = HomePlay.Content = BarPlay.Content = playing ? "" : "";
        UpdateEyesVisibility();
        SetEqualizer(effectsOn);
        if (ShouldRenderMusicLoop()) StartRendering(); // liquid wave / reactive beat
        SyncMusicShown();

        var key = hasTrack ? $"{m!.Artist}\n{m.Title}\n{m.FilePath}" : "";
        if (key != _lyricsKey)
        {
            if (_lyricsKey.Length > 0 && key.Length > 0)
            {
                Kick(3.5); // new track
                Character.Cheer();
                PulseGlow(_albumColor ?? Color.FromRgb(0x30, 0xD1, 0x58));
            }
            // only one song after another: at start the player's report from minutes ago is the true place
            _songSince = _lyricsKey.Length > 0 && key.Length > 0 ? DateTimeOffset.Now : default;
            _lyricsKey = key;
            _currentLyrics = null;
            _lyricIndex = int.MinValue;
            ShowLyrics(false, hasTrack ? L.T("Ищу слова…") : L.T("Здесь появятся слова песни"));
            if (_demoMedia != null) { _currentLyrics = DemoLyrics; _lyricsLoaded = key; ShowLyrics(true, ""); }
            else if (hasTrack && _player.Radio && MediaService.IsOwn(m!.AppId)) ShowLyrics(false, L.T("Радио: слов нет"));
            else if (hasTrack) _ = LoadLyricsAsync(m!, key);
            if (_mode == Mode.Expanded && TabMusic.IsChecked == true) RefreshVolume();
            if (hasTrack && EmbeddedMusicControlsActive) _ = SyncEmbeddedMusicControlsSoonAsync();
        }
        else if (hasTrack && _demoMedia == null && _lyricsLoaded == key && _lyricsForSeconds is { } asked
                 && m!.Duration > TimeSpan.Zero && Math.Abs(m.Duration.TotalSeconds - asked) > 2 && _lyricsRetried != key)
        {
            // the player told the song's length only after the words were looked up (the length then was the song
            // before's): the words found for that length may be another version's, timed for another recording
            _lyricsRetried = key;
            Log.Write($"lyrics: looked up for {asked:0} s, the song is {m.Duration.TotalSeconds:0} s: again");
            _ = LoadLyricsAsync(m, key);
        }

        RefreshMusicExtras();
        UpdateProgress();
        UpdateLyricLine();
        InvalidateWidgets("media");
    }

    private string _lastMiniArtRingKey = "";
    private string _lastMiniArtTrackKey = "";

    private (TimeSpan Position, TimeSpan Duration)? EffectiveMediaTimeline(MediaSnapshot? m)
    {
        if (m != null && m.Duration > TimeSpan.Zero) return (m.CurrentPosition, m.Duration);
        if (_demoMedia == null && EmbeddedMusicControlsActive && EffectiveWebTimeline() is { } web) return web;
        return null;
    }

    private async Task SeekMediaAsync(TimeSpan to)
    {
        if (_demoMedia == null && EmbeddedMusicControlsActive)
        {
            await SeekWebMusicAsync(to);
            if (_lastMedia is { Duration.TotalSeconds: > 0 }) await _media.Seek(to);
            return;
        }
        await _media.Seek(to);
    }

    private void UpdateMiniArtRing(double frac, bool hasDuration)
    {
        if (_hidden || _fullscreenHidden || !Island.IsVisible) return;
        bool show = MiniArt.Visibility == Visibility.Visible && hasDuration;
        var vis = show ? Visibility.Visible : Visibility.Collapsed;
        if (MiniArtTrack.Visibility != vis) MiniArtTrack.Visibility = MiniArtRing.Visibility = vis;
        if (!show) { _lastMiniArtRingKey = ""; return; }

        double w = (double.IsNaN(MiniArt.Width) || MiniArt.Width <= 0 ? 22 : MiniArt.Width) + 5;
        double cr = MiniArt.CornerRadius.TopLeft + 2.5;
        int step = Math.Clamp((int)Math.Round(frac * 200), 1, 200);
        string key = $"{w:0.#}:{cr:0.#}:{step}";
        if (key == _lastMiniArtRingKey) return;
        _lastMiniArtRingKey = key;

        MiniArtTrack.Width = MiniArtTrack.Height = MiniArtRing.Width = MiniArtRing.Height = w;
        var trackKey = $"{w:0.#}:{cr:0.#}";
        if (MiniArtTrack.Data == null || trackKey != _lastMiniArtTrackKey)
        {
            _lastMiniArtTrackKey = trackKey;
            MiniArtTrack.Data = RoundedRingGeometry(w, cr, 1.8, 1.0);
        }
        MiniArtRing.Data = RoundedRingGeometry(w, cr, 1.8, step / 200.0);
    }

    private long _musicStoppedAt;
    private bool _musicShown;
    private BitmapImage? _coverWaiting;
    private DispatcherTimer? _coverWait;

    /// <summary>The music has its place on the island: it plays, or it stopped a moment ago (between two songs, see MotionSpec.SongGap).</summary>
    private bool MusicOn => _lastMedia?.IsPlaying == true || _lastMedia != null && Environment.TickCount64 - _musicStoppedAt < MotionSpec.SongGap * 1000;

    /// <summary>From the media and every tick: the music took or left its place — the island splashes and takes its new size.</summary>
    private void SyncMusicShown()
    {
        bool on = MusicOn;
        if (on == _musicShown) return;
        _musicShown = on;
        UpdateEyesVisibility();
        Kick(2.5); // play / pause splashes
        if (_mode == Mode.Compact) MorphTo(TargetSize(Mode.Compact));
    }

    private void WaitForCover(BitmapImage? art)
    {
        if (_coverWait is { IsEnabled: true } && ReferenceEquals(art, _coverWaiting)) return;
        _coverWaiting = art;
        if (_coverWait == null)
        {
            _coverWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(MotionSpec.CoverSettle) };
            _coverWait.Tick += (_, _) =>
            {
                _coverWait.Stop();
                if (ReferenceEquals(_lastMedia?.Art, _coverWaiting)) ShowCover(_coverWaiting);
                _coverWaiting = null;
            };
        }
        _coverWait.Stop();
        _coverWait.Start();
    }

    /// <summary>The cover, wherever it shows: a new one of the same music turns over in the pill (if it's there to see) and fades in on the pages.</summary>
    private void ShowCover(BitmapImage? art)
    {
        bool changed = !ReferenceEquals(art, _lastArt) || !_artCoverSynced;
        _artCoverSynced = true;
        if (art != null)
        {
            bool turn = !ReferenceEquals(art, _lastArt) && _lastArt != null && !Services.Motion.Reduced && !Lite;
            var brush = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            if (turn)
            {
                if (MiniArt.IsVisible && !Services.Motion.Calm) TurnCover(MiniArt, brush);
                else if (MiniArt.IsVisible) CrossfadeCover(MiniArt, brush);   // "Сдержанно": no turning over
                else MiniArt.Background = brush;
                CrossfadeCover(HomeArt, brush);
                CrossfadeCover(BarArt, brush);
            }
            else if (changed || MiniArt.Background is not (ImageBrush or DrawingBrush)) MiniArt.Background = HomeArt.Background = BarArt.Background = brush;
            _coverBrush = brush.ImageSource == _coverBrush?.ImageSource ? _coverBrush : brush;
            HomeArtPlaceholder.Visibility = Visibility.Collapsed;
            MiniArtPlaceholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            MiniArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            HomeArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            BarArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            HomeArtPlaceholder.Visibility = Visibility.Visible;
            MiniArtPlaceholder.Visibility = Visibility.Visible;
            _coverBrush = null;
        }
        ArtRecord.SetCover(art);

        // equaliser, glow and character accents take the cover's colour
        if (changed)
        {
            _lastArt = art;
            _albumColor = _lastArt != null ? DominantColor(_lastArt) : null;
            TintEqBars(_albumColor);
            if (_albumColor is Color ac) { var stroke = new SolidColorBrush(ac); stroke.Freeze(); MiniArtRing.Stroke = stroke; }
            else MiniArtRing.SetResourceReference(Shape.StrokeProperty, "Accent");
        }
    }

    /// <summary>The cover now (null: none), for the bubble that may carry it.</summary>
    private ImageBrush? _coverBrush;

    private void UpdateProgress()
    {
        var timeline = EffectiveMediaTimeline(_lastMedia);
        bool hasDuration = timeline is { Duration.TotalSeconds: > 0 };
        double frac = hasDuration ? Math.Clamp(timeline!.Value.Position.TotalSeconds / timeline.Value.Duration.TotalSeconds, 0, 1) : 0;

        UpdateMiniArtRing(frac, hasDuration);

        if (_mode != Mode.Expanded || TabMusic.IsChecked != true) return;
        if (MusicSiteShown)
        {
            bool showBarSeek = hasDuration && (_musicSite?.Id == "yandex" || EmbeddedMusicControlsActive);
            var wantBarVis = showBarSeek ? Visibility.Visible : Visibility.Collapsed;
            if (BarSeekRow.Visibility != wantBarVis)
            {
                BarSeekRow.Visibility = wantBarVis;
                RemeasureMusic();
            }
            if (showBarSeek && !BarSeekSlider.IsDragging)
            {
                BarSeekSlider.Value = frac;
                BarElapsed.Text = FormatTime(timeline!.Value.Position);
                BarRemaining.Text = "-" + FormatTime(timeline.Value.Duration - timeline.Value.Position);
            }
            return;
        }
        if (!hasDuration)
        {
            if (!SeekSlider.IsDragging) SeekSlider.Value = 0;
            ArtRecord.SetProgress(0);
            Elapsed.Text = "0:00";
            Remaining.Text = "-0:00";
            return;
        }
        var pos = timeline!.Value.Position;
        var dur = timeline.Value.Duration;
        ArtRecord.SetProgress(frac);
        if (SeekSlider.IsDragging) return;   // the thumb is held: the times show where the song will jump to
        SeekSlider.Value = frac;
        Elapsed.Text = FormatTime(pos);
        Remaining.Text = "-" + FormatTime(dur - pos);
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private bool _eqFollowing;
    private SolidColorBrush? _eqInk;

    /// <summary>The bars take the cover's colour, gliding to it from the one they have (none: the accent).</summary>
    private void TintEqBars(Color? cover)
    {
        var bars = EqBars.Children.OfType<Rectangle>().ToList();
        if (cover is not Color c)
        {
            foreach (var bar in bars) bar.SetResourceReference(Shape.FillProperty, "Accent");
            return;
        }
        var from = bars.FirstOrDefault()?.Fill is SolidColorBrush shown ? shown.Color : c;
        _eqInk = new SolidColorBrush(from);
        foreach (var bar in bars) bar.Fill = _eqInk;
        if (Services.Motion.Reduced || from == c) { _eqInk.Color = c; return; }
        _eqInk.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, c, TimeSpan.FromSeconds(MotionSpec.CoverColour))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    }

    /// <summary>
    /// The pill's cover turns over to the new one: the old turns away edge-on, the new one turns in on a spring (a
    /// cover that spins on a record fades instead: it turns already).
    /// </summary>
    private void TurnCover(System.Windows.Controls.Border art, ImageBrush next)
    {
        if (art.RenderTransform == _coverTurn && _coverTurn != null) { CrossfadeCover(art, next); return; }
        var flip = art.RenderTransform as ScaleTransform ?? new ScaleTransform();
        art.RenderTransformOrigin = new Point(0.5, 0.5);
        art.RenderTransform = flip;
        var away = new DoubleAnimation(flip.ScaleX, 0, TimeSpan.FromSeconds(MotionSpec.CoverTurnOut)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
        away.Completed += (_, _) =>
        {
            art.Background = next;
            var ease = new IslandSpringEase { Stiffness = MotionSpec.CoverTurnIn.Stiffness, Damping = MotionSpec.CoverTurnIn.Damping };
            ease.Freeze();
            flip.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, ease.Duration) { EasingFunction = ease });
        };
        flip.BeginAnimation(ScaleTransform.ScaleXProperty, away);
    }

    /// <summary>The new cover fades in over the old one (each filling the square as the cover always does).</summary>
    private static void CrossfadeCover(System.Windows.Controls.Border art, ImageBrush next)
    {
        if (art.Background is not ImageBrush { ImageSource: { } old } || next.ImageSource == null) { art.Background = next; return; }
        static Drawing Fill(ImageSource img)
        {
            double w = Math.Max(1, img.Width), h = Math.Max(1, img.Height), k = Math.Max(1 / w, 1 / h);
            return new ImageDrawing(img, new Rect((1 - w * k) / 2, (1 - h * k) / 2, w * k, h * k));
        }
        var top = new DrawingGroup { Opacity = 0, Children = { Fill(next.ImageSource) } };
        var both = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, 1, 1)), Children = { Fill(old), top } };
        var brush = new DrawingBrush(both) { Stretch = Stretch.UniformToFill };
        art.Background = brush;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(MotionSpec.CoverFade)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        fade.Completed += (_, _) => { if (art.Background == brush) art.Background = next; };
        top.BeginAnimation(DrawingGroup.OpacityProperty, fade);
    }

    /// <summary>The bars follow the sound (<see cref="PushEqBars"/>) or, without it, pulse by their own pattern.</summary>
    private void FollowEq(bool follow)
    {
        if (follow == _eqFollowing) return;
        _eqFollowing = follow;
        bool on = _eqRunning;
        _eqRunning = !on;   // played again from the start: the pattern goes or comes back
        SetEqualizer(on);
    }

    /// <summary>The bars at these levels (0..1, bass first), from the sound itself.</summary>
    private void PushEqBars(float[] levels)
    {
        if (!_eqFollowing || !_eqRunning) return;
        int i = 0;
        foreach (var bar in EqBars.Children.OfType<Rectangle>())
        {
            if (i >= levels.Length) break;
            var scale = (ScaleTransform)bar.RenderTransform;
            double next = 0.22 + 0.78 * levels[i++];
            if (Math.Abs(next - scale.ScaleY) >= 0.008) scale.ScaleY = next;   // less than a pixel's change redraws for nothing
        }
    }

    private void SetEqualizer(bool on)
    {
        if (on == _eqRunning) return;
        _eqRunning = on;
        foreach (var bar in EqBars.Children.OfType<Rectangle>())
        {
            var scale = (ScaleTransform)bar.RenderTransform;
            if (on && _eqFollowing) { scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); continue; }   // the sound moves them
            if (on)
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    Slow(new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(_rng.Next(280, 560)))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase(),
                    }, 30));
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleY = 0.4;
            }
        }
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) { ResumeEmbeddedMusicIfNeeded(); _ = _media.TogglePlayPause(); }
    private void Next_Click(object sender, RoutedEventArgs e) { ResumeEmbeddedMusicIfNeeded(); if (_ownRepeatKey != null) { _ownRepeatKey = null; RefreshMusicExtras(); } if (TryYandexNextTrack()) return; _ = _media.Next(); }
    private void Prev_Click(object sender, RoutedEventArgs e)
    {
        ResumeEmbeddedMusicIfNeeded();
        if (_ownRepeatKey != null) { _ownRepeatKey = null; RefreshMusicExtras(); }
        if (EffectiveMediaTimeline(_lastMedia) is { Position: var pos } && MediaService.ShouldRestartOnPrevious(pos))
        {
            _lyricsClock.Seeked(TimeSpan.Zero, System.Diagnostics.Stopwatch.GetTimestamp());
            _ = SeekMediaAsync(TimeSpan.Zero);
            return;
        }
        if (TryYandexPrevTrack()) return;
        _ = _media.Previous();
    }

    private void HomeMusic_Click(object sender, MouseButtonEventArgs e)
    {
        if (_justDragged || IsInteractive(e.OriginalSource as DependencyObject)) return;
        OpenMusicPlayerView();
    }

    // ------------------------------------------------------------------ volume

    private string NormalizedVolumeMode => _settings.VolumeSliderMode switch
    {
        "app" or "master" or "player" => _settings.VolumeSliderMode,
        _ => "player",
    };

    private (float Volume, string Label) ReadEffectiveVolume(MediaSnapshot? mediaOverride = null)
    {
        var media = mediaOverride ?? _lastMedia;
        var mode = NormalizedVolumeMode;
        var app = media?.AppId ?? "";
        if (mode == "master")
            return (Math.Clamp(_audio.Master >= 0 ? _audio.Master : 0, 0f, 1f), L.T("ПК"));

        if (mode == "player")
        {
            if (_demoMedia == null && EmbeddedMusicControlsActive && _webVolume is float wv)
                return (wv, _musicSite?.Name ?? media?.SourceApp ?? L.T("Сайт"));
            if (_demoMedia == null && _media.GetPlayerVolume() is { Supported: true, Volume: var pv })
                return (pv, media?.SourceApp ?? L.T("Плеер"));
        }

        var (vol, perApp) = _audio.GetVolume(app);
        return (Math.Clamp(vol, 0f, 1f), perApp && media != null ? media.SourceApp : L.T("Общая"));
    }

    private void CommitVolume(float value, bool forceWeb, MediaSnapshot? mediaOverride = null)
    {
        var media = mediaOverride ?? _lastMedia;
        value = Math.Clamp(value, 0f, 1f);
        var mode = NormalizedVolumeMode;
        var app = media?.AppId ?? "";

        if (mode == "master")
        {
            _audio.Master = value;
            VolumeLabel.Text = $"{L.T("ПК")} · {Math.Round(value * 100)}%";
            return;
        }

        if (mode == "player")
        {
            if (_demoMedia == null && EmbeddedMusicControlsActive)
            {
                SetWebMusicVolume(value, forceWeb);
                var name = _musicSite?.Name ?? media?.SourceApp ?? L.T("Сайт");
                VolumeLabel.Text = $"{name} · {Math.Round(value * 100)}%";
                return;
            }
            if (_demoMedia == null && _media.SetPlayerVolume(value))
            {
                VolumeLabel.Text = $"{media?.SourceApp ?? L.T("Плеер")} · {Math.Round(value * 100)}%";
                return;
            }
        }

        _audio.SetVolume(app, value);
        var (_, perApp) = _audio.GetVolume(app);
        VolumeLabel.Text = (perApp && media != null ? media.SourceApp : L.T("Общая")) + $" · {Math.Round(value * 100)}%";
    }

    private void RefreshVolume()
    {
        var (vol, label) = ReadEffectiveVolume();
        _volumeUpdating = true;
        VolumeSlider.Value = vol;
        _volumeUpdating = false;
        VolumeLabel.Text = $"{label} · {Math.Round(vol * 100)}%";
        VolumeLabel.ToolTip = NormalizedVolumeMode switch
        {
            "master" => L.T("Режим: громкость ПК (нажмите, чтобы переключить)"),
            "app" => L.T("Режим: микшер Windows (нажмите, чтобы переключить)"),
            _ => L.T("Режим: слайдер плеера / сайта (нажмите, чтобы переключить)"),
        };
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_volumeUpdating || !IsLoaded) return;
        CommitVolume((float)e.NewValue, forceWeb: false);
    }

    private void VolumeMode_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _settings.VolumeSliderMode = NormalizedVolumeMode switch
        {
            "player" => "app",
            "app" => "master",
            _ => "player",
        };
        _settings.Save();
        SyncVolumeModeChoices();
        RefreshVolume();
    }

    private void SyncVolumeModeChoices()
    {
        foreach (var dp in VolumeModeHost.Children.OfType<System.Windows.Controls.DockPanel>())
            foreach (var wp in dp.Children.OfType<System.Windows.Controls.WrapPanel>())
                foreach (var rb in wp.Children.OfType<System.Windows.Controls.RadioButton>())
                {
                    if (rb.Tag is string id) rb.IsChecked = id == _settings.VolumeSliderMode;
                }
    }

    // ------------------------------------------------------------------ lyrics

    /// <summary>The length the shown words were looked up for, and the song looked up again once already.</summary>
    private double? _lyricsForSeconds;
    private string? _lyricsRetried;

    private async Task LoadLyricsAsync(MediaSnapshot track, string key)
    {
        await Task.Delay(400); // duration often arrives a moment after the title
        if (key != _lyricsKey) return;
        var duration = _lastMedia?.Duration ?? track.Duration;
        var filePath = !string.IsNullOrEmpty(_lastMedia?.FilePath) ? _lastMedia.FilePath : track.FilePath;
        _lyricsForSeconds = duration > TimeSpan.Zero ? duration.TotalSeconds : null;

        var lyrics = await _lyrics.GetAsync(track.Artist, track.Title, duration, _lastMedia?.Album ?? track.Album, filePath);
        if (key != _lyricsKey) return;

        _currentLyrics = lyrics;
        _lyricsLoaded = key;
        _lyricIndex = int.MinValue;
        ShowLyrics(lyrics is { Lines.Count: > 0 }, lyrics?.Instrumental == true ? L.T("Инструментальная композиция") : L.T("Слова для этой песни не найдены"));
        UpdateLyricLine();
    }

    private void ShowLyrics(bool show, string emptyText)
    {
        if (LyricsPanel.ContextMenu == null) LyricsPanel.ContextMenu = LyricsShiftMenu();
        LyricsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        LyricsEmpty.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        LyricsEmptyText.Text = emptyText;
    }

    /// <summary>
    /// A right click on the words: earlier or later by a tenth of a second, or back to none (the same shift the lyrics
    /// widget's editor sets), for a player or a recording whose words run a little off.
    /// </summary>
    private System.Windows.Controls.ContextMenu LyricsShiftMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        System.Windows.Controls.MenuItem Item(Action click) { var i = new System.Windows.Controls.MenuItem(); i.Click += (_, _) => click(); menu.Items.Add(i); return i; }
        var earlier = Item(() => ShiftLyrics(100));   // a positive shift runs the words ahead
        var later = Item(() => ShiftLyrics(-100));
        var reset = Item(() => ShiftLyrics(0));
        menu.Opened += (_, _) =>
        {
            earlier.Header = L.T("Слова раньше на 0,1 с");
            later.Header = L.T("Слова позже на 0,1 с");
            reset.Header = L.T("Без сдвига") + (_settings.LyricsOffsetMs != 0 ? " (" + LyricsOffsetText() + ")" : "");
            reset.IsEnabled = _settings.LyricsOffsetMs != 0;
        };
        return menu;
    }

    /// <summary>The key of the track whose lyrics search has finished (found or not).</summary>
    private string _lyricsLoaded = "";

    /// <summary>Where the lyrics are now: the smooth clock plus the user's sync shift.</summary>
    private TimeSpan LyricsPosition(MediaSnapshot? mediaOverride = null)
    {
        var m = mediaOverride ?? _lastMedia;
        if (m == null) return TimeSpan.Zero;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        int resyncs = _lyricsClock.Resyncs;
        var reported = m.CurrentPosition;
        bool same = _lyricsClock.Key == _lyricsKey;
        // a new song's title comes before its timeline (YouTube Music in Chrome): the place is still the song
        // before's — the words started 72 s in, then jumped back
        if (m.IsPlaying && m.PositionUpdatedAt < _songSince && m.Position > TimeSpan.FromSeconds(2)) reported = same ? _lyricsClock.At(now) : TimeSpan.Zero;
        // paused with no new time sent: the place from when it started playing came back; the clock's own is kept
        else if (!m.IsPlaying && same && DateTimeOffset.Now - m.PositionUpdatedAt > TimeSpan.FromSeconds(2)) reported = _lyricsClock.At(now);
        _lyricsClock.Report(_lyricsKey, reported, m.IsPlaying, now);
        if (_lyricsClock.Resyncs != resyncs && _currentLyrics?.Synced == true)
        {
            // why the words run late after a few songs (2.0.1): what the player said and how far the clock was off
            var off = _lyricsClock.LastCorrection;
            Log.Write("lyrics clock: " + (off is { } o
                ? $"{m.AppId}: corrected by {o.TotalMilliseconds:+0;-0} ms at {m.CurrentPosition.TotalSeconds:0.0} s"
                : $"{m.AppId}: took {m.CurrentPosition.TotalSeconds:0.0} s ({(m.IsPlaying ? "playing" : "paused")}), the report is {(DateTimeOffset.Now - m.PositionUpdatedAt).TotalSeconds:0.0} s old"));
        }
        return _lyricsClock.At(now) + TimeSpan.FromMilliseconds(LyricsShiftMs);
    }

    /// <summary>The user's shift plus the player's own lateness (browsers report the position late).</summary>
    private int LyricsShiftMs => _settings.LyricsOffsetMs + PlaybackClock.SourceLeadMs(_lastMedia?.AppId ?? "");

    /// <summary>Jump to a line of the lyrics (the shift is taken back out, so the line starts as it is shown).</summary>
    private void SeekToLyric(TimeSpan lineTime)
    {
        var to = lineTime - TimeSpan.FromMilliseconds(LyricsShiftMs);
        if (to < TimeSpan.Zero) to = TimeSpan.Zero;
        if (Settings.ReadOnly || _demoMedia != null) { if (_lastMedia != null) _lastMedia = _lastMedia with { Position = to, PositionUpdatedAt = DateTimeOffset.Now }; }
        else _ = SeekMediaAsync(to);
        _lyricsClock.Seeked(to, System.Diagnostics.Stopwatch.GetTimestamp());
        UpdateLyricLine();
        TickMusicLyrics();
    }

    private void UpdateLyricLine()
    {
        if (_hidden || _fullscreenHidden) return;
        var lyrics = _currentLyrics;
        var m = _lastMedia;
        if (lyrics == null || m == null || lyrics.Lines.Count == 0) return;

        var lines = lyrics.Lines;
        var at = LyricsPosition();
        int index;
        if (lyrics.Synced) index = LyricsService.LineAt(lines, at + TimeSpan.FromMilliseconds(200));
        else if (m.Duration > TimeSpan.Zero)
        {
            double frac = at.TotalSeconds / m.Duration.TotalSeconds;
            index = Math.Clamp((int)(frac * lines.Count), 0, lines.Count - 1);
        }
        else
        {
            index = Math.Clamp((int)(at.TotalSeconds / 4), 0, lines.Count - 1);   // no length: a line every 4 s
        }

        // also for plain text: without this the line keeps sliding while the player is paused
        Karaoke.Sync(at, m.IsPlaying);
        if (index == _lyricIndex) return;
        bool forward = index > _lyricIndex && _lyricIndex != int.MinValue;
        _lyricIndex = index;

        // the folded island: the new line springs in, and the island springs to its width at that very moment
        if (index >= 0 && lines[index].Text.Length > 0)
        {
            // no timestamps (LRCLIB/NetEase returned plain text): spread the lines evenly over the
            // track, so the folded island still shows words — approximate, but not empty
            var total = m.Duration > TimeSpan.Zero ? m.Duration : TimeSpan.FromSeconds(lines.Count * 4.0);
            var step = TimeSpan.FromTicks(Math.Max(1, total.Ticks / Math.Max(1, lines.Count)));
            var start = lyrics.Synced ? lines[index].Time : TimeSpan.FromTicks(step.Ticks * index);
            var next = lyrics.Synced
                ? (index + 1 < lines.Count ? lines[index + 1].Time : lines[index].Time + TimeSpan.FromSeconds(4))
                : TimeSpan.FromTicks(step.Ticks * (index + 1));
            Karaoke.SetLine(lines[index].Text, start, next);
            if (Karaoke.IsVisible && _mode == Mode.Compact && !_hidden && !_editMode)
            {
                CompactView.InvalidateMeasure();   // the line's new width counts now, not after the next layout pass
                var wantSize = PillSize(CompactWidth);
                if (!_gameFront && !_gameMode)
                {
                    MorphTo(wantSize);
                    _w.Use(MotionSpec.WidthLively);   // livelier than usual: a little past the size and back
                    Kick(0.7);
                }
                else if (Math.Abs(wantSize.Width - _w.Target) > 4 || Math.Abs(wantSize.Height - _h.Target) > 2)
                {
                    // In heavy games, avoid tiny micro-morphs and liquid wave kicks that churn DWM layered-window uploads
                    MorphTo(wantSize);
                    _w.Stiffness = 340; _w.Damping = 34;
                }
            }
        }

        string Line(int i) => i >= 0 && i < lines.Count ? (lines[i].Text.Length > 0 ? lines[i].Text : "♪") : "";

        LyricPrev.Text = Line(index - 1);
        LyricCur.Text = index < 0 ? "♪" : Line(index);
        LyricNext.Text = Line(index + 1);
        LyricNext2.Text = Line(index + 2);

        if (forward)
        {
            var dur = TimeSpan.FromMilliseconds(260);
            LyricCur.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 1, dur));
            LyricCurShift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }
}
