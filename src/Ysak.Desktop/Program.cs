using Ysak.Web;

namespace Ysak.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            if (args is [var path] && !path.StartsWith('-')) args = ["--solution", path];
            var server = SolutionWebHost.Create(args, "http://127.0.0.1:0");
            try
            {
                server.StartAsync().GetAwaiter().GetResult();
                using var window = new MainWindow(new Uri(server.Urls.Single()));
                Application.Run(window);
            }
            finally
            {
                try { server.StopAsync().GetAwaiter().GetResult(); }
                finally { server.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Ошибка запуска YSAK", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Environment.ExitCode = 1;
        }
    }
}
