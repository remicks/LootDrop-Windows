using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace LootDrop.Services;

public sealed record HotkeyChoice(string Text, uint Modifiers, uint VirtualKey)
{
    public override string ToString() => Text;
}

/// <summary>
/// A show/hide shortcut registered with Windows' RegisterHotKey (ported from RustyLlama/RMPCS).
/// It only receives this one key combination; it never hooks or reads other apps' input.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModNoRepeat = 0x4000;
    private const uint WmHotkey = 0x0312;
    private const int Id = 0x4C44; // "LD"

    /// <summary>Fixed choices avoid accidental single-key or system shortcuts. RustyLlama uses Ctrl+Alt+L and RMPCS Ctrl+Alt+O.</summary>
    public static IReadOnlyList<HotkeyChoice> Choices { get; } = new[]
    {
        new HotkeyChoice("None", 0, 0),
        new HotkeyChoice("Ctrl+Alt+D", ModControl | ModAlt, 0x44),
        new HotkeyChoice("Ctrl+Alt+G", ModControl | ModAlt, 0x47),
        new HotkeyChoice("Ctrl+Alt+F", ModControl | ModAlt, 0x46),
        new HotkeyChoice("Ctrl+Shift+F10", ModControl | ModShift, 0x79)
    };

    public static HotkeyChoice Resolve(string? text) =>
        Choices.FirstOrDefault(c => string.Equals(c.Text, text, StringComparison.OrdinalIgnoreCase)) ?? Choices[1];

    private readonly Window _window;
    private readonly IntPtr _hwnd;
    private readonly Action _pressed;
    private readonly Win32Properties.CustomWndProcHookCallback _hook;
    private bool _registered;

    public GlobalHotkey(Window window, Action pressed)
    {
        var handle = window.TryGetPlatformHandle();
        if (!OperatingSystem.IsWindows() || handle?.HandleDescriptor != "HWND" || handle.Handle == IntPtr.Zero)
            throw new PlatformNotSupportedException("Global shortcuts need the Windows desktop build.");
        _window = window; _hwnd = handle.Handle; _pressed = pressed;
        _hook = WindowMessage;
        Win32Properties.AddWndProcHookCallback(window, _hook);
    }

    /// <summary>Registers the choice and returns null, or a message explaining why it could not be used.</summary>
    public string? Set(HotkeyChoice choice)
    {
        Unregister();
        if (choice.VirtualKey == 0) return null;
        if (RegisterHotKey(_hwnd, Id, choice.Modifiers | ModNoRepeat, choice.VirtualKey)) { _registered = true; return null; }
        return choice.Text + " is already used by another app. Choose a different shortcut.";
    }

    private IntPtr WindowMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam == (IntPtr)Id) { handled = true; _pressed(); }
        return IntPtr.Zero;
    }

    private void Unregister()
    {
        if (_registered) UnregisterHotKey(_hwnd, Id);
        _registered = false;
    }

    public void Dispose()
    {
        Unregister();
        Win32Properties.RemoveWndProcHookCallback(_window, _hook);
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

/// <summary>Asks Windows whether this is a good moment for a notification.</summary>
public static class QuietTime
{
    // QUERY_USER_NOTIFICATION_STATE: 1 not present (locked/screensaver), 2 busy (full-screen app),
    // 3 Direct3D full-screen game, 4 presentation mode, 5 accepts notifications, 6 quiet time, 7 Windows Store app.
    public static bool ShouldNotify(int state) => state is 5;

    public static bool IsGoodMoment()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try { return SHQueryUserNotificationState(out var state) != 0 || ShouldNotify(state); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return true; }
    }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
