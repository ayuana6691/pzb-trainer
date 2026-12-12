using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace PBZTrainer.Views
{
    /// <summary>让目录和操作区域始终并排。窄窗口先收起重复的分类列，分类仍显示在详情中。</summary>
    internal sealed class ListDetailGrid : Grid
    {
        public ListDetailGrid(FrameworkElement list, FrameworkElement detail, double preferredDetailWidth)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(57, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(43, GridUnitType.Star), MinWidth = 284, MaxWidth = preferredDetailWidth
            });
            SetColumn(detail, 1);
            detail.Margin = new Thickness(12, 0, 0, 0);
            Children.Add(list);
            Children.Add(detail);
        }

        public static Border BuildList(ListView list, TextBlock empty, bool showCategory, string stateHeader)
        {
            var columns = new GridView { AllowsColumnReorder = false };
            GridViewColumn Column(string title, string property)
            {
                if (string.IsNullOrEmpty(title)) return null;
                var column = new GridViewColumn { Header = title, DisplayMemberBinding = new Binding(property) };
                columns.Columns.Add(column);
                return column;
            }
            var name = Column("名称", nameof(CatalogRow.Name));
            var category = Column(showCategory ? "分类" : null, nameof(CatalogRow.Category));
            var state = Column(stateHeader, nameof(CatalogRow.StateColumn));
            list.SizeChanged += (_, _) =>
            {
                double width = Math.Max(0, list.ActualWidth - 20);
                double statusWidth = state == null ? 0 : Math.Clamp(width * .24, 86, 126);
                double categoryWidth = category == null || width - statusWidth < 285 ? 0 : Math.Min(124, width * .26);
                if (category != null) category.Width = categoryWidth;
                if (state != null) state.Width = statusWidth;
                name.Width = Math.Max(0, width - categoryWidth - statusWidth);
            };
            list.View = columns;
            list.SelectionMode = SelectionMode.Single;
            Ui.StyleTable(list, nameof(CatalogRow.Name));
            return Ui.Panel(new Grid { Children = { list, empty } }, new Thickness(0));
        }

        public static Border BuildDetail(StackPanel content, TextBox log, ListView list)
        {
            var scroller = new ScrollViewer
            {
                Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            list.SelectionChanged += (_, _) => scroller.ScrollToTop();
            var body = new DockPanel();
            var history = Ui.Col(6, Ui.Sub("操作记录"), log);
            DockPanel.SetDock(history, Dock.Bottom);
            history.Margin = new Thickness(0, 10, 0, 0);
            body.SizeChanged += (_, _) => log.Height = Math.Clamp(body.ActualHeight * .18, 54, 120);
            body.Children.Add(history);
            body.Children.Add(scroller);
            return Ui.Panel(body, new Thickness(12));
        }
    }

    /// <summary>目录页共用筛选。Enter 只把焦点移到结果，执行操作必须明确点击。</summary>
    internal sealed class CatalogToolbar : Grid
    {
        private readonly TextBox _search;
        private readonly Button _category;
        private readonly Button _reset;
        private readonly Action _filter;
        private readonly ContextMenu _menu = Ui.DropMenu();
        public string Category { get; private set; }

        public CatalogToolbar(string title, string hint, TextBlock count, TextBox search, ListView list,
            Action filter, Action reload)
        {
            _search = search;
            _filter = filter;
            Margin = new Thickness(0, 0, 0, 12);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new DockPanel();
            var label = Ui.Text(title, 19, "Text", true);
            label.Margin = new Thickness(0, 0, 12, 0);
            count.Margin = new Thickness(12, 0, 0, 0);
            count.MaxWidth = 210;
            count.SetBinding(ToolTipProperty, new Binding(nameof(count.Text)) { Source = count });
            DockPanel.SetDock(count, Dock.Right);
            header.Children.Add(count);
            header.Children.Add(label);
            header.Children.Add(Ui.Sub(hint, 12, wrap:true));
            Children.Add(header);

            var tools = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            SetRow(tools, 1);
            _category = Ui.Button("全部分类  ▾", () => _menu.IsOpen = true, height:32);
            _category.Visibility = Visibility.Collapsed;
            _category.Margin = new Thickness(0, 0, 8, 0);
            _category.MaxWidth = 156;
            _menu.Placement = PlacementMode.Bottom;
            _menu.PlacementTarget = _category;
            _reset = Ui.Button("重置", Reset, height:32);
            _reset.IsEnabled = false;
            _reset.ToolTip = "清空搜索并显示全部分类";
            var refresh = Ui.Button("刷新", reload, height:32);
            foreach (var action in new[] { refresh, _reset })
            {
                DockPanel.SetDock(action, Dock.Right);
                action.Margin = new Thickness(8, 0, 0, 0);
                tools.Children.Add(action);
            }
            tools.Children.Add(_category);
            search.Width = double.NaN;
            search.Height = 32;
            search.ToolTip = "Ctrl+F 搜索，Esc 清空，Enter 选中第一项";
            AutomationProperties.SetName(search, "搜索" + title);
            tools.Children.Add(Ui.SearchHost(search, "搜索名称、分类或代号"));
            Children.Add(tools);

            search.TextChanged += (_, _) => Changed();
            search.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Down) || Keyboard.Modifiers != ModifierKeys.None || list.Items.Count == 0) return;
                e.Handled = true;
                list.SelectedIndex = 0;
                list.ScrollIntoView(list.SelectedItem);
                list.UpdateLayout();
                (list.ItemContainerGenerator.ContainerFromIndex(0) as ListViewItem)?.Focus();
            };
        }

        public void SetCategories(List<CatalogRow> rows)
        {
            _menu.Items.Clear();
            var groups = rows.Where(r => !string.IsNullOrWhiteSpace(r.Category)).GroupBy(r => r.Category).OrderBy(g => g.Key).ToList();
            bool canFilter = groups.Count > 1 || groups.Count == 1 && groups[0].Count() < rows.Count;
            if (!canFilter || !groups.Any(g => g.Key == Category)) Category = null;
            _category.Visibility = canFilter ? Visibility.Visible : Visibility.Collapsed;
            void Add(string name, int total)
            {
                var entry = new MenuItem { Header = name ?? "全部分类", InputGestureText = total.ToString(), Tag = name };
                entry.Click += (_, _) => { Category = name; Changed(); };
                _menu.Items.Add(entry);
            }
            Add(null, rows.Count);
            foreach (var group in groups) Add(group.Key, group.Count());
            UpdateIndicators();
        }

        private void Reset()
        {
            Category = null;
            if (_search.Text.Length > 0) _search.Clear();
            else Changed();
            _search.Focus();
        }

        private void Changed()
        {
            UpdateIndicators();
            _filter();
        }

        private void UpdateIndicators()
        {
            _reset.IsEnabled = _search.Text.Length > 0 || Category != null;
            _category.Content = (Category ?? "全部分类") + "  ▾";
            _category.ToolTip = Category ?? "按分类筛选";
            foreach (MenuItem item in _menu.Items) item.IsChecked = (string)item.Tag == Category;
        }
    }
}
