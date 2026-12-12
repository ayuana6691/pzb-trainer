using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PBZTrainer.Views
{
    /// <summary>代码构建界面用的小工具，避免为每个页面写一份 XAML。</summary>
    internal static class Ui
    {
        public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
        public static Style Style(string key) => (Style)Application.Current.Resources[key];

        public static ContextMenu DropMenu() => new() { Style = Style("DropMenu") };

        public static void StyleTable(ListView list, string tooltipProperty)
        {
            list.SetResourceReference(Control.BackgroundProperty, "Card");
            list.SetResourceReference(Control.ForegroundProperty, "Text");
            list.BorderThickness = new Thickness(0);
            list.FontSize = 13;
            list.Margin = new Thickness(6);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            list.Resources[typeof(GridViewColumnHeader)] = Style("GridViewHeader");
            var row = new Style(typeof(ListViewItem), Style("GridViewRow"));
            row.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(tooltipProperty)));
            list.ItemContainerStyle = row;
        }

        public static TextBlock Text(string text, double size = 12.5, string colorKey = "Text", bool bold = false, bool wrap = false)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = Brush(colorKey),
                TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
            if (bold) tb.FontWeight = FontWeights.SemiBold;
            return tb;
        }

        public static TextBlock Sub(string text, double size = 11.5, bool wrap = false) => Text(text, size, "SubText", false, wrap);

        /// <summary>状态/计数文字：warn=true 用告警色（错误、需先连接等），否则用次要色。</summary>
        public static void SetCount(TextBlock label, string text, bool warn = false)
        {
            label.Text = text;
            label.Foreground = Brush(warn ? "Warn" : "SubText");
        }

        /// <summary>列表空状态：居中一行灰字，叠在列表上。</summary>
        public static TextBlock EmptyHint(string text) => new TextBlock
        {
            Text = text,
            Style = Style("Sub"),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };

        /// <summary>放大镜图标（矢量，不依赖 emoji 字体回退）。</summary>
        public static FrameworkElement Magnifier(string color = "#6E6673")
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(color);
            var grid = new Grid
            {
                Width = 14, Height = 14,
                HorizontalAlignment = HorizontalAlignment.Left,
                IsHitTestVisible = false
            };
            grid.Children.Add(new Ellipse
            {
                Width = 9.5, Height = 9.5, Stroke = brush, StrokeThickness = 1.4,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            });
            grid.Children.Add(new Path
            {
                Data = Geometry.Parse("M 9.4,9.4 L 13.4,13.4"),
                Stroke = brush, StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            });
            return grid;
        }

        /// <summary>只有未聚焦的空输入框才显示占位文字。</summary>
        public static void BindPlaceholder(TextBox box, TextBlock label)
        {
            // WPF 文本视图在边框和 Padding 内侧另留 2 DIP。
            label.Margin = new Thickness(box.BorderThickness.Left + box.Padding.Left + 2, 0, box.Padding.Right, 0);
            label.IsHitTestVisible = false;
            void Update() => label.Visibility = !box.IsKeyboardFocusWithin && box.Text.Length == 0
                ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += (_, _) => Update();
            box.IsKeyboardFocusWithinChanged += (_, _) => Update();
            Update();
        }

        /// <summary>把搜索框包成「图标 + 输入框 + 占位文字」，保留原有宽度。</summary>
        public static Grid SearchHost(TextBox box, string hint)
        {
            double width = box.Width;
            box.Width = double.NaN;
            box.Padding = new Thickness(26, 3, 8, 3);
            FrameworkElement icon = Magnifier();
            icon.Margin = new Thickness(9, 0, 0, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            TextBlock label = Sub(hint);
            BindPlaceholder(box, label);
            var grid = new Grid { Width = width };
            grid.Children.Add(box);
            grid.Children.Add(icon);
            grid.Children.Add(label);
            return grid;
        }

        public static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is T typed) return typed;
                T found = Find<T>(child);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>让「名称」列吃掉列表剩余宽度：固定列宽的总和比容器窄时，右侧会露出一条空表头。</summary>
        public static void FitNameColumn(ListView list, GridViewColumn name, double otherColumns)
        {
            // 这些列表的列数固定、名称列自动适配，不该出现横向滚动条（出现就说明列宽算大了一点点）
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);

            void Update()
            {
                if (list.ActualWidth <= 0) return;
                // 竖向滚动条可能出现也可能不出现（数据加载前后会变），按「一定在」预留
                double width = list.ActualWidth - otherColumns - 16;
                if (width > 120) name.Width = width;
            }
            list.SizeChanged += (_, __) => Update();
            list.Loaded += (_, __) => Update();
        }

        public static Button Button(string content, Action click, string styleKey = "Ghost", double height = 28, double width = double.NaN, double fontSize = 12)
        {
            var b = new Button
            {
                Content = content,
                Style = Style(styleKey),
                Height = height,
                FontSize = fontSize,
                Padding = new Thickness(12, 0, 12, 0)
            };
            if (!double.IsNaN(width)) b.Width = width;
            b.Click += (_, __) => click?.Invoke();
            return b;
        }

        public static ToggleButton Switch(bool isOn, Action<bool> changed = null)
        {
            var t = new ToggleButton { Style = Style("Switch"), IsChecked = isOn };
            if (changed != null) t.Click += (_, __) => changed(t.IsChecked == true);
            return t;
        }

        public static ToggleButton Chip(string text, bool isOn, Action<bool> changed = null, double fontSize = 12)
        {
            var t = new ToggleButton
            {
                Content = text,
                Style = Style("ChipStyle"),
                IsChecked = isOn,
                FontSize = fontSize,
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 7, 0)
            };
            if (changed != null) t.Click += (_, __) => changed(t.IsChecked == true);
            return t;
        }

        public static TextBox Input(string text, double width = 90, double height = 28)
            => new TextBox { Text = text, Style = Style("ValueBox"), Width = width, Height = height };

        public static StackPanel Row(double gap = 8, params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var it in items)
            {
                if (it is FrameworkElement fe) fe.Margin = new Thickness(0, 0, gap, 0);
                sp.Children.Add(it);
            }
            return sp;
        }

        public static StackPanel Col(double gap = 6, params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Vertical };
            foreach (var it in items)
            {
                if (it is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 0, gap);
                sp.Children.Add(it);
            }
            return sp;
        }

        public static Border Panel(UIElement child, Thickness? padding = null, string bgKey = "Card")
        {
            var panel = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = padding ?? new Thickness(14, 12, 14, 12),
                Child = child
            };
            panel.SetResourceReference(Border.BackgroundProperty, bgKey);
            panel.SetResourceReference(Border.BorderBrushProperty, "Border");
            return panel;
        }

        public static Border Scroller(UIElement child)
        {
            return new Border { Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = child } };
        }

        public static void Log(TextBox box, string line)
        {
            string stamp = DateTime.Now.ToString("HH:mm:ss");
            box.AppendText($"[{stamp}] {line}{Environment.NewLine}");
            box.ScrollToEnd();
        }

        public static TextBox LogBox(double height = 96)
        {
            var tb = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Brush("Chip"),
                Foreground = Brush("SubText"),
                BorderThickness = new Thickness(1),
                BorderBrush = Brush("Border"),
                FontSize = 11.5,
                Height = height,
                Padding = new Thickness(8, 6, 8, 6)
            };
            return tb;
        }

        public static string Str(this System.Text.Json.Nodes.JsonNode n)
        {
            if (n == null) return null;
            try { return n.GetValue<string>(); } catch { }
            try { return n.ToJsonString(); } catch { return null; }
        }

        /// <summary>按字段名取字符串：node.Str("message")。</summary>
        public static string Str(this System.Text.Json.Nodes.JsonNode n, string key)
        {
            if (n is System.Text.Json.Nodes.JsonObject o && key != null && o.TryGetPropertyValue(key, out var v))
                return v.Str();
            return null;
        }

        /// <summary>按字段名取数字。</summary>
        public static double Num(this System.Text.Json.Nodes.JsonNode n, string key)
        {
            if (n is System.Text.Json.Nodes.JsonObject o && key != null && o.TryGetPropertyValue(key, out var v))
                return v.Num();
            return 0;
        }

        /// <summary>按字段名取布尔。</summary>
        public static bool Flag(this System.Text.Json.Nodes.JsonNode n, string key, bool def = false)
        {
            if (n is System.Text.Json.Nodes.JsonObject o && key != null && o.TryGetPropertyValue(key, out var v))
                return v.Flag(def);
            return def;
        }

        public static double Num(this System.Text.Json.Nodes.JsonNode n, double def = 0)
        {
            if (n == null) return def;
            try { return n.GetValue<double>(); } catch { }
            try { return n.GetValue<int>(); } catch { }
            try { return double.TryParse(n.ToJsonString(), out var d) ? d : def; } catch { return def; }
        }

        public static bool Flag(this System.Text.Json.Nodes.JsonNode n, bool def = false)
        {
            if (n == null) return def;
            try { return n.GetValue<bool>(); } catch { }
            try { return n.GetValue<int>() != 0; } catch { return def; }
        }

        public static void Cursor(FrameworkElement e) => e.Cursor = Cursors.Hand;
    }
}
