using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace RetroBar
{
    /// <summary>
    /// Interaction logic for Taskbar.xaml
    /// </summary>
    public partial class Taskbar : AppBarWindow
    {
        private DispatcherTimer _maximizedWindowTimer;

        public static readonly DependencyProperty HasMaximizedWindowProperty =
            DependencyProperty.Register("HasMaximizedWindow", typeof(bool), typeof(Taskbar),
                new PropertyMetadata(false));

        public bool HasMaximizedWindow
        {
            get => (bool)GetValue(HasMaximizedWindowProperty);
            private set => SetValue(HasMaximizedWindowProperty, value);
        }
        public bool IsLocked => Settings.Instance.LockTaskbar;
        public bool IsScaled => DpiScale > 1 || Settings.Instance.TaskbarScale > 1;

        private double _unlockedMargin;
        public double DesiredRowHeight { get; private set; }

        public int Rows
        {
            get => Settings.Instance.RowCount;
            set => Settings.Instance.RowCount = value;
        }

        private bool _startMenuOpen;
        private LowLevelMouseHook _mouseDragHook;
        private Point? _mouseDragStart = null;
        private bool _mouseDragResize = false;
        private readonly DictionaryManager _dictionaryManager;
        private readonly ShellManager _shellManager;
        private readonly StartMenuMonitor _startMenuMonitor;
        private readonly Updater _updater;
        private bool _fullScreenSuppressed;
        private int _openMenus;
        private readonly HashSet<object> _openMenuObjects = new HashSet<object>();
        private DispatcherTimer _autoHideWatchdog;
        private LowLevelMouseHook _autoHideMouseHook;
        private bool _isAutoHidden;
        private bool _lastDesiredHidden;
        private DateTime _autoHideAnimatingUntil = DateTime.MinValue;
        private DateTime _autoHideLastShowRequestAt = DateTime.MinValue;
        private DateTime _autoHideLastHideRequestAt = DateTime.MinValue;

        // How long after an animation we wait before believing it finished, plus the minimum
        // pause between two corrections of the same kind. Showing gets a much shorter one:
        // waiting to come up is what feels broken, waiting to go away is expected.
        private static readonly TimeSpan AutoHideSettle = TimeSpan.FromMilliseconds(40);
        private static readonly TimeSpan AutoHideShowMinInterval = TimeSpan.FromMilliseconds(80);
        private static readonly TimeSpan AutoHideHideMinInterval = TimeSpan.FromMilliseconds(600);
        
        public WindowManager windowManager;
        public HotkeyManager hotkeyManager;

        public Taskbar(WindowManager windowManager, DictionaryManager dictionaryManager, ShellManager shellManager, StartMenuMonitor startMenuMonitor, Updater updater, HotkeyManager hotkeyManager, AppBarScreen screen, AppBarEdge edge, AppBarMode mode)
            : base(shellManager.AppBarManager, shellManager.ExplorerHelper, shellManager.FullScreenHelper, screen, edge, mode, 0)
        {
            _dictionaryManager = dictionaryManager;
            _shellManager = shellManager;
            _startMenuMonitor = startMenuMonitor;
            _updater = updater;
            this.windowManager = windowManager;
            this.hotkeyManager = hotkeyManager;

            InitializeComponent();

            _maximizedWindowTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };

            _maximizedWindowTimer.Tick += MaximizedWindowTimer_Tick;

            _autoHideWatchdog = new DispatcherTimer(DispatcherPriority.Input)
            {
                // Fast enough that reaching for the edge feels instant; the tick itself only
                // reads the cursor and the bar rectangle.
                Interval = TimeSpan.FromMilliseconds(100)
            };
            _autoHideWatchdog.Tick += AutoHideWatchdog_Tick;
            _autoHideWatchdog.Start();



            // Only themes that opt in via AlternatesAppearanceWhenMaximized need the polling.
            if (AlternatesAppearanceWhenMaximized())
            {
                _maximizedWindowTimer.Start();
            }

            DataContext = _shellManager;
            
            StartButton.StartMenuMonitor = startMenuMonitor;
            
            RecalculateSize(false);

            AllowsTransparency = mode == AppBarMode.AutoHide || (Application.Current.FindResource("AllowsTransparency") as bool? ?? false);

            FlowDirection = Application.Current.FindResource("flow_direction") as FlowDirection? ?? FlowDirection.LeftToRight;

            Settings.Instance.PropertyChanged += Settings_PropertyChanged;

            if (Settings.Instance.ShowQuickLaunch)
            {
                QuickLaunchToolbar.Visibility = Visibility.Visible;
            }

            if (Settings.Instance.ShowDesktopButton)
            {
                ShowDesktopButtonTray.Visibility = Visibility.Visible;
            }

            UpdateStartButton();

            AutoHideElement = TaskbarContentControl;

            ApplyAutoHideTimings();

            PropertyChanged += Taskbar_PropertyChanged;

            _startMenuMonitor.StartMenuVisibilityChanged += StartMenuMonitor_StartMenuVisibilityChanged;
            _shellManager.TasksService.WindowActivated += TasksService_WindowActivated;
        }

        private void TasksService_WindowActivated(object sender, ManagedShell.WindowsTasks.WindowEventArgs e)
        {
            // If full-screen is suppressed, and a full-screen window is activated, it's time to un-suppress.

            if (!_fullScreenSuppressed)
            {
                return;
            }

            _fullScreenSuppressed = false;

            if (!HasFullScreenApp())
            {
                return;
            }

            for (int i = 0; i < _fullScreenHelper.FullScreenApps.Count; i++)
            {
                if (_fullScreenHelper.FullScreenApps[i].hWnd == e.Window.Handle)
                {
                    OnFullScreenEnter(_fullScreenHelper.FullScreenApps[i]);
                    return;
                }
            }
        }

        private void StartMenuMonitor_StartMenuVisibilityChanged(object sender, StartMenuMonitor.StartMenuMonitorEventArgs e)
        {
            if (!HasFullScreenApp() || !e.Visible)
            {
                return;
            }

            _fullScreenSuppressed = true;
            OnFullScreenLeave();
        }

        /// <summary>Re-reads the pinned apps after pinning/unpinning/rearranging them.</summary>
        public void RefreshPinnedApps()
        {
            TaskListControl?.RefreshPinnedApps();
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.Theme))
            {
                bool newTransparency = AppBarMode == AppBarMode.AutoHide || (Application.Current.FindResource("AllowsTransparency") as bool? ?? false);

                if (AllowsTransparency != newTransparency && Screen.Primary)
                {
                    // Transparency cannot be changed on an open window.
                    windowManager.ReopenTaskbars();
                    return;
                }

                SetBlur(AllowsBlur());
                PeekDuringAutoHide();
                RecalculateSize();
                UpdateMaximizedWindowTimer();
            }
            else if (e.PropertyName == nameof(Settings.ShowQuickLaunch))
            {
                if (Settings.Instance.ShowQuickLaunch)
                {
                    QuickLaunchToolbar.Visibility = Visibility.Visible;
                }
                else
                {
                    QuickLaunchToolbar.Visibility = Visibility.Collapsed;
                }
            }
            else if (e.PropertyName == nameof(Settings.Edge))
            {
                PeekDuringAutoHide();
                AppBarEdge = Settings.Instance.Edge;
                UpdatePosition();
            }
            else if (e.PropertyName == nameof(Settings.Language))
            {
                FlowDirection newFlowDirection = Application.Current.FindResource("flow_direction") as FlowDirection? ?? FlowDirection.LeftToRight;

                if (FlowDirection != newFlowDirection && Screen.Primary)
                {
                    // It is necessary to reopen the taskbars to refresh menu sizes.
                    windowManager.ReopenTaskbars();
                    return;
                }
            }
            else if (e.PropertyName == nameof(Settings.ShowDesktopButton))
            {
                if (Settings.Instance.ShowDesktopButton)
                {
                    ShowDesktopButtonTray.Visibility = Visibility.Visible;
                }
                else
                {
                    ShowDesktopButtonTray.Visibility = Visibility.Collapsed;
                }
            }
            else if (e.PropertyName == nameof(Settings.TaskbarScale))
            {
                PeekDuringAutoHide();
                RecalculateSize();
                OnPropertyChanged(nameof(IsScaled));
            }
            else if (e.PropertyName == nameof(Settings.AutoHide))
            {
                bool newTransparency = Settings.Instance.AutoHide || (Application.Current.FindResource("AllowsTransparency") as bool? ?? false);

                if (AllowsTransparency == newTransparency)
                {
                    AppBarMode = Settings.Instance.AutoHide ? AppBarMode.AutoHide : AppBarMode.Normal;
                }
                else if (Screen.Primary)
                {
                    // Auto hide requires transparency
                    // Transparency cannot be changed on an open window.
                    windowManager.ReopenTaskbars();
                }
            }
            else if (e.PropertyName == nameof(Settings.LockTaskbar))
            {
                OnPropertyChanged(nameof(IsLocked));
                PeekDuringAutoHide();
                RecalculateSize();
            }
            else if (e.PropertyName == nameof(Settings.RowCount))
            {
                PeekDuringAutoHide();
                RecalculateSize();
                OnPropertyChanged(nameof(Rows));
            }
            else if (e.PropertyName == nameof(Settings.TaskbarWidth))
            {
                PeekDuringAutoHide();
                RecalculateSize();
            }
            else if (e.PropertyName == nameof(Settings.ShowStartButtonMultiMon))
            {
                UpdateStartButton();
            }
            else if (e.PropertyName == nameof(Settings.AutoHideOpenSpeed) || e.PropertyName == nameof(Settings.AutoHideCloseSpeed))
            {
                ApplyAutoHideTimings();
            }
            else if (e.PropertyName == nameof(Settings.AutoHideTransparent))
            {
                PeekDuringAutoHide();
            }
            else if (e.PropertyName == nameof(Settings.AllowBlurBehind))
            {
                SetBlur(AllowsBlur());
            }
            else if (e.PropertyName == nameof(Settings.AllowAlternateMaximizedAppearance))
            {
                UpdateMaximizedWindowTimer();
            }
        }

        private void UpdateMaximizedWindowTimer()
        {
            if (AlternatesAppearanceWhenMaximized())
            {
                _maximizedWindowTimer?.Start();
            }
            else
            {
                _maximizedWindowTimer?.Stop();
                HasMaximizedWindow = false;
            }
        }

        private bool AlternatesAppearanceWhenMaximized()
        {
            return Settings.Instance.AllowAlternateMaximizedAppearance &&
                   Application.Current.TryFindResource("AlternatesAppearanceWhenMaximized") is bool b && b;
        }

        public bool ShowsTask(ApplicationWindow window)
        {
            if (!window.ShowInTaskbar)
            {
                return false;
            }

            if (!Settings.Instance.ShowMultiMon || Settings.Instance.MultiMonMode == MultiMonOption.AllTaskbars)
            {
                return true;
            }

            if (Settings.Instance.MultiMonMode == MultiMonOption.SameAsWindowAndPrimary && Screen.Primary)
            {
                return true;
            }

            IntPtr hMonitor = window.HMonitor;
            if (Screen.Primary && !windowManager.IsValidHMonitor(hMonitor))
            {
                return true;
            }

            return hMonitor == Screen.HMonitor;
        }

        private bool IsAnyWindowMaximizedOnThisScreen()
        {
            foreach (ApplicationWindow window in _shellManager.Tasks.GroupedWindows)
            {
                if (window.ShowStyle == NativeMethods.WindowShowStyle.ShowMaximized && ShowsTask(window))
                {
                    return true;
                }
            }

            return false;
        }

        private void MaximizedWindowTimer_Tick(object sender, EventArgs e)
        {
            HasMaximizedWindow = IsAnyWindowMaximizedOnThisScreen();
        }

        #region AppBarWindow overrides
        protected override void OnSourceInitialized(object sender, EventArgs e)
        {
            base.OnSourceInitialized(sender, e);

            SetLayoutRounding();
            SetBlur(AllowsBlur());
            UpdateTrayPosition();
        }
            
        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            base.WndProc(hwnd, msg, wParam, lParam, ref handled);

            if ((msg == (int)NativeMethods.WM.SYSCOLORCHANGE || 
                    msg == (int)NativeMethods.WM.SETTINGCHANGE) && 
                Settings.Instance.Theme.StartsWith(DictionaryManager.THEME_DEFAULT))
            {
                handled = true;

                // If the color scheme changes, re-apply the current theme to get updated colors.
                _dictionaryManager.SetThemeFromSettings();
            }
            else if (msg == (int)NativeMethods.WM.SETTINGCHANGE && wParam == (IntPtr)NativeMethods.SPI.SETWORKAREA && Settings.Instance.ShowMultiMon)
            {
                windowManager.NotifyWorkAreaChange();
            }

            return IntPtr.Zero;
        }

        protected override void CustomClosing()
        {
            if (_maximizedWindowTimer != null)
            {
                _maximizedWindowTimer.Stop();
                _maximizedWindowTimer.Tick -= MaximizedWindowTimer_Tick;
                _maximizedWindowTimer = null;
            }

            if (_autoHideWatchdog != null)
            {
                _autoHideWatchdog.Stop();
                _autoHideWatchdog.Tick -= AutoHideWatchdog_Tick;
                _autoHideWatchdog = null;
            }

            if (_autoHideMouseHook != null)
            {
                _autoHideMouseHook.LowLevelMouseEvent -= AutoHideMouseHook_LowLevelMouseEvent;
                _autoHideMouseHook.Dispose();
                _autoHideMouseHook = null;
            }

            if (AllowClose)
            {
                QuickLaunchToolbar.Visibility = Visibility.Collapsed;

                Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
                _startMenuMonitor.StartMenuVisibilityChanged -= StartMenuMonitor_StartMenuVisibilityChanged;
                _shellManager.TasksService.WindowActivated -= TasksService_WindowActivated;
            }
        }

        protected override void SetScreenProperties(ScreenSetupReason reason)
        {
            if (reason == ScreenSetupReason.DpiChange)
            {
                // DPI change is per-monitor, update ourselves
                UpdatePosition();
                SetLayoutRounding();
                return;
            }

            if (Settings.Instance.ShowMultiMon)
            {
                // Re-create RetroBar windows based on new screen setup
                windowManager.NotifyDisplayChange(reason);
            }
            else
            {
                // Update window as necessary
                base.SetScreenProperties(reason);
            }
        }

        protected override bool ShouldAllowAutoHide()
        {
            if (AppBarMode != AppBarMode.AutoHide)
            {
                return false;
            }

            if ((_startMenuOpen && Screen.Primary) || HasOpenMenu)
            {
                return false;
            }

            if (Mouse.Captured != null)
            {
                // A menu, a jump list or our hidden-icons popup owns the mouse.
                return false;
            }

            if (Mouse.LeftButton == MouseButtonState.Pressed)
            {
                // Mid-drag or mid-resize.
                return false;
            }

            // The pointer decides this, not the "mouse is inside"/"drag in progress" flags
            // the base window collects from events: a lost event leaves one of them stuck
            // and the bar would stay in the wrong state until something unrelated changed
            // the state again.
            //
            // Hidden: only the few pixels at the screen edge bring the bar up.
            // Shown:   the pointer on the bar keeps it open.
            return _isAutoHidden ? !IsPointerAtRevealEdge() : !IsPointerOverBar();
        }

        /// <summary>
        /// Maps the two speed settings onto the animation timings of the base appbar window.
        /// </summary>
        private void ApplyAutoHideTimings()
        {
            switch (Settings.Instance.AutoHideOpenSpeed)
            {
                case AutoHideSpeed.Immediate:
                    AutoHideShowDelayMs = 0;
                    AutoHideShowAnimationMs = 0;
                    break;
                case AutoHideSpeed.Fast:
                    AutoHideShowDelayMs = 0;
                    AutoHideShowAnimationMs = 60;
                    break;
                default:
                    AutoHideShowDelayMs = 0;
                    AutoHideShowAnimationMs = 150;
                    break;
            }

            switch (Settings.Instance.AutoHideCloseSpeed)
            {
                case AutoHideSpeed.Immediate:
                    AutoHideDelayMs = 0;
                    AutoHideAnimationMs = 0;
                    break;
                case AutoHideSpeed.Fast:
                    AutoHideDelayMs = 150;
                    AutoHideAnimationMs = 150;
                    break;
                default:
                    AutoHideDelayMs = 400;
                    AutoHideAnimationMs = 300;
                    break;
            }
        }

        /// <summary>True when the pointer is on the bar itself.</summary>
        private bool IsPointerOverBar()
        {
            if (!TryGetPointerGeometry(out Point cursor, out Rect barRect))
            {
                // No geometry available: fall back to what WPF knows.
                return IsMouseOver;
            }

            return barRect.Contains(cursor);
        }

        /// <summary>
        /// True when the pointer is at the screen edge the taskbar hides behind - the area
        /// that reveals an auto hidden taskbar. Only a few pixels: the bar must not pop up
        /// just because the pointer passes near the edge.
        /// </summary>
        private bool IsPointerAtRevealEdge()
        {
            if (!GetCursorPos(out CursorPoint point))
            {
                return false;
            }

            return IsPointAtRevealEdge(point.X, point.Y);
        }

        private bool IsPointAtRevealEdge(int x, int y)
        {
            var bounds = Screen.Bounds;
            double scale = DpiScale > 0 ? DpiScale : 1;
            int reveal = Math.Max(2, (int)Math.Round(6 * scale));

            switch (AppBarEdge)
            {
                case AppBarEdge.Top:
                    return y >= bounds.Top - reveal && y <= bounds.Top + reveal;
                case AppBarEdge.Left:
                    return x >= bounds.Left - reveal && x <= bounds.Left + reveal;
                case AppBarEdge.Right:
                    return x >= bounds.Right - reveal && x <= bounds.Right + reveal;
                default:
                    return y >= bounds.Bottom - reveal && y <= bounds.Bottom + reveal;
            }
        }

        /// <summary>
        /// The low level mouse hook is only kept while the bar is actually hidden: it makes
        /// the reveal react to the mouse move itself instead of waiting for the next poll,
        /// and it is not needed while the bar is on screen.
        /// </summary>
        private void UpdateAutoHideHook()
        {
            bool needed = _isAutoHidden && AppBarMode == AppBarMode.AutoHide;

            if (needed == (_autoHideMouseHook != null))
            {
                return;
            }

            if (!needed)
            {
                _autoHideMouseHook.LowLevelMouseEvent -= AutoHideMouseHook_LowLevelMouseEvent;
                _autoHideMouseHook.Dispose();
                _autoHideMouseHook = null;
                return;
            }

            try
            {
                LowLevelMouseHook hook = new LowLevelMouseHook();
                hook.LowLevelMouseEvent += AutoHideMouseHook_LowLevelMouseEvent;

                if (!hook.Initialize())
                {
                    hook.LowLevelMouseEvent -= AutoHideMouseHook_LowLevelMouseEvent;
                    return;
                }

                _autoHideMouseHook = hook;
            }
            catch (Exception ex)
            {
                ShellLogger.Debug($"Taskbar: unable to watch the mouse for auto hide: {ex.Message}");
            }
        }

        private void AutoHideMouseHook_LowLevelMouseEvent(object sender, LowLevelMouseHook.LowLevelMouseEventArgs e)
        {
            if (!_isAutoHidden || AppBarMode != AppBarMode.AutoHide || e.Message != NativeMethods.WM.MOUSEMOVE)
            {
                return;
            }

            if (!IsPointAtRevealEdge(e.HookStruct.pt.X, e.HookStruct.pt.Y))
            {
                return;
            }

            // Never do window work inside the hook itself - queue it at the front of the
            // dispatcher queue so the bar comes up on this very mouse move.
            Dispatcher.BeginInvoke(new Action(() => RequestAutoHideState(false, AutoHideShowMinInterval)), DispatcherPriority.Send);
        }

        private bool TryGetPointerGeometry(out Point cursor, out Rect barRect)
        {
            cursor = new Point();
            barRect = Rect.Empty;

            if (Handle == IntPtr.Zero || ActualWidth <= 0 || ActualHeight <= 0)
            {
                return false;
            }

            if (!GetCursorPos(out CursorPoint point))
            {
                return false;
            }

            try
            {
                Point topLeft = PointToScreen(new Point(0, 0));
                Point bottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));

                barRect = new Rect(topLeft, bottomRight);
                cursor = new Point(point.X, point.Y);

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CursorPoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out CursorPoint point);

        /// <summary>
        /// Asks for the hide/show animation the base window missed.
        ///
        /// The base window only animates when one of its state flags *changes*, so a single
        /// lost mouse/drag event leaves the bar in the wrong state. This only reacts to an
        /// actual change (it never re-requests an animation that is already running),
        /// because restarting it on a timer is what made the animation lag and stutter.
        /// </summary>
        private void AutoHideWatchdog_Tick(object sender, EventArgs e)
        {
            // Auto hide is a mode of the window. A re-created appbar can fall back to a
            // normal bar, and then nothing hides any more until the mode is applied again.
            if (Settings.Instance.AutoHide && AllowsTransparency && AppBarMode != AppBarMode.AutoHide)
            {
                ShellLogger.Debug("Taskbar: auto hide mode was lost, restoring it");
                AppBarMode = AppBarMode.AutoHide;
                return;
            }

            if (AppBarMode != AppBarMode.AutoHide)
            {
                return;
            }

            PruneOpenMenus();
            UpdateAutoHideHook();

            // Let an animation that is under way finish.
            if (DateTime.UtcNow < _autoHideAnimatingUntil)
            {
                return;
            }

            bool mustShow = HasOpenMenu
                || (_startMenuOpen && Screen.Primary)
                || Mouse.Captured != null
                || Mouse.LeftButton == MouseButtonState.Pressed
                || (_isAutoHidden ? IsPointerAtRevealEdge() : IsPointerOverBar());

            RequestAutoHideState(!mustShow, mustShow ? AutoHideShowMinInterval : AutoHideHideMinInterval);
        }

        /// <summary>
        /// Asks for the hide/show animation that the base window missed. Only a real state
        /// mismatch triggers anything, and each direction has its own minimum interval, so a
        /// correction never restarts an animation that is already running.
        /// </summary>
        private void RequestAutoHideState(bool hide, TimeSpan minInterval)
        {
            if (AppBarMode != AppBarMode.AutoHide)
            {
                return;
            }

            if (DateTime.UtcNow < _autoHideAnimatingUntil)
            {
                return;
            }

            if (_lastDesiredHidden == hide && _isAutoHidden == hide)
            {
                return;
            }

            DateTime lastRequest = hide ? _autoHideLastHideRequestAt : _autoHideLastShowRequestAt;

            if (DateTime.UtcNow - lastRequest < minInterval)
            {
                return;
            }

            if (hide)
            {
                _autoHideLastHideRequestAt = DateTime.UtcNow;
            }
            else
            {
                _autoHideLastShowRequestAt = DateTime.UtcNow;
            }

            _lastDesiredHidden = hide;
            OnPropertyChanged(nameof(AllowAutoHide));
        }

        private bool HasOpenMenu => _openMenus > 0 || _openMenuObjects.Count > 0;

        private bool PruneOpenMenus()
        {
            if (_openMenuObjects.Count == 0)
            {
                return false;
            }

            int before = _openMenuObjects.Count;

            _openMenuObjects.RemoveWhere(menu => menu switch
            {
                System.Windows.Controls.ContextMenu contextMenu => !contextMenu.IsOpen,
                System.Windows.Controls.Primitives.Popup popup => !popup.IsOpen,
                _ => false
            });

            return _openMenuObjects.Count != before;
        }

        protected override void OnAutoHideAnimationBegin(bool isHiding)
        {
            base.OnAutoHideAnimationBegin(isHiding);

            _lastDesiredHidden = isHiding;

            double delay = isHiding ? AutoHideDelayMs : AutoHideShowDelayMs;
            double duration = isHiding ? AutoHideAnimationMs : AutoHideShowAnimationMs;
            _autoHideAnimatingUntil = DateTime.UtcNow.AddMilliseconds(delay + duration).Add(AutoHideSettle);

            // Prevent focus indicators and tooltips while hidden
            ResetControlFocus();

            if (!isHiding && Opacity < 1)
            {
                Opacity = 1;
                OnPropertyChanged(nameof(Opacity));
            }
            if (!isHiding)
            {
                StartButton?.UpdateFloatingStartVisible(true);
            }
        }

        protected override void OnAutoHideAnimationComplete(bool isHiding)
        {
            base.OnAutoHideAnimationComplete(isHiding);

            _isAutoHidden = isHiding;
            _lastDesiredHidden = isHiding;
            UpdateAutoHideHook();

            if (isHiding && Settings.Instance.AutoHideTransparent && AllowsTransparency && AllowAutoHide)
            {
                Opacity = 0.004;
                OnPropertyChanged(nameof(Opacity));
            }
            if (isHiding && AllowAutoHide)
            {
                StartButton?.UpdateFloatingStartVisible(false);
            }
        }
        
        protected override void OnFullScreenEnter(FullScreenApp app)
        {
            base.OnFullScreenEnter(app);
            StartButton?.UpdateFloatingStartTopmost(false);
        }

        protected override void OnFullScreenLeave()
        {
            base.OnFullScreenLeave();
            StartButton?.UpdateFloatingStartTopmost(true);
        }
        #endregion

        #region Taskbar events
        private void Taskbar_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DpiScale))
            {
                OnPropertyChanged(nameof(IsScaled));
            }
        }

        private void Taskbar_OnLocationChanged(object sender, EventArgs e)
        {
            UpdateTrayPosition();
            StartButton?.UpdateFloatingStartCoordinates();
        }

        private void Taskbar_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateTrayPosition();
            StartButton?.UpdateFloatingStartCoordinates();
        }

        private void Taskbar_Deactivated(object sender, EventArgs e)
        {
            if (AppBarMode != AppBarMode.AutoHide)
            {
                // Prevent focus indicators and tooltips while not the active window
                // When auto-hide is enabled, this is performed by auto-hide events instead
                ResetControlFocus();
            }
        }
        #endregion

        #region Context menu
        private void ContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (_updater.IsUpdateAvailable)
            {
                UpdateAvailableMenuItem.Visibility = Visibility.Visible;
            }

            if (NativeMethods.GetAsyncKeyState((int)System.Windows.Forms.Keys.ShiftKey) < 0 && Settings.Instance.ShowExitMenuItem)
            {
                RestartMenuItem.Visibility = Visibility.Visible;
            }
            else
            {
                RestartMenuItem.Visibility = Visibility.Collapsed;
            }
        }

        private void SetTimeMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartProcess("timedate.cpl");
        }

        private void CustomizeNotificationsMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            PropertiesWindow propWindow = PropertiesWindow.Open(_shellManager.NotificationArea, _dictionaryManager, Screen, DpiScale, Orientation == Orientation.Horizontal ? DesiredHeight : DesiredWidth);
            propWindow.OpenCustomizeNotifications();
        }

        private void TaskManagerMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartTaskManager();
        }

        private void UpdateAvailableMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = _updater.DownloadUrl,
                UseShellExecute = true
            };

            Process.Start(psi);
        }

        private void PropertiesMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            PropertiesWindow.Open(_shellManager.NotificationArea, _dictionaryManager, Screen, DpiScale, Orientation == Orientation.Horizontal ? DesiredHeight : DesiredWidth);
        }

        private void ExitMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ((App)Application.Current).ExitGracefully();
        }

        private void RestartMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ((App)Application.Current).RestartApp();
        }
        #endregion

        private void RecalculateSize(bool performResize = true)
        {
            _unlockedMargin = Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarUnlockedSize") as double? ?? 0);
            DesiredRowHeight = Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarRowHeight") as double? ?? 0);
            double newWidth = (Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarWidth") as double? ?? 0)) + DesiredRowHeight * (Settings.Instance.TaskbarWidth - 1);
            double newHeight = (Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarHeight") as double? ?? 0)) + DesiredRowHeight * (Rows - 1);

            if (AppBarMode == AppBarMode.AutoHide || !Settings.Instance.LockTaskbar)
            {
                newHeight += _unlockedMargin;
                newWidth += _unlockedMargin;
            }

            bool heightChanged = newHeight != DesiredHeight;
            bool widthChanged = newWidth != DesiredWidth;

            DesiredHeight = newHeight;
            DesiredWidth = newWidth;

            if (!performResize)
            {
                return;
            }

            if ((Orientation == Orientation.Horizontal && heightChanged) || (Orientation == Orientation.Vertical && widthChanged))
            {
                UpdatePosition();
            }
        }

        private void ResetControlFocus()
        {
            FocusDummyButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Left));
        }

        private void SetLayoutRounding()
        {
            // Layout rounding causes incorrect sizing on non-integer scales
            if (DpiScale % 1 != 0)
            {
                UseLayoutRounding = false;
            }
            else
            {
                UseLayoutRounding = true;
            }
        }

        public void SetStartMenuOpen(bool isOpen)
        {
            bool currentAutoHide = AllowAutoHide;
            _startMenuOpen = isOpen;

            if (AllowAutoHide != currentAutoHide)
            {
                OnPropertyChanged(nameof(AllowAutoHide));
            }
        }

        public void SetTrayHost()
        {
            _shellManager.NotificationArea.SetTrayHostSizeData(new TrayHostSizeData
            {
                edge = (NativeMethods.ABEdge)AppBarEdge,
                rc = WindowRect
            });
        }

        public void AddOpenMenu()
        {
            AddOpenMenu(null);
        }

        /// <summary>
        /// Tells the taskbar that a menu of ours (a popup outside the window, like the
        /// language menu) is open, so auto hide leaves it alone. Pass the menu itself: a menu
        /// that closes without raising its Closed event is then dropped by the watchdog
        /// instead of holding the taskbar open forever.
        /// </summary>
        public void AddOpenMenu(object menu)
        {
            bool currentAutoHide = AllowAutoHide;

            if (menu != null)
            {
                _openMenuObjects.Add(menu);
            }
            else
            {
                _openMenus++;
            }

            if (AllowAutoHide != currentAutoHide)
            {
                OnPropertyChanged(nameof(AllowAutoHide));
            }
        }

        public void RemoveOpenMenu()
        {
            RemoveOpenMenu(null);
        }

        public void RemoveOpenMenu(object menu)
        {
            bool currentAutoHide = AllowAutoHide;

            if (menu != null)
            {
                _openMenuObjects.Remove(menu);
            }
            else if (_openMenus > 0)
            {
                _openMenus--;
            }

            if (AllowAutoHide != currentAutoHide)
            {
                OnPropertyChanged(nameof(AllowAutoHide));
            }
        }

        private void UpdateTrayPosition()
        {
            if (Screen.Primary)
            {
                SetTrayHost();
            }
        }

        private void UpdateStartButton()
        {
            if (!Screen.Primary && !Settings.Instance.ShowStartButtonMultiMon)
            {
                StartButton.Visibility = Visibility.Collapsed;
                return;
            }

            StartButton.Visibility = Visibility.Visible;
        }

        private bool HasFullScreenApp()
        {
            bool hasFullScreenApp = false;

            foreach (var app in _fullScreenHelper.FullScreenApps)
            {
                if (app.screen.DeviceName == Screen.DeviceName || app.screen.IsVirtualScreen)
                {
                    hasFullScreenApp = true;
                    break;
                }
            }

            return hasFullScreenApp;
        }

        private bool AllowsBlur()
        {
            return Settings.Instance.AllowBlurBehind &&
                   (Application.Current.FindResource("AllowsTransparency") as bool? ?? false);
        }

        #region Unlocked taskbar drag hook
        private void Taskbar_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsLocked)
            {
                // Start low-level mouse hook to receive current drag position
                // The hook should be stopped upon mouse up
                StartMouseDragHook();
            }
        }

        private AppBarEdge DragCoordsToScreenEdge(int x, int y)
        {
            // The areas of the screen which determine the dragged-to edge are divided in an X.
            // To determine the edge, split the screen into quadrants, and then split the quadrants diagonally, alternating.
            double relativeX = ((double)x - Screen.Bounds.Left) / Screen.Bounds.Width;
            double relativeY = ((double)y - Screen.Bounds.Top) / Screen.Bounds.Height;

            // We will use the relative coordinates to form quadrants
            // Determine the edge based on the quadrant

            if (relativeX < 0.5 && relativeY < 0.5)
            {
                // top-left quadrant
                if (relativeX >= relativeY)
                {
                    return AppBarEdge.Top;
                }
                else
                {
                    return AppBarEdge.Left;
                }
            }
            else if (relativeX >= 0.5 && relativeY < 0.5)
            {
                // top-right quadrant
                // adjust relativeX to the same base as relativeY
                relativeX -= 0.5;

                if (relativeX + relativeY < 0.5)
                {
                    return AppBarEdge.Top;
                }
                else
                {
                    return AppBarEdge.Right;
                }
            }
            else if (relativeX < 0.5 && relativeY >= 0.5)
            {
                // bottom-left quadrant
                // adjust relativeY to the same base as relativeX
                relativeY -= 0.5;

                if (relativeX + relativeY < 0.5)
                {
                    return AppBarEdge.Left;
                }
                else
                {
                    return AppBarEdge.Bottom;
                }
            }
            else
            {
                // bottom-right quadrant
                if (relativeX >= relativeY)
                {
                    return AppBarEdge.Right;
                }
                else
                {
                    return AppBarEdge.Bottom;
                }
            }
        }

        private void MouseDragHook_LowLevelMouseEvent(object sender, LowLevelMouseHook.LowLevelMouseEventArgs e)
        {
            switch (e.Message)
            {
                case NativeMethods.WM.MOUSEMOVE:
                    if (_mouseDragStart == null)
                    {
                        return;
                    }

                    if (_mouseDragResize)
                    {
                        Dispatcher.BeginInvoke(() => {
                            int mouseX = e.HookStruct.pt.X;
                            int mouseY = e.HookStruct.pt.Y;
                            // Calculate where the resize edge should be, in case the actual resize operation is lagging behind the mouse
                            double scaledRowHeight = DesiredRowHeight * DpiScale;
                            if (Orientation == Orientation.Horizontal)
                            {
                                double taskbarEdge = AppBarEdge == AppBarEdge.Top ? Screen.Bounds.Top + (DesiredHeight * DpiScale) : Screen.Bounds.Bottom - (DesiredHeight * DpiScale);
                                if ((AppBarEdge == AppBarEdge.Top && mouseY < taskbarEdge - SystemParameters.MinimumVerticalDragDistance ||
                                     AppBarEdge == AppBarEdge.Bottom && mouseY > taskbarEdge + SystemParameters.MinimumVerticalDragDistance) &&
                                     Settings.Instance.RowCount > 1)
                                {
                                    // If mouse is inside the taskbar and more than the minimum drag distance away, decrement size
                                    Settings.Instance.RowCount -= 1;
                                }
                                else if ((AppBarEdge == AppBarEdge.Top && mouseY >= taskbarEdge + scaledRowHeight ||
                                          AppBarEdge == AppBarEdge.Bottom && mouseY <= taskbarEdge - scaledRowHeight) &&
                                          Settings.Instance.RowCount < Settings.Instance.RowLimit)
                                {
                                    // If mouse is outside the taskbar and at least one row height away, increment size
                                    Settings.Instance.RowCount += 1;
                                }
                            }
                            else
                            {
                                double taskbarEdge = AppBarEdge == AppBarEdge.Left ? Screen.Bounds.Left + (DesiredWidth * DpiScale) : Screen.Bounds.Right - (DesiredWidth * DpiScale);
                                if ((AppBarEdge == AppBarEdge.Left && mouseX > taskbarEdge + scaledRowHeight ||
                                     AppBarEdge == AppBarEdge.Right && mouseX < taskbarEdge - scaledRowHeight) &&
                                    Settings.Instance.TaskbarWidth < Settings.Instance.TaskbarWidthLimit)
                                {
                                    Settings.Instance.TaskbarWidth += 1;
                                }
                                else if ((AppBarEdge == AppBarEdge.Left && mouseX < taskbarEdge - SystemParameters.MinimumHorizontalDragDistance ||
                                          AppBarEdge == AppBarEdge.Right && mouseX > taskbarEdge + SystemParameters.MinimumHorizontalDragDistance) &&
                                    Settings.Instance.TaskbarWidth > 1)
                                {
                                    Settings.Instance.TaskbarWidth -= 1;
                                }
                            }
                        });
                        return;
                    }

                    if (Math.Abs(e.HookStruct.pt.X - (double)(_mouseDragStart?.X)) <= SystemParameters.MinimumHorizontalDragDistance ||
                        Math.Abs(e.HookStruct.pt.Y - (double)(_mouseDragStart?.Y)) <= SystemParameters.MinimumVerticalDragDistance)
                    {
                        return;
                    }

                    AppBarEdge newEdge = DragCoordsToScreenEdge(e.HookStruct.pt.X, e.HookStruct.pt.Y);
                    if (newEdge != AppBarEdge)
                    {
                        Settings.Instance.Edge = newEdge;
                    }
                    break;
                case NativeMethods.WM.LBUTTONUP:
                case NativeMethods.WM.LBUTTONDOWN:
                case NativeMethods.WM.MBUTTONUP:
                case NativeMethods.WM.MBUTTONDOWN:
                case NativeMethods.WM.RBUTTONUP:
                case NativeMethods.WM.RBUTTONDOWN:
                case NativeMethods.WM.XBUTTONUP:
                case NativeMethods.WM.XBUTTONDOWN:
                    StopMouseDragHook();
                    break;
            }
        }

        private void StartMouseDragHook()
        {
            if (_mouseDragHook != null)
            {
                return;
            }

            _mouseDragHook = new LowLevelMouseHook();
            _mouseDragHook.LowLevelMouseEvent += MouseDragHook_LowLevelMouseEvent;
            _mouseDragHook.Initialize();
            _mouseDragStart = new Point(System.Windows.Forms.Cursor.Position.X, System.Windows.Forms.Cursor.Position.Y);
            _mouseDragResize = IsMouseInResizeArea();

            ShellLogger.Debug($"Mouse drag hook started");
        }

        private void StopMouseDragHook()
        {
            _mouseDragHook.LowLevelMouseEvent -= MouseDragHook_LowLevelMouseEvent;
            _mouseDragHook.Dispose();
            _mouseDragHook = null;
            _mouseDragStart = null;
            _mouseDragResize = false;

            ShellLogger.Debug("Mouse drag hook removed");
        }

        private bool IsMouseInResizeArea()
        {
            if (IsLocked) return false;

            int resizeRegionSize = (int)((_unlockedMargin > 0 ? _unlockedMargin : SystemParameters.MinimumVerticalDragDistance * Settings.Instance.TaskbarScale) * DpiScale);
            int mouseX = System.Windows.Forms.Cursor.Position.X;
            int mouseY = System.Windows.Forms.Cursor.Position.Y;

            if (AppBarEdge == AppBarEdge.Bottom && mouseY <= (int)(Top * DpiScale) + resizeRegionSize)
            {
                return true;
            }
            else if (AppBarEdge == AppBarEdge.Top && mouseY >= (int)((Top + Height) * DpiScale) - resizeRegionSize)
            {
                return true;
            }
            else if (AppBarEdge == AppBarEdge.Left && mouseX >= (int)((Left + Width) * DpiScale) - resizeRegionSize)
            {
                return true;
            }
            else if (AppBarEdge == AppBarEdge.Right && mouseX <= (int)(Left * DpiScale) + resizeRegionSize)
            {
                return true;
            }

            return false;
        }

        private void Taskbar_MouseMove(object sender, MouseEventArgs e)
        {
            // Show resize cursor for resizable taskbars
            if (IsMouseInResizeArea() || _mouseDragResize)
            {
                Cursor = Orientation == Orientation.Horizontal ? Cursors.SizeNS : Cursors.SizeWE;
            }
            else
            {
                Cursor = Cursors.Arrow;
            }
        }
        #endregion
    }
}
