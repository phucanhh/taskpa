using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Taskpa.Native;
using Taskpa.Services;

namespace Taskpa.Views;

public partial class ClipboardWindow : Window
{
    private readonly ClipboardService _clipboardService;

    public ClipboardWindow(ClipboardService clipboardService)
    {
        InitializeComponent();
        _clipboardService = clipboardService;

        ClipboardListBox.ItemsSource = _clipboardService.History;
        _clipboardService.ItemAdded += item => Dispatcher.Invoke(RefreshList);

        Loaded += ClipboardWindow_Loaded;
    }

    private void ClipboardWindow_Loaded(object sender, RoutedEventArgs e)
    {
        UpdatePosition();

        var helper = new WindowInteropHelper(this);
        Win32.MakeToolWindow(helper.Handle, noActivate: true);
        Win32.EnableMicaOrAcrylic(helper.Handle, acrylic: true);
    }

    public void ToggleVisibility()
    {
        if (Visibility == Visibility.Visible)
        {
            Hide();
        }
        else
        {
            UpdatePosition();
            RefreshList();
            Show();
            Activate();
            SearchBox.Focus();
        }
    }

    private void UpdatePosition()
    {
        double screenWidth = SystemParameters.PrimaryScreenWidth;
        double screenHeight = SystemParameters.PrimaryScreenHeight;

        Left = screenWidth - Width - 30;
        Top = screenHeight - Height - 85;
    }

    private void RefreshList()
    {
        string query = SearchBox.Text.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(query))
        {
            ClipboardListBox.ItemsSource = _clipboardService.History;
        }
        else
        {
            var filtered = _clipboardService.History.Where(x => x.Content.ToLowerInvariant().Contains(query)).ToList();
            ClipboardListBox.ItemsSource = filtered;
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshList();
    }

    private void ClipboardListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ClipboardListBox.SelectedItem is ClipboardItem item)
        {
            _clipboardService.CopyToClipboard(item);
            Hide();
            ClipboardListBox.SelectedItem = null;
        }
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is ClipboardItem item)
        {
            _clipboardService.TogglePin(item);
            RefreshList();
        }
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        var unpinned = _clipboardService.History.Where(x => !x.IsPinned).ToList();
        foreach (var item in unpinned)
        {
            _clipboardService.History.Remove(item);
        }
        RefreshList();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}
