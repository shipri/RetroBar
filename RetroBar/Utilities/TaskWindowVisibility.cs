using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Data;
using System.Windows.Threading;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;

namespace RetroBar.Utilities
{
    /// <summary>
    /// Keeps "is this window shown in the taskbar?" honest.
    ///
    /// Windows reports it by cloaking windows: everything on another virtual desktop, every
    /// window while Task View (Win+Tab) is open, and every UWP window that is currently not
    /// drawn is cloaked. ManagedShell listens for the cloak/uncloak notifications, but a
    /// desktop switch or Task View can swallow some of them - a window then stays marked as
    /// hidden and its button disappears until RetroBar is restarted ("some apps are not
    /// shown any more after switching desktops").
    ///
    /// So the states are re-read from the windows themselves: immediately after a desktop
    /// switch, and on a slow poll as a safety net for the events that never arrive.
    /// </summary>
    internal static class TaskWindowVisibility
    {
        private const uint EVENT_SYSTEM_DESKTOPSWITCH = 0x0020;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(750);

        private static readonly List<WeakReference> Views = new List<WeakReference>();

        private static DispatcherTimer _timer;
        private static WinEventProc _callback;
        private static IntPtr _hook;
        private static DateTime _lastRefresh = DateTime.MinValue;

        private delegate void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventProc lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        /// <summary>
        /// Starts tracking a task list view. The heavy work is shared by all taskbars.
        /// </summary>
        public static void Register(ICollectionView view)
        {
            if (view == null)
            {
                return;
            }

            PruneViews();
            Views.Add(new WeakReference(view));

            EnsureStarted();
        }

        public static void Unregister(ICollectionView view)
        {
            if (view == null)
            {
                return;
            }

            Views.RemoveAll(reference => !(reference.Target is ICollectionView existing) || ReferenceEquals(existing, view));
        }

        /// <summary>Re-reads the taskbar visibility of every window right now.</summary>
        public static void RefreshNow()
        {
            Refresh(true);
        }

        private static void EnsureStarted()
        {
            if (_timer != null)
            {
                return;
            }

            _timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = PollInterval
            };
            _timer.Tick += (sender, args) => Refresh(false);
            _timer.Start();

            try
            {
                _callback = OnDesktopSwitch;

                // Out-of-context hook: the callback arrives on this (UI) thread, so it can
                // touch the collections directly.
                _hook = SetWinEventHook(EVENT_SYSTEM_DESKTOPSWITCH, EVENT_SYSTEM_DESKTOPSWITCH, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT);
            }
            catch (Exception ex)
            {
                ShellLogger.Debug($"TaskWindowVisibility: unable to watch desktop switches: {ex.Message}");
            }
        }

        private static void OnDesktopSwitch(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            // The windows of the desktop being left are cloaked and the new ones uncloaked;
            // do not trust the cached state for either of them.
            Refresh(true);
        }

        private static void Refresh(bool force)
        {
            if (!force && DateTime.UtcNow - _lastRefresh < PollInterval)
            {
                return;
            }

            _lastRefresh = DateTime.UtcNow;
            PruneViews();

            foreach (WeakReference reference in Views.ToArray())
            {
                if (reference.Target is ICollectionView view)
                {
                    RefreshView(view);
                }
            }
        }

        private static void RefreshView(ICollectionView view)
        {
            if (view.SourceCollection is not IEnumerable windows)
            {
                return;
            }

            foreach (object item in windows)
            {
                if (item is not ApplicationWindow window)
                {
                    continue;
                }

                try
                {
                    // Idempotent: only reports a change when the window really changed state.
                    window.SetShowInTaskbar();
                }
                catch (Exception)
                {
                    // The window died while we were looking at it; the shell hook will drop it.
                }
            }
        }

        private static void PruneViews()
        {
            Views.RemoveAll(reference => !reference.IsAlive);
        }
    }
}
