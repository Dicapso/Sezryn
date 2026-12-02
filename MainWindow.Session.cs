using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Sezryn.Analysis;
using Sezryn.Editor;

namespace Sezryn;

/// <summary>Sessiyanın bərpası, son fayllar və parametrlər.</summary>
public sealed partial class MainWindow
{
    void BackupLater()
    {
        if (!Session.Owned || !IsLoaded) return;
        _backup.Stop();
        _backup.Start();
    }

    /// <param name="clean">true: normal bağlanma; saxlanmamış mətn yazılmır (istifadəçi artıq "saxla/saxlama" seçib).</param>
    void SaveSession(bool clean)
    {
        if (!Session.Owned) return;
        var tabs = Documents
            .Where(d => d.FilePath != null || (!clean && d.Dirty))
            .Select(d => new SessionTab(d.FilePath, !clean && d.Dirty ? d.Text : null, (int)d.Language,
                d.Editor.Box.CaretIndex, d.Editor.Box.VerticalOffset, d.Notebook, d == Current))
            .ToList();
        Session.Save(new SessionState(clean, tabs));
    }

    void RestoreSession()
    {
        if (Session.Load() is not { } state) return;
        // ayar söndürülübsə də çöküşdən sonra saxlanmamış mətn itməsin
        var tabs = Settings.Current.RestoreSession ? state.Tabs : state.Tabs.Where(t => t.Text != null).ToList();
        if (tabs.Count == 0) return;

        var blank = Documents.Count == 1 && Current is { FilePath: null, Text.Length: 0 } ? Current : null;
        Document? active = null;
        var recovered = new List<string>();
        var missing = new List<string>();
        foreach (var tab in tabs)
        {
            try
            {
                Document doc;
                if (tab.Path != null && File.Exists(tab.Path)) doc = Document.Open(tab.Path);
                else if (tab.Text != null) doc = new Document();
                else
                {
                    if (tab.Path != null) missing.Add(Path.GetFileName(tab.Path));
                    continue;
                }
                if (Enum.IsDefined(typeof(Lang), tab.Language) && (Lang)tab.Language != doc.Language) doc.Language = (Lang)tab.Language;
                if (tab.Text != null && tab.Text != doc.Text)
                {
                    doc.Editor.Box.Text = tab.Text;   // fayl diskdəki kimi qalır, tab saxlanmamış görünür
                    recovered.Add(doc.Name);
                }
                Insert(doc);
                doc.Editor.Box.CaretIndex = Math.Clamp(tab.Caret, 0, doc.Text.Length);
                var box = doc.Editor.Box;
                Dispatcher.BeginInvoke(() => box.ScrollToVerticalOffset(tab.Scroll), DispatcherPriority.Loaded);
                if (tab.Notebook) SetNotebook(doc, true);
                if (tab.Active) active = doc;
            }
            catch (Exception e)
            {
                Log.Error(e, "Sessiya tabı açılmadı: " + tab.Path);
                if (tab.Path != null) missing.Add(Path.GetFileName(tab.Path));
            }
        }
        if (blank != null && Documents.Count > 1) CloseTab(blank);
        Select(active ?? Current);

        var notes = new List<string>();
        if (recovered.Count > 0 && !state.Clean)
            notes.Add($"Proqram əvvəlki dəfə düzgün bağlanmayıb. Saxlanmamış dəyişikliklər bərpa olundu: {string.Join(", ", recovered)}. Diskdəki fayllar dəyişməyib, saxlamaq üçün Ctrl+S.");
        if (missing.Count > 0) notes.Add("Əvvəlki sessiyadan tapılmayan fayl: " + string.Join(", ", missing));
        if (notes.Count > 0) Notify(string.Join("  ", notes));
    }

    /// <summary>Tabların altında bağlana bilən bildiriş zolağı (status sətri analizlə tez yenilənir).</summary>
    public string? Notice => _notice.Visibility == Visibility.Visible ? _noticeText.Text : null;

    void Notify(string text)
    {
        _noticeText.Text = text;
        _notice.Visibility = Visibility.Visible;
    }

    Border BuildNotice()
    {
        var close = new Button
        {
            Content = "✕", Focusable = false, Padding = new Thickness(8, 0, 8, 0), Background = System.Windows.Media.Brushes.Transparent,
            Foreground = Theme.Text, BorderThickness = new Thickness(0), ToolTip = "Bağla", VerticalAlignment = VerticalAlignment.Center,
        };
        close.Click += (_, _) => _notice.Visibility = Visibility.Collapsed;
        var row = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        _noticeText.TextWrapping = TextWrapping.Wrap;
        _noticeText.Foreground = Theme.Warning;
        _noticeText.Margin = new Thickness(10, 6, 6, 6);
        row.Children.Add(_noticeText);
        _notice.Child = row;
        _notice.Background = Theme.Button;
        _notice.Visibility = Visibility.Collapsed;
        return _notice;
    }

    void ShowRecent(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var path in Settings.Current.Recent)
        {
            var item = new MenuItem
            {
                // MenuItem "_" işarəsini qısa düymə sayır; TextBlock adı olduğu kimi göstərir
                Header = new TextBlock { Text = Path.GetFileName(path) },
                ToolTip = path,
                IsEnabled = File.Exists(path),
            };
            if (Documents.Any(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase))) item.IsChecked = true;
            item.Click += (_, _) => Open(path);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Siyahı boşdur", IsEnabled = false });
        else
        {
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Siyahını təmizlə" };
            clear.Click += (_, _) =>
            {
                Settings.Current.Recent.Clear();
                Settings.Save();
            };
            menu.Items.Add(clear);
        }
        menu.IsOpen = true;
    }

    void OpenSettings()
    {
        Editor.ClosePopups();
        var dialog = new SettingsDialog { Owner = this };
        _asking = true;
        try
        {
            if (dialog.ShowDialog() == true) Tell("Parametrlər yadda saxlanıldı", Theme.Good);
        }
        finally { _asking = false; }
    }
}
