// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Win32.Input;
using Serilog;

namespace Prisentrr;

public sealed class GlobalHotkeyManager : IDisposable
{
    [Flags]
    public enum Modifiers : uint
    {
        None = 0x0000,
        Alt = 0x0001,
        Control = 0x0002,
        Shift = 0x0004,
        Windows = 0x0008,
        NoRepeat = 0x4000
    }

    private readonly Window _window;
    private readonly IntPtr _hWnd;
    private readonly HashSet<int> _registeredIds = [];
    private readonly Win32Properties.CustomWndProcHookCallback _hookCallback;

    public GlobalHotkeyManager(Window window)
    {
        _window = window;
        _hWnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

        if (_hWnd == IntPtr.Zero)
        {
            Log.Warning("GlobalHotkeyManager initialized before the window handle was created.");
        }

        // Wire up the Win32 message hook callback
        _hookCallback = WndProcHook;
        Win32Properties.AddWndProcHookCallback(_window, _hookCallback);
    }

    public void Dispose()
    {
        Log.Information("Disposing GlobalHotkeyManager and unregistering hotkeys.");
        
        // Remove message hook
        Win32Properties.RemoveWndProcHookCallback(_window, _hookCallback);

        // Unregister all active hotkeys
        foreach (var id in _registeredIds)
        {
            UnregisterHotKey(_hWnd, id);
        }
        _registeredIds.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public event Action<int>? HotkeyPressed;

    public bool Register(int id, Modifiers modifiers, Key key)
    {
        if (_hWnd == IntPtr.Zero)
        {
            Log.Error("Cannot register hotkey ID {Id}; Window handle is invalid.", id);
            return false;
        }

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        var success = RegisterHotKey(_hWnd, id, (uint)modifiers | (uint)Modifiers.NoRepeat, virtualKey);

        if (success)
        {
            _registeredIds.Add(id);
            Log.Information("Successfully registered global hotkey ID {Id} (Key: {Key}, Modifiers: {Modifiers})", id, key, modifiers);
        }
        else
        {
            var errorCode = Marshal.GetLastWin32Error();
            Log.Warning("Failed to register global hotkey ID {Id} (Key: {Key}). Win32 Error Code: {Error}", id, key, errorCode);
        }

        return success;
    }

    public void Unregister(int id)
    {
        if (!_registeredIds.Contains(id)) return;
        UnregisterHotKey(_hWnd, id);
        _registeredIds.Remove(id);
        Log.Information("Unregistered global hotkey ID {Id}", id);
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_HOTKEY message code
        if (msg != 0x0312) return IntPtr.Zero;
        var id = wParam.ToInt32();
        if (!_registeredIds.Contains(id)) return IntPtr.Zero;
        Log.Debug("Global hotkey pressed with ID {Id}", id);
        HotkeyPressed?.Invoke(id);
                
        handled = true; 
        return IntPtr.Zero;

    }
}