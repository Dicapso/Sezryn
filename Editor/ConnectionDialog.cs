using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Sezryn.Analysis.Sql;

namespace Sezryn.Editor;

/// <summary>SQL Server bağlantısı. Parol yalnız istifadəçi istəsə, Windows DPAPI ilə şifrələnib saxlanır.</summary>
public sealed class ConnectionDialog : Window
{
    readonly ComboBox _server = new() { IsEditable = true, Height = 28 };
    readonly ComboBox _auth = new() { Height = 28 };
    readonly TextBox _user = Field();
    readonly PasswordBox _password = new() { Height = 28, Padding = new Thickness(4, 3, 4, 3), Background = Theme.Back, Foreground = Theme.Text, CaretBrush = Theme.Accent, BorderBrush = Theme.Line };
    readonly CheckBox _remember = Check("Parolu bu kompüterdə şifrəli saxla");
    readonly CheckBox _encrypt = Check("Bağlantını şifrələ (tövsiyə olunur)");
    readonly CheckBox _trust = Check("Server sertifikatına yoxlamadan etibar et");
    readonly ComboBox _database = new() { IsEditable = true, Height = 28 };
    readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), MinHeight = 36 };
    readonly Button _connect;
    readonly List<SqlProfile> _saved = SqlProfiles.Load();
    CancellationTokenSource? _work;

    public SqlSession? Session { get; private set; }

    public ConnectionDialog(SqlProfile? current)
    {
        Title = "SQL Server-ə qoşul";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Theme.Panel;
        Resources.MergedDictionaries.Add(Theme.LoadStyles());
        SourceInitialized += (_, _) => Theme.DarkTitleBar(this);

        foreach (var p in _saved) _server.Items.Add(p.Server);
        var localDb = SqlSession.LocalDb();
        if (localDb != null && !_saved.Any(p => p.Server.Equals(localDb, StringComparison.OrdinalIgnoreCase))) _server.Items.Add(localDb);
        _auth.Items.Add("Windows hesabı");
        _auth.Items.Add("SQL Server login");

        var grid = new Grid { Margin = new Thickness(18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var row = 0;
        void Line(string label, UIElement field)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = new TextBlock { Text = label, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            if (field is FrameworkElement f) f.Margin = new Thickness(0, 4, 0, 4);
            grid.Children.Add(text);
            grid.Children.Add(field);
            row++;
        }
        Line("Server", _server);
        Line("Giriş", _auth);
        Line("İstifadəçi", _user);
        Line("Parol", _password);
        Line("", _remember);
        Line("", _encrypt);
        Line("", _trust);
        Line("Baza", _database);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button Make(string text, bool primary)
        {
            var b = new Button
            {
                Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(6, 0, 0, 0),
                Background = primary ? Theme.Primary : Theme.Button, Foreground = primary ? Theme.OnPrimary : Theme.Text,
            };
            buttons.Children.Add(b);
            return b;
        }
        var test = Make("Yoxla və bazaları gətir", false);
        _connect = Make("Qoşul", true);
        var cancel = Make("Ləğv", false);
        _connect.IsDefault = true;
        cancel.IsCancel = true;

        var hint = new TextBlock
        {
            Text = "Yerli server üçün: localhost, .\\SQLEXPRESS və ya (localdb)\\MSSQLLocalDB. Öz-imzalı sertifikatda (adətən yerli server) sonuncu qutunu işarələyin.",
            TextWrapping = TextWrapping.Wrap, Foreground = Theme.Muted, FontSize = 11.5,
        };
        var stack = new StackPanel();
        stack.Children.Add(grid);
        var lower = new StackPanel { Margin = new Thickness(18, 0, 18, 18) };
        lower.Children.Add(hint);
        lower.Children.Add(_info);
        lower.Children.Add(buttons);
        stack.Children.Add(lower);
        Content = stack;

        _auth.SelectionChanged += (_, _) => Toggle();
        _server.SelectionChanged += (_, _) =>
        {
            if (_server.SelectedIndex >= 0 && _server.SelectedIndex < _saved.Count) Fill(_saved[_server.SelectedIndex]);
            else if (_server.SelectedItem is string local && local.StartsWith("(localdb)"))
                Fill(new SqlProfile { Server = local, Auth = SqlAuth.Windows, Encrypt = true, TrustCertificate = true });
        };
        test.Click += async (_, _) => await TestConnection();
        _connect.Click += async (_, _) => await Connect();
        cancel.Click += (_, _) => { _work?.Cancel(); DialogResult = false; };
        Closing += (_, _) => _work?.Cancel();

        Fill(current ?? _saved.FirstOrDefault()
             ?? (localDb != null ? new SqlProfile { Server = localDb, TrustCertificate = true } : new SqlProfile { Server = "localhost" }));
        Loaded += (_, _) => _server.Focus();
    }

    void Fill(SqlProfile p)
    {
        _server.Text = p.Server;
        _auth.SelectedIndex = (int)p.Auth;
        _user.Text = p.User;
        _password.Password = p.Password.Length > 0 ? p.Password : SqlProfiles.Unprotect(p);
        _remember.IsChecked = p.SavedPassword != null;
        _encrypt.IsChecked = p.Encrypt;
        _trust.IsChecked = p.TrustCertificate;
        _database.Text = p.Database;
        Toggle();
    }

    void Toggle()
    {
        var sql = _auth.SelectedIndex == 1;
        _user.IsEnabled = _password.IsEnabled = _remember.IsEnabled = sql;
    }

    SqlProfile Read() => new()
    {
        Server = _server.Text.Trim(),
        Auth = (SqlAuth)Math.Max(0, _auth.SelectedIndex),
        User = _user.Text.Trim(),
        Password = _password.Password,
        Encrypt = _encrypt.IsChecked == true,
        TrustCertificate = _trust.IsChecked == true,
        Database = _database.Text.Trim(),
    };

    async Task TestConnection()
    {
        var profile = Read();
        if (!Valid(profile)) return;
        Say("Yoxlanılır…", Theme.Muted);
        _work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var names = await SqlSession.Test(profile, _work.Token);
            var keep = _database.Text;
            _database.Items.Clear();
            foreach (var n in names) _database.Items.Add(n);
            _database.Text = keep;
            Say($"✓ Qoşuldu. {names.Count} baza əlçatandır.", Theme.Good);
        }
        catch (Exception e) when (e is Microsoft.Data.SqlClient.SqlException or OperationCanceledException or InvalidOperationException or ArgumentException)
        {
            Say(Explain(e), Theme.Error);
        }
    }

    async Task Connect()
    {
        var profile = Read();
        if (!Valid(profile)) return;
        _connect.IsEnabled = false;
        Say("Qoşulur və bazanın sxemi oxunur…", Theme.Muted);
        _work = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            var session = new SqlSession(profile);
            await session.Connect(_work.Token);
            SqlProfiles.Save(profile, _remember.IsChecked == true);
            Session = session;
            DialogResult = true;
        }
        catch (Exception e) when (e is Microsoft.Data.SqlClient.SqlException or OperationCanceledException or InvalidOperationException or ArgumentException)
        {
            Say(Explain(e), Theme.Error);
            _connect.IsEnabled = true;
        }
    }

    bool Valid(SqlProfile p)
    {
        if (p.Server.Length == 0) { Say("Server adını yazın", Theme.Warning); return false; }
        if (p.Auth == SqlAuth.SqlServer && p.User.Length == 0) { Say("İstifadəçi adını yazın", Theme.Warning); return false; }
        return true;
    }

    static string Explain(Exception e)
    {
        var message = e is OperationCanceledException ? "Vaxt bitdi: server cavab vermədi" : e.Message;
        if (message.Contains("certificate", StringComparison.OrdinalIgnoreCase) || message.Contains("sertifikat", StringComparison.OrdinalIgnoreCase))
            return message + "\nServerin sertifikatı etibarlı deyil. Yerli serverdirsə “sertifikata etibar et” qutusunu işarələyin.";
        if (message.Contains("network-related", StringComparison.OrdinalIgnoreCase) || message.Contains("error: 26", StringComparison.OrdinalIgnoreCase) || message.Contains("error: 40", StringComparison.OrdinalIgnoreCase))
            return message + "\nServer tapılmadı: adı, instansiyanı (məs. .\\SQLEXPRESS) və SQL Server xidmətinin işlədiyini yoxlayın.";
        if (message.Contains("Login failed", StringComparison.OrdinalIgnoreCase))
            return message + "\nİstifadəçi adı və ya parol səhvdir, ya da serverdə SQL Server girişi söndürülüb.";
        return message;
    }

    void Say(string text, Brush color)
    {
        _info.Text = text;
        _info.Foreground = color;
    }

    static TextBox Field() => new() { Height = 28, Padding = new Thickness(4, 3, 4, 3), Background = Theme.Back, Foreground = Theme.Text, CaretBrush = Theme.Accent, BorderBrush = Theme.Line };
    static CheckBox Check(string text) => new() { Content = text, Foreground = Theme.Text };
}
