using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DynamicIsland;

/// <summary>Chat tab: Claude / Gemini / DeepSeek in an embedded browser (sign in once, no API keys).</summary>
public partial class MainWindow
{
    private WebView2CompositionControl? _chat;
    private DateTime _chatTypedAt, _chatSentAt;

    /// <summary>What the chat buddy is doing: typing along, thinking after you send, or just sitting.</summary>
    private Views.CharacterMood ChatBuddyMood()
    {
        var now = DateTime.Now;
        if (now - _chatTypedAt < TimeSpan.FromMilliseconds(700)) return Views.CharacterMood.Typing;
        if (now - _chatSentAt < TimeSpan.FromSeconds(6)) return Views.CharacterMood.Think;
        return Views.CharacterMood.Idle;
    }
    private bool _chatStarting;
    private bool _chatHostHooked;
    private string _chatLastUrl = "";
    private DateTime _chatSeenAt = DateTime.Now;
    private readonly System.Windows.Threading.DispatcherTimer _chatIdleTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Services.WebViewHelper.CrashTracker _chatCrashes = new();
    internal static readonly TimeSpan ChatSuspendAfter = TimeSpan.FromSeconds(90);
    internal static readonly TimeSpan ChatIdle = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The embedded browser takes several hundred MB. Hidden away from the chat it is trimmed/suspended
    /// after 20 s, and closed after 90 s (the login stays: cookies are on disk).
    /// </summary>
    private void ReleaseIdleChat()
    {
        if (_chat == null || _chatStarting) return;
        if (_mode == Mode.Expanded && TabChat.IsChecked == true) { _chatSeenAt = DateTime.Now; return; }
        var idle = DateTime.Now - _chatSeenAt;
        var core = Services.WebViewHelper.TryCore(_chat);
        if (core != null && idle >= ChatSuspendAfter && idle < ChatIdle)
        {
            _ = Services.WebViewHelper.TrySuspendIfIdleAsync(core);
            Services.WebViewHelper.TrimProcesses(core);
            return;
        }
        if (core != null && idle < ChatIdle) return;
        DisposeChatControl();
    }

    private void DisposeChatControl()
    {
        var chat = _chat;
        _chat = null;
        if (chat != null)
        {
            try
            {
                ChatHost.Children.Remove(chat);
                chat.Dispose();
            }
            catch (Exception ex) { Services.Log.Write("chat: dispose: " + ex.GetType().Name + ": " + ex.Message); }
            Services.Native.TrimWorkingSet(collectGc: true);
        }
        ChatPlaceholder.Visibility = Visibility.Visible;
        _chatIdleTimer.Stop();
    }

    public sealed record ChatProvider(string Id, string Name, string Hint, string Url);

    /// <summary>The AI chats the island can show (their own websites, with your own account).</summary>
    private static readonly ChatProvider[] ChatProviders =
    [
        new("chatgpt", "ChatGPT", "OpenAI", "https://chatgpt.com/"),
        new("claude", "Claude", "Anthropic", "https://claude.ai/new"),
        new("gemini", "Gemini", "Google", "https://gemini.google.com/app"),
        new("deepseek", "DeepSeek", "DeepSeek", "https://chat.deepseek.com/"),
        new("grok", "Grok", "xAI", "https://grok.com/"),
        new("perplexity", "Perplexity", "Perplexity AI", "https://www.perplexity.ai/"),
        new("copilot", "Copilot", "Microsoft", "https://copilot.microsoft.com/"),
        new("mistral", "Le Chat", "Mistral AI", "https://chat.mistral.ai/chat"),
        new("qwen", "Qwen", "Alibaba", "https://chat.qwen.ai/"),
    ];

    private static readonly string[] GeminiVoices = ["Kore", "Puck", "Charon", "Fenrir", "Aoede"];

    private static ChatProvider ProviderOf(string id) => ChatProviders.FirstOrDefault(p => p.Id == id) ?? ChatProviders[2];
    private static string ChatUrl(string provider) => ProviderOf(provider).Url;

    // sign-in pages that must stay inside the chat instead of opening the normal browser
    private static readonly string[] ChatHosts =
    [
        "claude.ai", "anthropic.com", "accounts.google.com", "gemini.google.com", "deepseek.com", "appleid.apple.com",
        "chatgpt.com", "openai.com", "grok.com", "x.ai", "perplexity.ai", "copilot.microsoft.com",
        "login.live.com", "login.microsoftonline.com", "account.live.com", "mistral.ai", "qwen.ai",
    ];

    private string SelectedProvider => (ChatProviderBox.SelectedItem as ChatProvider)?.Id ?? _settings.ChatProvider;

    private void FillChatProviders()
    {
        if (ChatProviderBox.Items.Count > 0) return;
        _chatProvidersLoading = true;
        foreach (var p in ChatProviders) ChatProviderBox.Items.Add(p);
        ChatProviderBox.SelectedItem = ProviderOf(_settings.ChatProvider);
        _chatProvidersLoading = false;

        if (!GeminiVoices.Contains(_settings.GeminiVoice)) _settings.GeminiVoice = GeminiVoices[0];
        VoiceNameButton.Content = _settings.GeminiVoice + "  \u25BE";
    }
    private bool _chatProvidersLoading;

    /// <summary>The voices, in a menu of its own (a separate pop-up: nothing in the chat header can cut it off).</summary>
    private void VoiceName_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu
        {
            PlacementTarget = VoiceNameButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        foreach (var voice in GeminiVoices)
        {
            var item = new System.Windows.Controls.MenuItem { Header = voice, IsCheckable = true, IsChecked = voice == _settings.GeminiVoice };
            item.Click += (_, _) =>
            {
                _settings.GeminiVoice = voice;
                _settings.Save();
                VoiceNameButton.Content = voice + "  \u25BE";
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private Task EnsureChatAsync() => EnsureChatAsync(null);

    private async Task EnsureChatAsync(string? overrideUrl)
    {
        _chatSeenAt = DateTime.Now;
        if (_chat != null || _chatStarting) return;
        _chatStarting = true;
        if (!_chatIdleTimer.IsEnabled)
        {
            _chatIdleTimer.Tick -= ChatIdleTick;
            _chatIdleTimer.Tick += ChatIdleTick;
            _chatIdleTimer.Start();
        }

        FillChatProviders();
        ApplyChatSize();

        try
        {
            var env = await Services.WebViewHelper.GetEnvironmentAsync();

            // composition control renders inside our transparent window (the classic one can't)
            _chat = new WebView2CompositionControl { Visibility = Visibility.Hidden };
            ChatHost.Children.Add(_chat);
            if (!_chatHostHooked)
            {
                _chatHostHooked = true;
                ChatHost.SizeChanged += (_, _) =>
                    ChatHost.Clip = new RectangleGeometry(new Rect(0, 0, ChatHost.ActualWidth, ChatHost.ActualHeight), 19, 19);
            }

            await _chat.EnsureCoreWebView2Async(env);
            var core = _chat.CoreWebView2;
            Services.WebViewHelper.ApplyLeanSettings(core.Settings);
            await Services.WebViewHelper.InstallVisibleScrollbarsAsync(core);
            // tell the island when you type (only that a key was pressed - never what)
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "addEventListener('keydown',e=>{try{chrome.webview.postMessage(e.key==='Enter'&&!e.shiftKey?'enter':'key')}catch(_){}},true);");
            core.WebMessageReceived += (_, e) =>
            {
                string? m = null;
                try { m = e.TryGetWebMessageAsString(); } catch { /* not a text message */ }
                if (!Services.SafeShell.IsOnHost(e.Source, ChatHosts)) return;   // only from the chat sites
                if (m == "enter") _chatSentAt = DateTime.Now;
                else if (m == "key") _chatTypedAt = DateTime.Now;
            };
            // a page in the chat can't drop a program, script or shortcut onto the PC
            core.DownloadStarting += (_, e) =>
            {
                var name = System.IO.Path.GetFileName(e.ResultFilePath ?? "").ToLowerInvariant();
                string[] risky = [".exe", ".msi", ".msix", ".appx", ".bat", ".cmd", ".com", ".scr", ".pif", ".ps1", ".psm1", ".vbs", ".vbe",
                                  ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".reg", ".jar", ".dll", ".cpl", ".msc", ".iso", ".img", ".vhd", ".vhdx"];
                if (risky.Any(x => name.EndsWith(x)))
                {
                    e.Cancel = true;
                    Dispatcher.BeginInvoke(() => ShowToast("\uE72E", L.T("Загрузка заблокирована"), L.F("Чат пытался скачать «{0}» — программы из чата не скачиваются", name)));
                }
            };
            // never let a page start a program through a custom protocol (ms-..., file:, etc.)
            core.NavigationStarting += (_, e) =>
            {
                var u = e.Uri ?? "";
                if (!(u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                      || u.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || u.StartsWith("data:", StringComparison.OrdinalIgnoreCase)))
                    e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) =>
            {
                var uri = e.Uri ?? "";
                if (Services.SafeShell.IsOnHost(uri, ChatHosts)) return; // sign-in popup stays inside
                e.Handled = true;
                Services.SafeShell.OpenUrl(uri);                          // other links: the normal browser, web pages only
            };
            core.NavigationCompleted += async (_, _) =>
            {
                if (Environment.GetCommandLineArgs().Contains("--cookie-debug"))
                {
                    try
                    {
                        var cookies = await core.CookieManager.GetCookiesAsync(core.Source);
                        Services.Log.Write($"cookies for {new Uri(core.Source).Host}: " + string.Join(", ",
                            cookies.Select(c => $"{c.Name}[{(c.IsSession ? "session" : c.Expires.ToString("MM-dd"))}]")));
                    }
                    catch (Exception ex) { Services.Log.Write("cookie debug: " + ex.Message); }
                }
                ChatPlaceholder.Visibility = Visibility.Collapsed;
                var src = core.Source;
                if (!string.IsNullOrWhiteSpace(src) && src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    _chatLastUrl = src;
                if (_chat != null && _chat.Visibility != Visibility.Visible)
                {
                    _chat.Visibility = Visibility.Visible;
                    Reveal(_chat, 0.97, 0);
                }
                Services.WebViewHelper.SetActive(core, _mode == Mode.Expanded && TabChat.IsChecked == true);
            };
            core.ProcessFailed += (_, e) =>
            {
                Services.Log.Write("chat: web crash: " + e.ProcessFailedKind);
                if (!Services.WebViewHelper.IsRecoverableCrash(e.ProcessFailedKind)) return;
                var recoverUrl = !string.IsNullOrEmpty(_chatLastUrl) ? _chatLastUrl : ChatUrl(_settings.ChatProvider);
                Dispatcher.BeginInvoke(async () =>
                {
                    if (_chat == null) return;
                    DisposeChatControl();
                    if (!_chatCrashes.TryAllowRecovery(DateTime.Now))
                    {
                        ChatPlaceholder.Text = L.T("Чат остановился после сбоя. Откройте вкладку снова.");
                        return;
                    }
                    await Task.Delay(400);
                    if (_shutDown || _chat != null || _chatStarting) return;
                    await EnsureChatAsync(recoverUrl);
                });
            };
            var startUrl = !string.IsNullOrEmpty(overrideUrl) ? overrideUrl : ChatUrl(_settings.ChatProvider);
            _chatLastUrl = startUrl;
            core.Navigate(startUrl);
        }
        catch (Exception ex)
        {
            _chat = null;
            ChatPlaceholder.Text = L.T("Не удалось открыть чат: ") + ex.Message;
        }
        finally { _chatStarting = false; }
    }

    private void ChatIdleTick(object? sender, EventArgs e) => ReleaseIdleChat();

    /// <summary>
    /// Large chat: sign-up pages with a captcha (Qwen, Grok…) don't fit the normal size and their
    /// bottom is cut off by the island's edge.
    /// </summary>
    private void ApplyChatSize()
    {
        bool big = _settings.ChatLarge;
        ChatPage.Width = big ? 860 : 640;
        ChatFrame.Height = big ? 660 : 470;
        ChatSizeButton.Content = big ? "\uE73F" : "\uE740";
        ChatSizeButton.ToolTip = big ? L.T("Обычный размер") : L.T("Больше места (для входа и капчи)");
    }

    private void ChatSize_Click(object sender, RoutedEventArgs e)
    {
        _settings.ChatLarge = !_settings.ChatLarge;
        _settings.Save();
        ApplyChatSize();
        Remeasure();
    }

    private void ChatProvider_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _chatProvidersLoading) return;
        var provider = SelectedProvider;
        if (provider == _settings.ChatProvider && _chat?.CoreWebView2?.Source.Contains(new Uri(ChatUrl(provider)).Host) == true) return;
        _settings.ChatProvider = provider;
        _settings.Save();
        Kick(2);
        _chat?.CoreWebView2?.Navigate(ChatUrl(provider));
    }

    /// <summary>
    /// Close the embedded browser properly so it writes its cookies to disk.
    /// Without this a Windows shutdown kills it mid-flight and recent logins are lost.
    /// </summary>
    private void ShutdownChat()
    {
        var chat = _chat;
        _chat = null;
        if (chat == null) return;
        try
        {
            int? browserPid = null;
            if (Services.WebViewHelper.TryCore(chat) is { } c) browserPid = (int)c.BrowserProcessId;
            ChatHost.Children.Remove(chat);
            chat.Dispose();
            // Wait only if Music WebView2 isn't still holding the shared browser process open.
            if (_musicWeb == null) Services.WebViewHelper.WaitForExit(browserPid);
        }
        catch { /* the browser process has already exited */ }
    }

    private void ChatReload_Click(object sender, RoutedEventArgs e) => _chat?.CoreWebView2?.Reload();

    private void ChatOpenExternal_Click(object sender, RoutedEventArgs e)
    {
        var url = _chat?.CoreWebView2?.Source ?? ChatUrl(_settings.ChatProvider);
        Services.SafeShell.OpenUrl(url);
    }
}
