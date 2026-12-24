using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Tracks rapid Esc taps as an emergency unlock gesture while the keyboard is locked.
/// </summary>
public sealed class EscapeTapUnlockTracker(int requiredTaps = 5, TimeSpan? window = null)
{
    private readonly int _requiredTaps = Math.Max(2, requiredTaps);
    private readonly TimeSpan _window = window ?? TimeSpan.FromSeconds(2.5);
    private readonly Queue<DateTimeOffset> _taps = new();

    public int TapCount => _taps.Count;

    public bool RecordTap(DateTimeOffset nowUtc)
    {
        while (_taps.Count > 0 && nowUtc - _taps.Peek() > _window)
            _taps.Dequeue();
        _taps.Enqueue(nowUtc);
        if (_taps.Count < _requiredTaps) return false;
        _taps.Clear();
        return true;
    }

    public void Reset() => _taps.Clear();
}

/// <summary>
/// Safe "Cat / Cleaning Mode" keyboard lock using a low-level <c>WH_KEYBOARD_LL</c> hook.
/// Blocks all keyboard input while keeping the mouse free to click the floating unlock overlay;
/// also unlocks on 5 rapid Esc taps or <see cref="Dispose"/>.
/// </summary>
public sealed class KeyboardLockService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_ESCAPE = 0x1B;
    private const uint LLKHF_INJECTED = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private readonly EscapeTapUnlockTracker _escTracker = new(5, TimeSpan.FromSeconds(2.5));
    private readonly Native.HookProc _proc;
    private IntPtr _hook;
    private bool _locked;
    private bool _disposed;
    private int _blockedCount;

    public event Action<bool>? Changed;
    public event Action? UnlockRequested;

    public bool IsLocked => _locked;
    public int BlockedKeyCount => Volatile.Read(ref _blockedCount);

    public KeyboardLockService()
    {
        _proc = HookCallback;
    }

    public bool Lock()
    {
        if (_disposed || _locked) return _locked;
        _escTracker.Reset();
        Volatile.Write(ref _blockedCount, 0);
        _hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            Log.Write("keyboard lock: failed to install WH_KEYBOARD_LL");
            return false;
        }
        _locked = true;
        Log.Write("keyboard lock: enabled");
        Changed?.Invoke(true);
        return true;
    }

    public void Unlock()
    {
        if (!_locked) return;
        _locked = false;
        _escTracker.Reset();
        var h = _hook;
        _hook = IntPtr.Zero;
        if (h != IntPtr.Zero)
            Native.UnhookWindowsHookEx(h);
        Log.Write($"keyboard lock: disabled (blocked {_blockedCount} events)");
        Changed?.Invoke(false);
    }

    public void Toggle()
    {
        if (_locked) Unlock();
        else Lock();
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _locked)
        {
            int msg = wParam.ToInt32();
            if (msg is WM_KEYDOWN or WM_KEYUP or WM_SYSKEYDOWN or WM_SYSKEYUP)
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if ((info.flags & LLKHF_INJECTED) != 0)
                    return Native.CallNextHookEx(_hook, code, wParam, lParam);

                bool isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
                if (isDown)
                {
                    if (info.vkCode == VK_ESCAPE && _escTracker.RecordTap(DateTimeOffset.UtcNow))
                    {
                        UnlockRequested?.Invoke();
                        return new IntPtr(1);
                    }
                    Interlocked.Increment(ref _blockedCount);
                }
                return new IntPtr(1);
            }
        }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unlock();
    }
}
