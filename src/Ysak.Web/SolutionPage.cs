using static Ysak.Web.WebText;
using System.Net;

namespace Ysak.Web;

internal static class SolutionPage
{
    public static string NewFile(string folder, string name)
    {
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException(T("Enter the full folder path.", "Укажите полный путь к папке."));
        if (name.EndsWith(".yaskx", StringComparison.OrdinalIgnoreCase)) name = name[..^6];
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith('.') ||
            name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException(T("Enter a solution name without a path or special characters.", "Введите имя решения без пути и специальных символов."));
        return Path.Combine(folder, name, name + ".yaskx");
    }

    public static string Render(bool nativeDialogs, string name = "", string? folder = null, string file = "", string? action = null, string? error = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YSAK");
        string ErrorFor(string section) => error != null && action == section
            ? $"<details><summary>{T("Error", "Ошибка")}</summary>{WebUtility.HtmlEncode(error)}</details>" : "";
        var folderPicker = nativeDialogs ? $"<a class='picker' href='/pick/folder'>{T("Choose folder…", "Выбрать папку…")}</a>" : "";
        var fileControls = nativeDialogs
            ? $"<input type='hidden' id='file' name='file'><a class='picker' href='/pick/solution'>{T("Open a solution…", "Открыть решение…")}</a>"
            : $"""
               <label for="file">{T("Full file path", "Полный путь к файлу")}</label><input id="file" name="file" required placeholder="…/solution.yaskx" value="{WebUtility.HtmlEncode(file)}">
               <div class="actions"><button type="submit">{T("Open solution", "Открыть решение")}</button></div>
               """;
        var form = action == "create" ? $$"""
            <section class="panel"><h2>{{T("New solution", "Новое решение")}}</h2><form method="post" action="/solutions/create">
            <label for="name">{{T("Solution name", "Имя решения")}}</label><input id="name" name="name" required value="{{WebUtility.HtmlEncode(name)}}">
            <label for="folder">{{T("Parent folder", "Родительская папка")}}</label><div class="path-field"><input id="folder" name="folder" required value="{{WebUtility.HtmlEncode(folder)}}">{{folderPicker}}</div>
            <span class="hint">{{T("A subfolder named after the solution will contain its .yaskx file.", "В этой папке появится подпапка с именем решения и файлом .yaskx.")}}</span>
            <div class="actions"><button type="submit">{{T("Create solution", "Создать решение")}}</button><a href="/solutions/new">{{T("Choose another template", "Выбрать другой шаблон")}}</a>{{ErrorFor("create")}}</div></form></section>
            """ : $$"""
            <section class="panel"><h2>{{T("Existing solution", "Существующее решение")}}</h2><form method="post" action="/solutions/open">
            {{fileControls}}{{ErrorFor("open")}}</form></section>
            """;
        return WebShell.Begin(T("Solutions · YSAK", "Решения · YSAK"), back: true) + $"<main class='start'>{form}</main></body></html>";
    }
}
