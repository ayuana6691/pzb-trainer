using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PBZTrainer.Models;
using PBZTrainer.Services;

namespace PBZTrainer.Views;

public partial class MainWindow
{
    private sealed record Section(string Label, string Icon, params string[] Tags);
    private static readonly Section[] Sections =
    {
        new("常用面板", "\uE80F", "home"),
        new("功能库", "\uECA5", "cat:全部"),
        new("存档管理", "\uE74E", "backups"),
        new("首领练习", "\uE916", "practice"),
        new("物品与背包", "\uE7BF", "add", "inv", "resource"),
        new("探索与地图", "\uE707", "explore", "map", "minimap", "esp"),
        new("角色养成", "\uE77B", "attribute", "appearance", "model"),
        new("怪物与招式", "\uE945", "spawn", "skill", "chain", "bossmove"),
        new("任务与收集", "\uE9D5", "quest", "achievement", "completion"),
        new("摄影与面板", "\uE722", "photo"),
        new("快捷键", "\uE765", "hotkeys"),
        new("设置与诊断", "\uE713", "updates", "diagnostics")
    };

    private readonly Dictionary<Section, Button> _sectionButtons = new();
    private readonly Dictionary<Section, string> _lastPage = new();
    private readonly List<string> _backStack = new();
    private readonly Dictionary<string, Button> _categoryButtons = new();
    private bool _hasPage, _navigatingBack;
    private static Section OwnerOf(string tag) => Sections.First(s => s.Tags.Contains(IsFeatureTab(tag) ? "cat:全部" : tag));

    private static TextBlock Glyph(string glyph, double size = 16)
    {
        var icon = Ui.Text(glyph, size, "SubText");
        icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
        return icon;
    }

    private void BuildNav()
    {
        VersionText.Text = "修改器   v" + ReleaseService.Current;
        NavPanel.Children.Clear();
        _sectionButtons.Clear();
        foreach (var section in Sections)
        {
            string label = section.Tags[0] switch { "home" => "工作区", "add" => "游戏工具", "photo" => "偏好与设置", _ => null };
            if (label != null)
            {
                var header = Ui.Sub(label);
                header.Margin = new Thickness(12, 15, 0, 6);
                NavPanel.Children.Add(header);
            }
            var icon = Glyph(section.Icon);
            var text = Ui.Text(section.Label, 13.5);
            var content = Ui.Row(12, icon, text);
            var btn = Ui.Button("", () => SelectTab(_lastPage.GetValueOrDefault(section, section.Tags[0])), "Btn", 37);
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            btn.Content = content;
            btn.Margin = new Thickness(0,0,0,1);
            btn.ToolTip = string.Join("  /  ", NavItems.Where(x => section.Tags.Contains(x.Tag)).Select(x => x.Label));
            System.Windows.Automation.AutomationProperties.SetName(btn, section.Label);
            _sectionButtons.Add(section, btn);
            NavPanel.Children.Add(btn);
        }
        FitSidebar(null, null);
        Categories.Children.Clear();
        _categoryButtons.Clear();
        foreach (var category in FeatureCategories.Select(x => x.Name).Prepend("全部"))
        {
            string tag = "cat:" + category;
            var b = Ui.Button(category, () => SelectTab(tag), "Btn", 30, fontSize:12.5);
            b.Padding = new Thickness(7,0,7,0);
            b.Margin = new Thickness(0,0,4,5);
            _categoryButtons.Add(tag, b);
            Categories.Children.Add(b);
        }
    }

    private void Shell_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        bool compact = args.NewSize.Height < 685;
        Shell.Resources["ControlRowHeight"] = compact ? 42d : 64d;
        Shell.Resources["ControlRowDetails"] = compact ? Visibility.Collapsed : Visibility.Visible;
        FitSidebar(sender, args);
    }

    private void FitSidebar(object sender, SizeChangedEventArgs args)
    {
        double available = Shell.ActualHeight - 96;
        double height = available <= 0 ? 37 : Math.Clamp(Math.Floor((available - 138) / Sections.Length), 28, 38);
        foreach (var b in _sectionButtons.Values) if (b.Height != height) b.Height = height;
    }

    private static IEnumerable<(string Tag, string Label, string Hint)> NavItems => NavModel.SelectMany(g => g.Items);

    private void ApplyNavHighlight()
    {
        var current = OwnerOf(_tab);
        foreach (var (section, button) in _sectionButtons)
        {
            bool active = section == current;
            button.Background = active ? Ui.Brush("Chip") : Brushes.Transparent;
            var panel = (StackPanel)button.Content;
            ((TextBlock)panel.Children[0]).Foreground = Ui.Brush(active ? "ControlFocus" : "SubText");
            var title = (TextBlock)panel.Children[1];
            title.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            title.Foreground = Ui.Brush(active ? "Text" : "SubText");
        }
        SubNav.Children.Clear();
        SubNav.Visibility = current.Tags.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (current.Tags.Length > 1)
            foreach (string tag in current.Tags)
            {
                var entry = NavItems.First(p => p.Tag == tag);
                var b = Ui.Button(entry.Label, () => SelectTab(tag), tag == _tab ? "AccentBtn" : "Btn", 32, fontSize:13);
                b.Margin = new Thickness(0,0,5,4);
                b.ToolTip = entry.Hint;
                SubNav.Children.Add(b);
            }
        HighlightCategory();
    }

    private void HighlightCategory()
    {
        foreach (var (tag,b) in _categoryButtons)
        {
            bool selected = tag == _tab;
            b.Background = selected ? Ui.Brush("Accent") : Brushes.Transparent;
            b.Foreground = Ui.Brush(selected ? "AccentText" : "SubText");
        }
    }

    private void SelectTab(string tag)
    {
        if (_hasPage && tag != _tab && !_navigatingBack)
        {
            if (_backStack.Count == 32) _backStack.RemoveAt(0);
            _backStack.Add(_tab);
        }
        bool switchingCategories = IsFeatureTab(_tab) && IsFeatureTab(tag);
        _hasPage = true;
        _tab = tag;
        var section = OwnerOf(tag);
        _lastPage[section] = tag;
        if (_sectionButtons.Count == 0) BuildNav();
        ApplyNavHighlight();
        var entry = _sectionButtons[section];
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => entry.BringIntoView()));
        if (IsFeatureTab(tag))
        {
            FeatureHost.Visibility = Visibility.Visible;
            PageHost.Visibility = Visibility.Collapsed;
            PageHost.Content = null;
            if (!switchingCategories)
                OnlyEnabledFilter.IsChecked = StarFilter.IsChecked = false;
            if (SearchBox.Text.Length > 0) SearchBox.Clear();
            else ApplyFilter();
        }
        else
        {
            FeatureHost.Visibility = Visibility.Collapsed;
            PageHost.Content = GetView(tag);
            PageHost.Visibility = Visibility.Visible;
            if (tag == "hotkeys") _hotkeyView?.Refresh();
            if (tag == "home") { RefreshFavorites(); _nextProgress = DateTime.MinValue; }
            RefreshAssistant();
        }
        FooterShortcutHint.Text = ActiveSearchBox == null ? "Ctrl+K  全局搜索" : "Ctrl+F  页内搜索";
        ScheduleSave();
    }

    private void GoBack()
    {
        if (_backStack.Count == 0) return;
        string tag = _backStack[^1];
        _backStack.RemoveAt(_backStack.Count-1);
        _navigatingBack = true;
        try { SelectTab(tag); }
        finally { _navigatingBack = false; }
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e) { SearchBox.Clear(); SearchBox.Focus(); }
    private void BindKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FeatureVm vm }) BeginHotkeyCapture(vm, null);
    }
    private void Status_Click(object sender, RoutedEventArgs e) => SelectTab("diagnostics");
    private void OpenFinder_Click(object sender, RoutedEventArgs e) => OpenFinder();
    private void FinderBackdrop_Click(object sender, MouseButtonEventArgs e) => CloseFinder();
    private sealed record Match(string Tag, string Title, string Group, string Hint, FeatureVm Feature = null);
    private IInputElement _previousFocus;

    private void OpenFinder()
    {
        if (_hotkeys.Suspended || HotkeyLayer.IsVisible) return;
        _previousFocus = Keyboard.FocusedElement;
        FinderLayer.Visibility = Visibility.Visible;
        _hotkeys.Suspended = true;
        FinderInput.Clear();
        RefreshFinder();
        FinderInput.Focus();
    }

    private void CloseFinder()
    {
        FinderLayer.Visibility = Visibility.Collapsed;
        _hotkeys.Suspended = false;
        if (_previousFocus is UIElement element && element.IsVisible) element.Focus();
        _previousFocus = null;
    }

    private void FinderInput_Changed(object sender, TextChangedEventArgs e) => RefreshFinder();

    private void RefreshFinder()
    {
        if (FinderResults == null) return;
        string query = FinderInput.Text.Trim();
        var pages = NavItems.Select(p => new Match(p.Tag, p.Label, OwnerOf(p.Tag).Label, p.Hint + " " + p.Tag));
        var features = _all.Select(v => new Match("cat:" + v.Page, v.Title, v.Page, v.Id + " " + v.Description + " " + v.Hotkey, v));
        var results = pages.Concat(features).Where(x => (x.Title + " " + x.Group + " " + x.Hint).Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Title.Equals(query, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x => x.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x => x.Feature?.IsFavorite == true).ToList();
        FinderResults.ItemsSource = results;
        FinderResults.SelectedIndex = results.Count == 0 ? -1 : 0;
        FinderEmpty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (results.Count > 0) FinderResults.ScrollIntoView(results[0]);
    }

    private void FinderResults_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(FinderResults, d) is ListBoxItem row)
        {
            FinderResults.SelectedItem = row.DataContext;
            JumpToResult();
            e.Handled = true;
        }
    }

    private void JumpToResult()
    {
        if (FinderResults.SelectedItem is not Match selected) return;
        CloseFinder();
        if (IsFeatureTab(selected.Tag)) OnlyEnabledFilter.IsChecked = StarFilter.IsChecked = false;
        SelectTab(selected.Tag);
        if (selected.Feature != null)
        {
            SearchBox.Text = selected.Title;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
    }

    private bool FinderKey(Key key, ModifierKeys mods)
    {
        if (FinderLayer.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape || key == Key.K && mods == ModifierKeys.Control) CloseFinder();
            else if (key == Key.Enter) JumpToResult();
            else if (key is Key.Down or Key.Up)
            {
                if (FinderResults.Items.Count > 0)
                {
                    FinderResults.SelectedIndex = Math.Clamp(FinderResults.SelectedIndex + (key == Key.Down ? 1 : -1),0,FinderResults.Items.Count - 1);
                    FinderResults.ScrollIntoView(FinderResults.SelectedItem);
                }
            }
            else return false;
            return true;
        }
        if (_hotkeys.Suspended) return false;
        if (mods == ModifierKeys.Control && (key == Key.K || key == Key.F && ActiveSearchBox == null))
        { OpenFinder(); return true; }
        if (key == Key.Left && mods == ModifierKeys.Alt) { GoBack(); return true; }
        return false;
    }
}
