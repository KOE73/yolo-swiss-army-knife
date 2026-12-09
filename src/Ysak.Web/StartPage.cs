using static Ysak.Web.WebText;
using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Workspaces;

namespace Ysak.Web;

internal static class StartPage
{
    public const string SearchScript = """
        const search = document.querySelector('#search');
        const groups = document.querySelectorAll('.list details');
        search.addEventListener('input', () => {
            const query = search.value.trim().toLocaleLowerCase();
            let count = 0;
            for (const group of groups) {
                let matches = 0;
                for (const row of group.querySelectorAll('form')) {
                    row.hidden = !row.elements.file.value.toLocaleLowerCase().includes(query);
                    if (!row.hidden) matches++;
                }
                if (query && !group.dataset.searching) {
                    group.dataset.searching = group.open ? 'open' : 'closed';
                    group.open = true;
                } else if (!query && group.dataset.searching) {
                    group.open = group.dataset.searching === 'open';
                    delete group.dataset.searching;
                }
                group.hidden = !matches;
                count += matches;
            }
            document.querySelector('#no-match').hidden = !(query && !count && groups.length);
        });
        """;

    public static string Render(RecentSolution[] entries, bool nativeDialogs)
    {
        var html = new StringBuilder(WebShell.Begin(T("Solutions · YSAK", "Решения · YSAK")));
        html.Append($"""
            <script defer src="/ui/recent.js"></script><main class="workspace-page launch"><div class="page-header"><h1>{T("Get started", "Начать работу")}</h1></div>
            <div class="workspace-columns"><section class="recent" aria-label="{T("Recent solutions", "Недавние решения")}">
            <label class="search"><input id="search" type="search" aria-label="{T("Search recent solutions", "Поиск в недавних решениях")}" placeholder="{T("Search recent solutions", "Поиск в недавних решениях")}">{WebShell.Icon("search")}</label>
            <div class="list workspace-pane"><p id="no-match" class="empty" hidden>{T("No matches.", "Совпадений нет.")}</p>
            """);
        if (entries.Length == 0) html.Append($"<p class='empty'>{T("No recent solutions.", "Пока нет недавних решений.")}</p>");
        var today = DateTime.Today;
        var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        string Period(RecentSolution item)
        {
            var date = item.Opened.LocalDateTime.Date;
            if (date == today) return T("Today", "Сегодня");
            if (date >= monday) return T("This week", "На этой неделе");
            if (date >= new DateTime(today.Year, today.Month, 1)) return T("This month", "В этом месяце");
            return T("Earlier", "Ранее");
        }
        foreach (var group in entries.OrderByDescending(item => item.Opened).GroupBy(Period))
        {
            html.Append($"<details open><summary>{group.Key}</summary>");
            foreach (var item in group)
            {
                var file = WebUtility.HtmlEncode(item.File);
                var name = WebUtility.HtmlEncode(Path.GetFileName(item.File));
                var folder = WebUtility.HtmlEncode(Path.GetDirectoryName(item.File));
                var date = item.Opened.LocalDateTime.ToString(T("yyyy-MM-dd HH:mm", "dd.MM.yyyy HH:mm"), CultureInfo.InvariantCulture);
                html.Append($"<form method='post' action='/solutions/open'><input type='hidden' name='file' value='{file}'><button class='item' data-tooltip='{file}'>{WebShell.Icon("file-text")}<span><span class='title'>{name}</span><span class='path'>{folder}</span></span><time>{date}</time></button></form>");
            }
            html.Append("</details>");
        }
        var open = nativeDialogs ? "/pick/solution" : "/solutions/open";
        return html.Append($"""
            </div></section><nav class="recent-nav" aria-label="{T("Solution actions", "Действия с решением")}"><a href="/solutions/new">{WebShell.Icon("folder-plus")}{T("Create a project or solution…", "Создать проект или решение…")}</a>
            <a href="{open}">{WebShell.Icon("folder-open")}{T("Open a solution…", "Открыть решение…")}</a></nav><form method="post" action="/solutions/open" hidden>
            <input id="file" name="file" type="hidden"></form></div></main></body></html>
            """).ToString();
    }
}
