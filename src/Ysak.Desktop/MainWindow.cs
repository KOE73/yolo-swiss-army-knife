using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Ysak.Desktop;

internal sealed class MainWindow : Form
{
    private readonly Uri home;
    private readonly WebView2 view = new() { Dock = DockStyle.Fill };

    public MainWindow(Uri home)
    {
        this.home = home;
        Text = "YSAK";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1060, 720);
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
            browser.NavigationStarting += (_, args) =>
                args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) ||
                    uri.GetLeftPart(UriPartial.Authority) != home.GetLeftPart(UriPartial.Authority);
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.DocumentTitleChanged += (_, _) => Text = browser.DocumentTitle;
            view.Source = home;
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing) return;
            MessageBox.Show(this, ex.Message, "Ошибка WebView2", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }
}
