using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Helabill.App.Controls;
using Helabill.App.Services;
using Helabill.App.ViewModels;

namespace Helabill.App;

public partial class MainWindow : Window
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        StateChanged += (_, _) => UpdateMaximizedState();
        SourceInitialized += (_, _) => ApplyWindowsChrome();
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
    }

    private MainViewModel Vm => (MainViewModel)DataContext;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Vm.Dialogs.PropertyChanged += OnDialogsChanged;
        Vm.PropertyChanged += OnVmChanged;
        Services().GetService(typeof(ThemeService)).As<ThemeService>()!.ThemeChanged += (_, _) => ApplyWindowsChrome();
        await Vm.StartAsync();
        MoveNavIndicator(animate: false);
    }

    private static IServiceProvider Services() => App.Services!;

    // ---- window chrome -------------------------------------------------------------------------------------

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaximizedState()
    {
        // With a custom chrome, a maximized window overhangs the screen by the resize border.
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
        MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Restore" : "Maximize";
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Rounded corners on Windows 11 and a dark/light native frame to match the theme.</summary>
    private void ApplyWindowsChrome()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            var dark = Services().GetService(typeof(ThemeService)).As<ThemeService>()!.IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows: purely cosmetic.
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closeConfirmed) return;
        var page = Vm.Navigation.Current;
        if (page is null) return;
        e.Cancel = true;
        if (await page.CanNavigateAwayAsync())
        {
            _closeConfirmed = true;
            Close();
        }
    }

    private bool _closeConfirmed;

    // ---- sidebar indicator ---------------------------------------------------------------------------------

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() => MoveNavIndicator(animate: true), System.Windows.Threading.DispatcherPriority.Loaded);

    private void MoveNavIndicator(bool animate)
    {
        var duration = TimeSpan.FromMilliseconds(animate ? 280 : 0);
        if (NavList.SelectedItem is null || NavList.ItemContainerGenerator.ContainerFromItem(NavList.SelectedItem) is not FrameworkElement container)
        {
            NavIndicator.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)));
            return;
        }

        var top = container.TransformToAncestor(NavHost).Transform(new Point(0, 0)).Y;
        var target = top + (container.ActualHeight - NavIndicator.Height) / 2;
        NavIndicator.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));

        // Slide with a slight stretch for a smooth, physical feel.
        NavIndicatorTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(target, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        if (animate)
        {
            var stretch = new DoubleAnimationUsingKeyFrames { Duration = duration };
            stretch.KeyFrames.Add(new EasingDoubleKeyFrame(26, KeyTime.FromPercent(0.45)));
            stretch.KeyFrames.Add(new EasingDoubleKeyFrame(18, KeyTime.FromPercent(1)));
            NavIndicator.BeginAnimation(HeightProperty, stretch);
        }
    }

    // ---- business popup ------------------------------------------------------------------------------------

    private void BusinessItem_Click(object sender, RoutedEventArgs e) => BusinessToggle.IsChecked = false;

    private void BusinessPopup_Closed(object? sender, EventArgs e) => BusinessToggle.IsChecked = false;

    // ---- new menu ------------------------------------------------------------------------------------------

    private void NewButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = NewButton.ContextMenu!;
        menu.PlacementTarget = NewButton;
        menu.Placement = PlacementMode.Bottom;
        menu.HorizontalOffset = -8;
        menu.VerticalOffset = 2;
        menu.DataContext = DataContext;
        menu.IsOpen = true;
    }

    // ---- search --------------------------------------------------------------------------------------------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && Vm.Dialogs.Active is { } dialog)
        {
            dialog.Close(false);
            e.Handled = true;
        }
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when SearchResultsList.Items.Count > 0:
                Vm.IsSearchOpen = true;
                SearchResultsList.SelectedIndex = 0;
                (SearchResultsList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                e.Handled = true;
                break;
            case Key.Enter when SearchResultsList.Items.Count > 0:
                Vm.OpenSearchResultCommand.Execute(SearchResultsList.Items[0]);
                e.Handled = true;
                break;
            case Key.Escape:
                Vm.SearchText = "";
                Vm.IsSearchOpen = false;
                Keyboard.ClearFocus();
                e.Handled = true;
                break;
        }
    }

    private void SearchResults_Click(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<ListBoxItem>() is { DataContext: SearchResult result })
            Vm.OpenSearchResultCommand.Execute(result);
    }

    private void SearchResults_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SearchResultsList.SelectedItem is SearchResult result)
        {
            Vm.OpenSearchResultCommand.Execute(result);
            e.Handled = true;
        }
    }

    // ---- overlays ------------------------------------------------------------------------------------------

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsBusy))
            FadeOverlay(BusyOverlay, Vm.IsBusy);
    }

    private void OnDialogsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DialogService.Active)) return;
        var show = Vm.Dialogs.Active is not null;
        FadeOverlay(DialogOverlay, show);
        if (!show) return;

        var scale = (ScaleTransform)DialogCard.RenderTransform;
        var grow = new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

        // Focus the first input in the dialog for keyboard users.
        Dispatcher.BeginInvoke(() =>
        {
            var first = DialogCard.FindDescendant<TextBox>();
            if (first is not null) { first.Focus(); first.SelectAll(); }
            else DialogCard.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private static void FadeOverlay(UIElement overlay, bool show)
    {
        if (show)
        {
            overlay.Visibility = Visibility.Visible;
            overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = Ease });
        }
        else
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
            fade.Completed += (_, _) =>
            {
                if (overlay.Opacity == 0) overlay.Visibility = Visibility.Collapsed;
            };
            overlay.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void DialogScrim_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Clicking outside a dialog does nothing on purpose (avoids losing typed input); give a subtle nudge.
        Motion.Pop(DialogCard);
    }
}

internal static class TreeExtensions
{
    public static T? As<T>(this object? o) where T : class => o as T;

    public static T? FindAncestor<T>(this DependencyObject d) where T : DependencyObject
    {
        var current = d;
        while (current is not null)
        {
            if (current is T match) return match;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    public static T? FindDescendant<T>(this DependencyObject d) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(d);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is T match && (child is not UIElement ui || ui.IsVisible)) return match;
            if (child.FindDescendant<T>() is { } found) return found;
        }
        return null;
    }
}
