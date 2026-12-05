using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VidLingo
{
// History of the video files opened in VidLingo: open one again, remove a single entry,
// or clear the whole list.
public class RecentForm : Window
{
    readonly Settings _set;
    readonly Action<string> _open;
    readonly ListBox _list = new ListBox();

    static Brush B(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

    public RecentForm(Settings set, Action<string> open)
    {
        _set = set; _open = open;
        Title = "Recent videos";
        Width = 640; Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = B("#171A24");
        Foreground = B("#E6E8F5");
        FontFamily = new FontFamily("Segoe UI");

        var grid = new Grid { Margin = new Thickness(14) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new TextBlock { Text = "Recent videos", FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) };
        Grid.SetRow(head, 0);
        grid.Children.Add(head);

        _list.Background = B("#1E2230");
        _list.Foreground = B("#E6E8F5");
        _list.BorderThickness = new Thickness(0);
        _list.FontSize = 14;
        _list.MouseDoubleClick += (s, a) => OpenSelected();
        _list.KeyDown += (s, a) => { if (a.Key == Key.Delete) RemoveSelected(); else if (a.Key == Key.Enter) OpenSelected(); };
        Grid.SetRow(_list, 1);
        grid.Children.Add(_list);

        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(Mk("Open", OpenSelected));
        row.Children.Add(Mk("Remove selected", RemoveSelected));
        row.Children.Add(Mk("Clear the whole list", ClearAll));
        row.Children.Add(Mk("Close", () => Close()));
        Grid.SetRow(row, 2);
        grid.Children.Add(row);

        Content = grid;
        Fill();
    }

    Button Mk(string text, Action click)
    {
        var b = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(12, 5, 12, 5),
            Background = B("#2E3350"),
            Foreground = B("#E6E8F5"),
            BorderThickness = new Thickness(0)
        };
        b.Click += (s, a) => click();
        return b;
    }

    void Fill()
    {
        _list.Items.Clear();
        foreach (var f in _set.Recent.ToList())
        {
            bool here = File.Exists(f);
            var it = new ListBoxItem
            {
                Tag = f,
                Content = Path.GetFileName(f) + "     " + Path.GetDirectoryName(f) + (here ? "" : "     (file not found)"),
                ToolTip = f,
                Foreground = here ? B("#E6E8F5") : B("#8A93A8")
            };
            _list.Items.Add(it);
        }
        if (_list.Items.Count == 0)
            _list.Items.Add(new ListBoxItem { Content = "No videos opened yet.", IsEnabled = false, Foreground = B("#8A93A8") });
        else
            _list.SelectedIndex = 0;
    }

    void OpenSelected()
    {
        var it = _list.SelectedItem as ListBoxItem;
        var path = it != null ? it.Tag as string : null;
        if (string.IsNullOrEmpty(path)) return;
        if (!File.Exists(path)) { MessageBox.Show(this, "That file is no longer there:\r\n" + path, "Recent videos"); return; }
        Close();
        _open(path);
    }

    void RemoveSelected()
    {
        var it = _list.SelectedItem as ListBoxItem;
        var path = it != null ? it.Tag as string : null;
        if (string.IsNullOrEmpty(path)) return;
        _set.Recent.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        _set.Save();
        Fill();
    }

    void ClearAll()
    {
        if (_set.Recent.Count == 0) return;
        if (MessageBox.Show(this, "Remove all " + _set.Recent.Count + " entries from the recent list?\r\nThe video files themselves are not touched.", "Recent videos", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _set.Recent.Clear();
        _set.Save();
        Fill();
    }
}
}
