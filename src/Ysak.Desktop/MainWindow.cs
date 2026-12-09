using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;

namespace Ysak.Desktop;

internal sealed class MainWindow : Form
{
    private readonly Uri home;
    private readonly WebView2 view = new() { Dock = DockStyle.Fill };
    private bool choosingPath;


    public MainWindow(Uri home)
    {
        this.home = home;
        Text = "YSAK";
        var windowIcon = new Icon(typeof(MainWindow), "ysak.ico");
        Icon = windowIcon;
        Disposed += (_, _) => windowIcon.Dispose();
        StartPosition = FormStartPosition.CenterScreen;
        var workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        var desired = LogicalToDeviceUnits(new Size(1060, 720));
        ClientSize = new Size(Math.Min(desired.Width, workArea.Width * 9 / 10),
            Math.Min(desired.Height, workArea.Height * 9 / 10));
        MinimumSize = new Size(500, 360);
        Controls.Add(view);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "YSAK", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (IsDisposed || Disposing) return;
            await view.EnsureCoreWebView2Async(environment);
            if (IsDisposed || Disposing) return;
            var browser = view.CoreWebView2;
            browser.Settings.IsStatusBarEnabled = false;
            browser.Settings.UserAgent += " " + Ysak.Web.SolutionWebHost.DesktopAgentToken;
            browser.NavigationStarting += OnNavigationStarting;
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.DocumentTitleChanged += (_, _) => Text = browser.DocumentTitle;
            view.Source = home;
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing) return;
            MessageBox.Show(this, ex.Message, "WebView2", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) || !home.IsBaseOf(uri))
        {
            args.Cancel = true;
            return;
        }
        if (uri.AbsolutePath is not ("/pick/folder" or "/pick/solution")) return;
        args.Cancel = true;
        if (!args.IsUserInitiated || choosingPath) return;
        choosingPath = true;
        // A modal Windows dialog must start after the WebView2 callback has returned.
        BeginInvoke(new Action(async () =>
        {
            try { await PickPathAsync(uri.AbsolutePath == "/pick/folder"); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show(this, ex.Message, "YSAK", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { choosingPath = false; }
        }));
    }

    private async Task PickPathAsync(bool folder)
    {
        var page = view.Source;
        if (page is null || !home.IsBaseOf(page) || page.AbsolutePath is not ("/solutions" or "/solutions/new" or "/solutions/create" or "/solutions/project" or "/solutions/open" or "/projects/materials")) return;
        var browser = view.CoreWebView2;
        var current = JsonSerializer.Deserialize<string>(await browser.ExecuteScriptAsync("document.getElementById('folder')?.value ?? ''"));
        if (IsDisposed || Disposing || view.Source != page) return;
        string? initial = Directory.Exists(current) ? current : Path.GetDirectoryName(current);
        bool russian = await browser.ExecuteScriptAsync("document.documentElement.lang === 'ru'") == "true";
        if (IsDisposed || Disposing || view.Source != page) return;
        string selected;
        if (folder)
        {
            using var dialog = new FolderBrowserDialog { Description = page.AbsolutePath == "/projects/materials"
                    ? (russian ? "Выберите папку материалов" : "Choose a materials folder")
                    : (russian ? "Выберите родительскую папку решения" : "Choose the parent folder for the solution"),
                UseDescriptionForTitle = true, InitialDirectory = initial ?? "" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            selected = dialog.SelectedPath;
        }
        else
        {
            using var dialog = new OpenFileDialog { Title = russian ? "Открыть решение YSAK" : "Open a YSAK solution",
                Filter = russian ? "Решения YSAK (*.yaskx)|*.yaskx" : "YSAK solutions (*.yaskx)|*.yaskx",
                CheckFileExists = true, RestoreDirectory = true, InitialDirectory = initial ?? "" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            selected = dialog.FileName;
        }
        if (view.Source != page) return;
        string field = folder ? "folder" : "file";
        string submit = folder ? "" : "input.form.requestSubmit();";
        await browser.ExecuteScriptAsync($"(() => {{ const input = document.getElementById('{field}'); input.value = {JsonSerializer.Serialize(selected)}; {submit} }})()");
    }
}
