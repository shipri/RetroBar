using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using ManagedShell.Common.Helpers;
using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for TaskList.xaml
    /// </summary>
    public partial class TaskList : UserControl, GongSolutions.Wpf.DragDrop.IDropTarget
    {
        private bool isLoaded;
        private bool isScrollable;
        private double DefaultButtonWidth;
        private double MinButtonWidth;
        private double TaskButtonLeftMargin;
        private double TaskButtonRightMargin;
        private ICollectionView taskbarItems;
        private TaskOrderComparer taskOrderComparer;
        private readonly ObservableCollection<object> combinedTaskItems = new ObservableCollection<object>();

        /// <summary>
        /// True when pinned-but-closed apps should be shown as extra taskbar buttons.
        /// Only available together with the Windows pin order.
        /// </summary>
        private bool ShowPinnedShortcuts => Settings.Instance.PreservePinnedTaskOrder && Settings.Instance.ShowClosedPinnedApps;

        public static DependencyProperty ButtonWidthProperty = DependencyProperty.Register(nameof(ButtonWidth), typeof(double), typeof(TaskList), new PropertyMetadata(new double()));

        public double ButtonWidth
        {
            get { return (double)GetValue(ButtonWidthProperty); }
            set { SetValue(ButtonWidthProperty, value); }
        }

        public static DependencyProperty TaskButtonMarginProperty = DependencyProperty.Register(nameof(TaskButtonMargin), typeof(Thickness), typeof(TaskList), new PropertyMetadata(new Thickness()));

        /// <summary>The margin the current theme puts around a task button.</summary>
        public Thickness TaskButtonMargin
        {
            get { return (Thickness)GetValue(TaskButtonMarginProperty); }
            set { SetValue(TaskButtonMarginProperty, value); }
        }

        public static DependencyProperty ButtonsPerRowProperty = DependencyProperty.Register(nameof(ButtonsPerRow), typeof(int), typeof(TaskList), new PropertyMetadata(0));

        public int ButtonsPerRow
        {
            get { return (int)GetValue(ButtonsPerRowProperty); }
            set { SetValue(ButtonsPerRowProperty, value); }
        }

        // Number of columns in a full row that get one extra pixel, so the row fills the
        // taskbar exactly instead of leaving the floored remainder empty.
        public static DependencyProperty ExtraWidthCountProperty = DependencyProperty.Register(nameof(ExtraWidthCount), typeof(int), typeof(TaskList), new PropertyMetadata(0));

        public int ExtraWidthCount
        {
            get { return (int)GetValue(ExtraWidthCountProperty); }
            set { SetValue(ExtraWidthCountProperty, value); }
        }

        public static DependencyProperty TasksProperty = DependencyProperty.Register(nameof(Tasks), typeof(Tasks), typeof(TaskList), new PropertyMetadata(TasksChangedCallback));

        public Tasks Tasks
        {
            get { return (Tasks)GetValue(TasksProperty); }
            set { SetValue(TasksProperty, value); }
        }

        public static DependencyProperty HostProperty = DependencyProperty.Register(nameof(Host), typeof(Taskbar), typeof(TaskList), new PropertyMetadata(TasksChangedCallback));

        public Taskbar Host
        {
            get { return (Taskbar)GetValue(HostProperty); }
            set { SetValue(HostProperty, value); }
        }

        public TaskList()
        {
            InitializeComponent();
        }

        private void SetStyles()
        {
            DefaultButtonWidth = Application.Current.FindResource("TaskButtonWidth") as double? ?? 0;
            MinButtonWidth = Application.Current.FindResource("TaskButtonMinWidth") as double? ?? 0;
            Thickness buttonMargin;

            if (Settings.Instance.Edge == AppBarEdge.Left || Settings.Instance.Edge == AppBarEdge.Right)
            {
                buttonMargin = Application.Current.FindResource("TaskButtonVerticalMargin") as Thickness? ?? new Thickness();
            }
            else
            {
                buttonMargin = Application.Current.FindResource("TaskButtonMargin") as Thickness? ?? new Thickness();
            }

            TaskButtonLeftMargin = buttonMargin.Left;
            TaskButtonRightMargin = buttonMargin.Right;
            TaskButtonMargin = buttonMargin;
        }

        private void TaskList_OnLoaded(object sender, RoutedEventArgs e)
        {
            SetStyles();
            SetTasksCollection();

            // Let the user drag pinned buttons around; the resulting order is remembered.
            GongSolutions.Wpf.DragDrop.DragDrop.SetDropHandler(TasksList, this);
            ApplyDragLock();
        }

        private void SetTasksCollection()
        {
            if (!isLoaded && Tasks != null && Host != null)
            {
                taskbarItems = Tasks.CreateGroupedWindowsCollection();
                TaskWindowVisibility.Register(taskbarItems);
                if (taskbarItems != null)
                {
                    taskbarItems.CollectionChanged += GroupedWindows_CollectionChanged;
                    taskbarItems.Filter = Tasks_Filter;
                }

                ApplyItemsSource();

                Settings.Instance.PropertyChanged += Settings_PropertyChanged;
                PinnedTaskbarOrder.OrderChanged += PinnedTaskbarOrder_OrderChanged;
                Host.hotkeyManager.TaskbarHotkeyPressed += TaskList_TaskbarHotkeyPressed;

                isLoaded = true;

                UpdateTaskOrdering();
            }
        }

        private static void TasksChangedCallback(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is TaskList taskList && e.OldValue == null && e.NewValue != null)
            {
                taskList.SetTasksCollection();
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.MultiMonMode))
            {
                taskbarItems?.Refresh();
            }
            else if (e.PropertyName == nameof(Settings.ShowMultiMon))
            {
                if (Settings.Instance.MultiMonMode != MultiMonOption.AllTaskbars)
                {
                    taskbarItems?.Refresh();
                }
            }
            else if (e.PropertyName == nameof(Settings.PreservePinnedTaskOrder))
            {
                UpdateTaskOrdering();
                ApplyItemsSource();
            }
            else if (e.PropertyName == nameof(Settings.LockTaskButtons))
            {
                ApplyDragLock();
            }
            else if (e.PropertyName == nameof(Settings.PinnedAppOrder) || e.PropertyName == nameof(Settings.PinnedOrderReversed))
            {
                RefreshPinnedApps();
            }
            else if (e.PropertyName == nameof(Settings.ShowClosedPinnedApps))
            {
                if (Settings.Instance.ShowClosedPinnedApps && Settings.Instance.PreservePinnedTaskOrder)
                {
                    PinnedTaskbarOrder.EnsureWatcher();
                }

                ApplyItemsSource();
            }
            else if (e.PropertyName == nameof(Settings.CompactTaskButtons) || e.PropertyName == nameof(Settings.IconOnlyTaskButtons))
            {
                CompactMode.Apply();

                if (IsLoaded)
                {
                    SetStyles();
                    SetTaskButtonWidth();
                }
            }
        }

        #region Dragging pinned buttons

        public void DragOver(GongSolutions.Wpf.DragDrop.IDropInfo dropInfo)
        {
            if (dropInfo == null)
            {
                return;
            }

            if (CanRearrangePinned && GetPinIdentity(dropInfo.Data) != null)
            {
                dropInfo.Effects = DragDropEffects.Move;
                dropInfo.DropTargetAdorner = GongSolutions.Wpf.DragDrop.DropTargetAdorners.Insert;
                return;
            }

            dropInfo.Effects = DragDropEffects.None;
        }

        public void Drop(GongSolutions.Wpf.DragDrop.IDropInfo dropInfo)
        {
            if (dropInfo == null || !CanRearrangePinned)
            {
                return;
            }

            string identity = GetPinIdentity(dropInfo.Data);

            if (identity == null)
            {
                return;
            }

            List<string> order = PinnedAppManager.GetCurrentOrder();
            int from = order.FindIndex(item => string.Equals(item, identity, StringComparison.OrdinalIgnoreCase));

            if (from < 0)
            {
                return;
            }

            // The drop position translates into "how many different pinned apps have their
            // button before this point" - a pinned app that is running shows its window
            // button, so counting only the closed-app placeholders would land in the wrong
            // slot (which is what made a drag to the right jump to a random place or all the
            // way to the left).
            int target = GetPinnedSlotBefore(dropInfo.InsertIndex);

            // The dragged button itself sits before the drop position in that count; it is
            // being moved out of its slot, so one slot less is the real destination.
            if (from < target)
            {
                target--;
            }

            order.RemoveAt(from);

            target = Math.Max(0, Math.Min(target, order.Count));

            if (target == from)
            {
                return;
            }

            order.Insert(target, identity);
            PinnedAppManager.SaveOrder(order);
        }

        /// <summary>
        /// Number of different pinned apps that have at least one button before the given
        /// position in the combined button list.
        /// </summary>
        private int GetPinnedSlotBefore(int insertIndex)
        {
            List<string> seen = new List<string>();
            int limit = Math.Min(insertIndex, combinedTaskItems.Count);

            for (int i = 0; i < limit; i++)
            {
                string identity = GetPinIdentity(combinedTaskItems[i]);

                if (identity != null && !seen.Contains(identity, StringComparer.OrdinalIgnoreCase))
                {
                    seen.Add(identity);
                }
            }

            return seen.Count;
        }

        private static bool CanRearrangePinned =>
            !Settings.Instance.LockTaskButtons
            && Settings.Instance.PreservePinnedTaskOrder
            && Settings.Instance.ShowClosedPinnedApps;

        /// <summary>
        /// Turns task button dragging on or off. When the button order is locked nothing can
        /// be dragged, which is what stops the accidental reordering.
        /// </summary>
        private void ApplyDragLock()
        {
            GongSolutions.Wpf.DragDrop.DragDrop.SetIsDragSource(TasksList, !Settings.Instance.LockTaskButtons);
        }

        /// <summary>The pin identity of a dragged item (pinned button or running pinned app).</summary>
        private static string GetPinIdentity(object item)
        {
            switch (item)
            {
                case PinnedTaskbarItem pin:
                    return pin.Identity;
                case ApplicationWindow window:
                    return PinnedAppManager.GetPin(window)?.Identity;
                default:
                    return null;
            }
        }

        #endregion

        /// <summary>
        /// Re-reads the pinned apps (after pinning, unpinning or rearranging them).
        /// </summary>
        public void RefreshPinnedApps()
        {
            PinnedTaskbarOrder.Invalidate();
            ApplyItemsSource();
        }

        /// <summary>
        /// Shows the running windows, or (when enabled) a mix of running windows and
        /// pinned apps that are not running.
        /// </summary>
        private void ApplyItemsSource()
        {
            if (taskbarItems == null)
            {
                return;
            }

            if (ShowPinnedShortcuts)
            {
                PinnedTaskbarOrder.EnsureWatcher();
                SyncCombinedTaskItems();

                if (!ReferenceEquals(TasksList.ItemsSource, combinedTaskItems))
                {
                    TasksList.ItemsSource = combinedTaskItems;
                }
            }
            else
            {
                if (!ReferenceEquals(TasksList.ItemsSource, taskbarItems))
                {
                    TasksList.ItemsSource = taskbarItems;
                }

                if (combinedTaskItems.Count > 0)
                {
                    combinedTaskItems.Clear();
                }
            }

            SetTaskButtonWidth();
        }

        /// <summary>
        /// Brings the combined list in sync with the current windows and pinned apps,
        /// keeping already shown items in place (so buttons are not recreated).
        /// </summary>
        private void SyncCombinedTaskItems()
        {
            if (!ShowPinnedShortcuts || taskbarItems == null)
            {
                return;
            }

            List<object> desired = BuildCombinedTaskItems();

            for (int i = combinedTaskItems.Count - 1; i >= 0; i--)
            {
                if (!desired.Contains(combinedTaskItems[i]))
                {
                    combinedTaskItems.RemoveAt(i);
                }
            }

            for (int i = 0; i < desired.Count; i++)
            {
                object item = desired[i];
                int currentIndex = combinedTaskItems.IndexOf(item);

                if (currentIndex == -1)
                {
                    combinedTaskItems.Insert(i, item);
                }
                else if (currentIndex != i)
                {
                    combinedTaskItems.Move(currentIndex, i);
                }
            }
        }

        /// <summary>
        /// Windows grouped by their pinned position, pinned apps without windows in
        /// between them, then the remaining windows.
        /// </summary>
        private List<object> BuildCombinedTaskItems()
        {
            List<object> result = new List<object>();

            List<ApplicationWindow> windows = taskbarItems.Cast<object>().OfType<ApplicationWindow>().ToList();
            Dictionary<int, List<ApplicationWindow>> windowsByPin = new Dictionary<int, List<ApplicationWindow>>();
            List<ApplicationWindow> unpinnedWindows = new List<ApplicationWindow>();

            foreach (ApplicationWindow window in windows)
            {
                int pinIndex = PinnedTaskbarOrder.GetPinnedOrderIndex(window);

                if (pinIndex == int.MaxValue)
                {
                    unpinnedWindows.Add(window);
                    continue;
                }

                if (!windowsByPin.TryGetValue(pinIndex, out List<ApplicationWindow> list))
                {
                    list = new List<ApplicationWindow>();
                    windowsByPin[pinIndex] = list;
                }

                list.Add(window);
            }

            IReadOnlyList<PinnedTaskbarItem> pinnedItems = PinnedTaskbarOrder.GetPinnedItems();

            for (int i = 0; i < pinnedItems.Count; i++)
            {
                if (windowsByPin.TryGetValue(i, out List<ApplicationWindow> pinnedWindows))
                {
                    result.AddRange(pinnedWindows);
                }
                else if (pinnedItems[i].Exists)
                {
                    result.Add(pinnedItems[i]);
                }
            }

            foreach (KeyValuePair<int, List<ApplicationWindow>> pair in windowsByPin.Where(pair => pair.Key >= pinnedItems.Count).OrderBy(pair => pair.Key))
            {
                result.AddRange(pair.Value);
            }

            result.AddRange(unpinnedWindows);

            return result;
        }

        /// <summary>
        /// Applies (or removes) the Windows pin order sorting for taskbar buttons.
        /// </summary>
        private void UpdateTaskOrdering()
        {
            if (taskbarItems is not ListCollectionView view)
            {
                return;
            }

            if (!Settings.Instance.PreservePinnedTaskOrder)
            {
                if (view.CustomSort != null)
                {
                    view.CustomSort = null;
                }

                return;
            }

            PinnedTaskbarOrder.EnsureWatcher();

            taskOrderComparer ??= new TaskOrderComparer(Tasks);
            taskOrderComparer.RebuildSourceIndexes();

            try
            {
                view.CustomSort = taskOrderComparer;
            }
            catch (InvalidOperationException e)
            {
                // Never let an ordering problem take the taskbar down.
                ManagedShell.Common.Logging.ShellLogger.Error($"TaskList: Unable to apply pin order: {e.Message}");
            }
        }

        private void PinnedTaskbarOrder_OrderChanged(object sender, EventArgs e)
        {
            if (!Settings.Instance.PreservePinnedTaskOrder)
            {
                return;
            }

            taskOrderComparer?.RebuildSourceIndexes();
            taskbarItems?.Refresh();
            SyncCombinedTaskItems();
        }
        private void TaskList_TaskbarHotkeyPressed(object sender, HotkeyManager.TaskbarHotkeyEventArgs e)
        {
            if (Settings.Instance.WinNumHotkeysAction != WinNumHotkeysOption.SwitchTasks || !Host.Screen.Primary)
            {
                return;
            }

            if (ShowPinnedShortcuts)
            {
                // The visible list includes pinned apps that are not running, so
                // numbers follow what the user actually sees.
                if (e.index < 0 || e.index >= combinedTaskItems.Count)
                {
                    return;
                }

                object item = combinedTaskItems[e.index];

                if (item is PinnedTaskbarItem shortcut)
                {
                    try
                    {
                        ShellHelper.StartProcess(shortcut.LinkPath);
                    }
                    catch (Exception ex)
                    {
                        ManagedShell.Common.Logging.ShellLogger.Error($"TaskList: unable to launch {shortcut.LinkPath}: {ex.Message}");
                    }

                    return;
                }

                if (item is ApplicationWindow shortcutWindow)
                {
                    ActivateWindow(shortcutWindow, e.isShiftPressed);
                }

                return;
            }

            try
            {
                bool exists = taskbarItems.MoveCurrentToPosition(e.index);

                if (exists)
                {
                    ApplicationWindow window = taskbarItems.CurrentItem as ApplicationWindow;

                    if (window != null)
                    {
                        ActivateWindow(window, e.isShiftPressed);
                    }
                }
            }
            catch (ArgumentOutOfRangeException) { }
        }

        private static void ActivateWindow(ApplicationWindow window, bool newInstance)
        {
            if (newInstance)
            {
                // Open new instance when Shift is pressed
                ShellHelper.StartProcess(window.IsUWP ? "appx:" + window.AppUserModelID : window.WinFileName);
            }
            else
            {
                // Normal behavior - switch to existing window
                if (window.State == ApplicationWindow.WindowState.Active && window.CanMinimize)
                {
                    window.Minimize();
                }
                else
                {
                    window.BringToFront();
                }
            }
        }

        private bool Tasks_Filter(object obj)
        {
            if (obj is ApplicationWindow window)
            {
                if (!window.ShowInTaskbar)
                {
                    return false;
                }

                if (!Settings.Instance.ShowMultiMon || Settings.Instance.MultiMonMode == MultiMonOption.AllTaskbars)
                {
                    return true;
                }

                if (Settings.Instance.MultiMonMode == MultiMonOption.SameAsWindowAndPrimary && Host.Screen.Primary)
                {
                    return true;
                }

                IntPtr hMonitor = window.HMonitor;
                if (Host.Screen.Primary && !Host.windowManager.IsValidHMonitor(hMonitor))
                {
                    return true;
                }

                if (hMonitor != Host.Screen.HMonitor)
                {
                    return false;
                }
            }

            return true;
        }

        private void TaskList_OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (taskbarItems != null)
            {
                taskbarItems.CollectionChanged -= GroupedWindows_CollectionChanged;
                taskbarItems.Filter = null;
            }

            if (Host != null)
            {
                Host.hotkeyManager.TaskbarHotkeyPressed -= TaskList_TaskbarHotkeyPressed;
            }

            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            PinnedTaskbarOrder.OrderChanged -= PinnedTaskbarOrder_OrderChanged;

            TaskWindowVisibility.Unregister(taskbarItems);

            isLoaded = false;
        }

        private void GroupedWindows_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            taskOrderComparer?.RebuildSourceIndexes();
            SyncCombinedTaskItems();
            SetTaskButtonWidth();
        }

        private void TaskList_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            SetTaskButtonWidth();
        }

        private void SetTaskButtonWidth()
        {
            if (Host is null)
                return; // The state is trashed, but presumably it's just a transition

            if (Settings.Instance.Edge == AppBarEdge.Left || Settings.Instance.Edge == AppBarEdge.Right)
            {
                ExtraWidthCount = 0;
                ButtonWidth = ActualWidth;
                SetScrollable(true); // while technically not always scrollable, we don't run into DPI-specific issues with it enabled while vertical
                return;
            }

            double height = ActualHeight;
            int rows = Host.Rows;

            int taskCount = TasksList.Items.Count;
            TasksList.AlternationCount = taskCount; // keep in sync for correct AlternationIndex

            double margin = TaskButtonLeftMargin + TaskButtonRightMargin;
            ButtonsPerRow = Math.Max(1, (int)Math.Ceiling((double)taskCount / rows));
            double maxWidth = TasksList.ActualWidth / ButtonsPerRow;
            double defaultWidth = DefaultButtonWidth + margin;
            double minWidth = MinButtonWidth + margin;

            if (maxWidth > defaultWidth)
            {
                // Room to spare: keep the default width and leave the trailing gap.
                ExtraWidthCount = 0;
                ButtonWidth = defaultWidth;
                SetScrollable(false);
            }
            else if (maxWidth < minWidth)
            {
                // Not even the minimum width fits: let the row scroll, but never go
                // below the minimum (a button narrower than its icon/content clips it).
                ExtraWidthCount = 0;
                ButtonWidth = Math.Max(minWidth, Math.Ceiling(defaultWidth / 2));
                SetScrollable(true);
            }
            else
            {
                // Buttons are shrunk to fit a full row: spread the pixels lost to flooring
                // across the columns so the row fills the taskbar.
                double baseWidth = Math.Floor(maxWidth);
                ButtonWidth = baseWidth;
                ExtraWidthCount = (int)Math.Floor(TasksList.ActualWidth) - (int)baseWidth * ButtonsPerRow;
                SetScrollable(false);
            }
        }

        private void SetScrollable(bool canScroll)
        {
            if (canScroll == isScrollable) return;

            if (canScroll)
            {
                TasksScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            else
            {
                TasksScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            }

            isScrollable = canScroll;
        }

        private void TasksScrollViewer_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (!isScrollable && Settings.Instance.TaskWheelAction == TaskWheelActionOption.DoNothing)
            {
                e.Handled = true;
            }
        }
    }
}