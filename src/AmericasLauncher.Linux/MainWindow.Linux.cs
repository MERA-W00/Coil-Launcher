// SPDX-License-Identifier: GPL-2.0-only
using Avalonia.VisualTree;
using AmericasLauncher.Models;

namespace AmericasLauncher;

// Linux-only MainWindow parts: the window chrome WPF's WindowChrome gives, and WPF event semantics.
public partial class MainWindow
{
    private RunnerProfile? _dragProfile;
    private Point _dragStartPoint;
    private Control? _dragVisual;
    private bool _isDraggingRunner;

    private void ScrollSettingsToCard(Control card)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (card == LaunchOptionsCard)
                SettingsView.Offset = new Vector(0, 0);
            else if (SettingsView.Content is Visual content && card.TranslatePoint(new Point(0, 0), content) is { } pt)
                SettingsView.Offset = new Vector(SettingsView.Offset.X, Math.Max(0, pt.Y - 8));
            else
                card.BringIntoView();
            LaunchOptionsNameBox?.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void AttachRunnerDragReorder()
    {
        RunnerBox.AddHandler(InputElement.PointerPressedEvent, RunnerBox_PointerPressed, RoutingStrategies.Tunnel);
        RunnerBox.AddHandler(InputElement.PointerMovedEvent, RunnerBox_PointerMoved, RoutingStrategies.Tunnel);
        RunnerBox.AddHandler(InputElement.PointerReleasedEvent, RunnerBox_PointerReleased, RoutingStrategies.Tunnel);
        RunnerBox.PointerCaptureLost += (_, _) => EndRunnerDrag();
    }

    private void RunnerBox_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(RunnerBox).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (item?.DataContext is not RunnerProfile profile) return;

        _dragProfile = profile;
        _dragStartPoint = e.GetPosition(RunnerBox);
        _dragVisual = item;
        _isDraggingRunner = false;
    }

    private void RunnerBox_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragProfile == null) return;
        if (!e.GetCurrentPoint(RunnerBox).Properties.IsLeftButtonPressed)
        {
            EndRunnerDrag();
            return;
        }

        var pos = e.GetPosition(RunnerBox);
        if (!_isDraggingRunner)
        {
            var dx = pos.X - _dragStartPoint.X;
            var dy = pos.Y - _dragStartPoint.Y;
            if (dx * dx + dy * dy < 64) return;   // 8px drag threshold so normal clicks still select
            _isDraggingRunner = true;
            if (_dragVisual != null) _dragVisual.Opacity = 0.55;
        }

        var hitItem = RunnerBox.GetVisualsAt(pos)
            .Select(v => v.FindAncestorOfType<ListBoxItem>(includeSelf: true))
            .FirstOrDefault(i => i?.DataContext is RunnerProfile);
        if (hitItem?.DataContext is not RunnerProfile target || ReferenceEquals(target, _dragProfile)) return;

        var from = _launchProfiles.IndexOf(_dragProfile);
        var to = _launchProfiles.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return;

        if (_dragVisual != null) _dragVisual.Opacity = 1.0;
        MoveLaunchRunner(from, to);
        _dragVisual = RunnerBox.ContainerFromIndex(to) as Control;
        if (_dragVisual != null) _dragVisual.Opacity = 0.55;
    }

    private void RunnerBox_PointerReleased(object? sender, PointerReleasedEventArgs e) => EndRunnerDrag();

    private void EndRunnerDrag()
    {
        if (_dragVisual != null) _dragVisual.Opacity = 1.0;
        _dragVisual = null;
        _dragProfile = null;
        _isDraggingRunner = false;
    }
    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1) BeginMoveDrag(e);
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void ResizeGrip_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (WindowState == WindowState.Normal && sender is Control { Tag: string edge } && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginResizeDrag(Enum.Parse<WindowEdge>(edge), e);
    }

    // WPF's Checked: Avalonia also raises this on uncheck, and before the group unchecks the previous page.
    private void Nav_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true } b)
            Dispatcher.UIThread.Post(() => { if (b.IsChecked == true) Nav_Checked(b, e); }, DispatcherPriority.Send);
    }

    // The Game Folder / Game Exe boxes take a typed or pasted path too, for when no file chooser opens.
    private void GamePathBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { GamePathBox_Commit(sender, e); e.Handled = true; }
        else if (e.Key == Key.Escape && sender is TextBox box)
        {
            box.Text = box == GameFolderBox ? _config.GameFolder : _config.GameExe;
            e.Handled = true;
        }
    }

    private void GamePathBox_Commit(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box) return;
        var isFolder = box == GameFolderBox;
        var current = isFolder ? _config.GameFolder : _config.GameExe;
        var text = (box.Text ?? "").Trim().Trim('"', '\'');
        if (text.StartsWith("file://", StringComparison.Ordinal)) text = Uri.UnescapeDataString(new Uri(text).LocalPath);
        if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal))
            text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + text[1..];
        if (text.Length > 0) text = Path.GetFullPath(text);
        if (isFolder && text.Length > 1) text = text.TrimEnd('/');
        if (text == current) { box.Text = current; return; }

        if (text.Length > 0 && !(isFolder ? Directory.Exists(text) : File.Exists(text)))
        {
            Log((isFolder ? "Game folder not found: " : "Game exe not found: ") + text);
            box.Text = current;
            return;
        }

        if (isFolder) _config.GameFolder = text;
        else
        {
            _config.GameExe = text;
            // Same convenience as the picker: no folder yet, use the exe's folder.
            if (text.Length > 0 && string.IsNullOrWhiteSpace(_config.GameFolder))
                GameFolderBox.Text = _config.GameFolder = Path.GetDirectoryName(text) ?? "";
        }
        box.Text = text;
        _configService.Save(_config);
        UpdateMissingPathsBanner();
    }

    // No WindowChrome overhang to pad when maximized.
    protected override void OnStateChanged()
    {
        RootGrid.Margin = default;
        ResizeGrips.IsVisible = WindowState == WindowState.Normal;
    }
}
