using System.Windows;
using System.Windows.Controls;
using Sezryn.Analysis;
using Sezryn.Analysis.Sql;
using Sezryn.Editor;

namespace Sezryn;

/// <summary>SQL sənədləri üçün alət zolağı: qoşulma, baza seçimi, icra və dayandırma.</summary>
public sealed partial class MainWindow
{
    readonly StackPanel _sqlBar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Button _connect = new() { Padding = new Thickness(11, 5, 11, 5), Focusable = false, MaxWidth = 260 };
    readonly ComboBox _databases = new() { Width = 160, Margin = new Thickness(5, 0, 0, 0), ToolTip = "Baza" };
    bool _switching;

    public ResultsPanel Results { get; private set; } = null!;

    void BuildSqlBar(Panel bar)
    {
        _sqlBar.Children.Add(_connect);
        _sqlBar.Children.Add(_databases);
        bar.Children.Add(_sqlBar);
        _connect.Click += async (_, _) => await ConnectSql(Current);
        _databases.SelectionChanged += async (_, _) =>
        {
            if (_switching || Current.Sql is not { } session || _databases.SelectedItem is not string name || name == session.Profile.Database) return;
            Tell($"{name} bazasının sxemi oxunur…", Theme.Muted);
            try { await session.ChangeDatabase(name, CancellationToken.None); }
            catch (Exception e) when (e is Microsoft.Data.SqlClient.SqlException or InvalidOperationException) { Tell("Baza dəyişmədi: " + e.Message, Theme.Error); }
            ShowSqlBar();
            Schedule();
        };
    }

    void ShowSqlBar()
    {
        var sql = Current.Language == Lang.Sql;
        _sqlBar.Visibility = sql ? Visibility.Visible : Visibility.Collapsed;
        if (!sql) return;

        var session = Current.Sql;
        _connect.Content = session == null ? "🔌 Serverə qoşul" : "🔌 " + session.Profile.Server;
        _connect.ToolTip = session == null ? "SQL Server bağlantısı" : $"{session.Profile.Title}\nDəyişmək üçün basın";
        _switching = true;
        _databases.Items.Clear();
        if (session != null)
        {
            foreach (var name in session.Databases) _databases.Items.Add(name);
            _databases.SelectedItem = session.Profile.Database;
        }
        _databases.IsEnabled = session != null;
        _switching = false;
    }

    async Task<bool> ConnectSql(Document doc)
    {
        var dialog = new ConnectionDialog(doc.Sql?.Profile.Copy()) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Session == null) return false;
        doc.Sql?.Dispose();
        doc.Sql = dialog.Session;
        if (doc.Sql.SchemaError != null) Tell("Sxem oxunmadı (tamamlama məhdud olacaq): " + doc.Sql.SchemaError, Theme.Warning);
        ShowSqlBar();
        Schedule();
        await Task.CompletedTask;
        return true;
    }

}
