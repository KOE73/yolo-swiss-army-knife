using System.Net;

namespace Ysak.Web;

internal static class SolutionPage
{
    public static string NewFile(string folder, string name)
    {
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Укажите полный путь к папке.");
        if (name.EndsWith(".yaskx", StringComparison.OrdinalIgnoreCase)) name = name[..^6];
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith('.') ||
            name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Введите имя решения без пути и специальных символов.");
        return Path.Combine(folder, name, name + ".yaskx");
    }

    public static string Render(bool nativeDialogs, string name = "", string? folder = null, string file = "", string? action = null, string? error = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YSAK");
        string ErrorFor(string section) => error != null && action == section
            ? $"<details><summary>Ошибка</summary>{WebUtility.HtmlEncode(error)}</details>" : "";
        var folderPicker = nativeDialogs ? "<a class='picker' href='/pick/folder'>Выбрать папку…</a>" : "";
        var fileControls = nativeDialogs
            ? "<input type='hidden' id='file' name='file'><a class='picker' href='/pick/solution'>Открыть решение…</a>"
            : $"""
               <label for="file">Полный путь к файлу</label><input id="file" name="file" required placeholder="…/Мешки.yaskx" value="{WebUtility.HtmlEncode(file)}">
               <div class="actions"><button type="submit">Открыть решение</button></div>
               """;
        var form = action == "create" ? $$"""
            <section><h2>Новое решение</h2><form method="post" action="/solutions/create">
            <label for="name">Имя решения</label><input id="name" name="name" required placeholder="Мешки" value="{{WebUtility.HtmlEncode(name)}}">
            <label for="folder">Родительская папка</label><div class="path-field"><input id="folder" name="folder" required value="{{WebUtility.HtmlEncode(folder)}}">{{folderPicker}}</div>
            <span class="hint">В этой папке появится подпапка с именем решения и файлом .yaskx.</span>
            <div class="actions"><button type="submit">Создать решение</button>{{ErrorFor("create")}}</div></form></section>
            """ : $$"""
            <section><h2>Существующее решение</h2><form method="post" action="/solutions/open">
            {{fileControls}}{{ErrorFor("open")}}</form></section>
            """;
        return $$"""
            <!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Решения · YSAK</title><style>{{QueuePages.Style}}
            main.start{display:block;padding:8px;overflow:auto}.start section{max-width:650px;padding:10px 12px;margin-bottom:8px}
            .start h2{font-size:15px;margin:0 0 8px}.start form{display:grid;grid-template-columns:10em minmax(0,1fr);gap:5px 8px;align-items:center}
            .start input,.start button,.picker{font:inherit;color:var(--ink);background:var(--panel);border:1px solid var(--line);border-radius:3px;padding:3px 6px}
            .path-field{display:flex;align-items:center;gap:5px}.picker{white-space:nowrap;text-decoration:none;justify-self:start}
            .start input{width:100%;min-width:0}.start button{cursor:pointer}.actions,.hint{grid-column:2}.actions{display:flex;align-items:baseline;gap:10px;min-height:25px}
            .hint{font-size:12px}.actions details{color:var(--warn);overflow-wrap:anywhere}.actions summary{cursor:pointer}
            @media(max-width:510px){.start form{grid-template-columns:1fr}.actions,.hint{grid-column:1} }
            </style></head><body><header><strong>YSAK</strong><nav><a href="/solutions">К недавним решениям</a></nav></header><main class="start">
            {{form}}
            </main></body></html>
            """;
    }
}
