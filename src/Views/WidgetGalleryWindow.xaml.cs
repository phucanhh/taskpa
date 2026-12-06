using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Taskpa.Models;

namespace Taskpa.Views;

public partial class WidgetGalleryWindow : Window
{
    private readonly AppSettings _settings;
    private string _selectedCategory = "All Widgets";
    private string _searchQuery = "";

    private static readonly SolidColorBrush SidebarSelectedBg;
    private static readonly SolidColorBrush SidebarHoverBg;
    private static readonly SolidColorBrush CardIdleBg;
    private static readonly SolidColorBrush CardActiveBg;
    private static readonly SolidColorBrush CardIdleBorder;
    private static readonly SolidColorBrush CardActiveBorder;
    private static readonly SolidColorBrush PreviewSurfaceBg;

    static WidgetGalleryWindow()
    {
        SidebarSelectedBg = new SolidColorBrush(Color.FromRgb(37, 99, 235)); SidebarSelectedBg.Freeze();
        SidebarHoverBg = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)); SidebarHoverBg.Freeze();
        CardIdleBg = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)); CardIdleBg.Freeze();
        CardActiveBg = new SolidColorBrush(Color.FromArgb(34, 56, 189, 248)); CardActiveBg.Freeze();
        CardIdleBorder = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)); CardIdleBorder.Freeze();
        CardActiveBorder = new SolidColorBrush(Color.FromArgb(210, 56, 189, 248)); CardActiveBorder.Freeze();
        PreviewSurfaceBg = new SolidColorBrush(Color.FromArgb(140, 15, 19, 28)); PreviewSurfaceBg.Freeze();
    }

    public WidgetGalleryWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        _settings.SettingsChanged += OnSettingsChanged;

        RebuildCategories();
        RebuildWidgetCards();

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Hide();
        };
        Closed += (_, _) => _settings.SettingsChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged()
    {
        Dispatcher.BeginInvoke(RebuildWidgetCards);
    }

    private void RebuildCategories()
    {
        CategoryListPanel.Children.Clear();
        foreach (string cat in DockWidgetCatalog.Categories)
        {
            bool isSelected = string.Equals(cat, _selectedCategory, StringComparison.OrdinalIgnoreCase);
            var btn = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 2, 0, 2),
                Cursor = Cursors.Hand,
                Background = isSelected ? SidebarSelectedBg : Brushes.Transparent
            };

            var tb = new TextBlock
            {
                Text = cat,
                Foreground = isSelected ? Brushes.White : new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                FontSize = 12.5,
                FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal
            };
            btn.Child = tb;

            string captured = cat;
            btn.MouseEnter += (_, _) =>
            {
                if (!string.Equals(captured, _selectedCategory, StringComparison.OrdinalIgnoreCase))
                    btn.Background = SidebarHoverBg;
            };
            btn.MouseLeave += (_, _) =>
            {
                if (!string.Equals(captured, _selectedCategory, StringComparison.OrdinalIgnoreCase))
                    btn.Background = Brushes.Transparent;
            };
            btn.MouseLeftButtonUp += (_, _) =>
            {
                _selectedCategory = captured;
                CategoryHeaderText.Text = captured;
                RebuildCategories();
                RebuildWidgetCards();
            };

            CategoryListPanel.Children.Add(btn);
        }
    }

    private void RebuildWidgetCards()
    {
        WidgetCardsPanel.Children.Clear();
        var activeSet = new HashSet<string>(_settings.DockWidgets ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

        var filtered = DockWidgetCatalog.All.Where(w =>
            (string.Equals(_selectedCategory, "All Widgets", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(w.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(_searchQuery) ||
             w.Title.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
             w.Description.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
             w.Category.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        TotalCountText.Text = filtered.Count.ToString();
        ActiveCountText.Text = $"{activeSet.Count} in bar";

        foreach (var def in filtered)
        {
            bool isActive = activeSet.Contains(def.Id);
            WidgetCardsPanel.Children.Add(CreateWidgetCard(def, isActive));
        }
    }

    private UIElement CreateWidgetCard(DockWidgetDefinition def, bool isActive)
    {
        var accent = (Color)ColorConverter.ConvertFromString(def.AccentHex);
        var accentBrush = new SolidColorBrush(accent);

        var card = new Border
        {
            Width = 250,
            Margin = new Thickness(6),
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(14),
            Background = isActive ? CardActiveBg : CardIdleBg,
            BorderBrush = isActive ? CardActiveBorder : CardIdleBorder,
            BorderThickness = new Thickness(isActive ? 1.5 : 1),
            Cursor = Cursors.Hand
        };

        var stack = new StackPanel();

        var previewPill = new Border
        {
            Height = 52,
            CornerRadius = new CornerRadius(11),
            Background = PreviewSurfaceBg,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 0, 10)
        };

        var previewGrid = new Grid();
        var leftPreview = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        leftPreview.Children.Add(new TextBlock
        {
            Text = def.PreviewSubtext.ToUpperInvariant(),
            Foreground = accentBrush,
            FontSize = 9,
            FontWeight = FontWeights.Bold
        });
        leftPreview.Children.Add(new TextBlock
        {
            Text = def.PreviewValue,
            Foreground = Brushes.White,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 1, 0, 0)
        });
        previewGrid.Children.Add(leftPreview);

        var statusBadge = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 3, 8, 3),
            Background = isActive
                ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255))
        };
        statusBadge.Child = new TextBlock
        {
            Text = isActive ? "✓ In Bar" : "+ Add",
            Foreground = Brushes.White,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold
        };
        previewGrid.Children.Add(statusBadge);
        previewPill.Child = previewGrid;

        var titleText = new TextBlock
        {
            Text = def.Title,
            Foreground = Brushes.White,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold
        };
        var descText = new TextBlock
        {
            Text = def.Description,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        };

        stack.Children.Add(previewPill);
        stack.Children.Add(titleText);
        stack.Children.Add(descText);
        card.Child = stack;

        card.MouseLeftButtonUp += (_, _) =>
        {
            _settings.DockWidgets ??= new List<string>();
            if (_settings.DockWidgets.Any(id => string.Equals(id, def.Id, StringComparison.OrdinalIgnoreCase)))
                _settings.DockWidgets.RemoveAll(id => string.Equals(id, def.Id, StringComparison.OrdinalIgnoreCase));
            else
                _settings.DockWidgets.Add(def.Id);

            _settings.Save();
        };

        return card;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchQuery = SearchBox.Text?.Trim() ?? "";
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(_searchQuery) ? Visibility.Visible : Visibility.Collapsed;
        RebuildWidgetCards();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Hide();
}
