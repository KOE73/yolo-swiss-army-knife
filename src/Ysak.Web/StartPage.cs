using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Workspaces;

namespace Ysak.Web;

internal static class StartPage
{
    private const string Css = """
        :root{color-scheme:light dark;--bg:#fafbfd;--ink:#232c34;--line:#dbe1e7;--field:#fff;--accent:#23628b;--hover:#e9eff5;--sub:#506170}
        @media(prefers-color-scheme:dark){:root{--bg:#22272c;--ink:#e7ecf1;--line:#414a53;--field:#2b3239;--accent:#94c7ef;--hover:#333d47;--sub:#bdc8d1}}
        *{box-sizing:border-box}body{margin:0;padding:18px 22px;height:100dvh;background:var(--bg);color:var(--ink);font:14px/1.35 'Segoe UI',sans-serif;display:flex;flex-direction:column}
        h1{margin:0 0 16px;font-size:26px;font-weight:600}h2{margin:0 0 12px;font-size:18px;font-weight:600}
        main{flex:1;min-height:0;display:grid;grid-template-columns:minmax(0,1fr) minmax(176px,22%);gap:24px}
        .recent{min-height:0;display:flex;flex-direction:column;gap:7px}.search{display:flex;align-items:center;gap:8px;border:1px solid var(--line);border-bottom:2px solid var(--accent);border-radius:4px;padding:4px 8px;background:var(--field)}
        input{min-width:0;flex:1;border:0;outline:0;background:transparent;color:var(--ink);font:inherit}.search:focus-within{outline:1px solid var(--accent)}
        .list{overflow:auto;flex:1;min-height:0;border:1px solid var(--line);padding:5px 0}.empty{padding:0 12px;color:var(--sub)}
        summary{cursor:pointer;font-weight:600;padding:5px 10px}.item{display:grid;grid-template-columns:20px minmax(0,1fr) 116px;align-items:center;gap:8px;width:100%;padding:5px 12px 5px 25px;text-align:left}
        button,a{font:inherit;color:inherit;border:0;background:transparent;text-decoration:none;cursor:pointer}.item:hover,nav a:hover{background:var(--hover)}:focus-visible{outline:2px solid var(--accent);outline-offset:-2px}
        .title,.path{display:block;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.path,time{font-size:12px;color:var(--sub)}time{text-align:right;font-variant-numeric:tabular-nums}
        svg{width:19px;height:19px;fill:none;stroke:currentColor;stroke-width:1.65;stroke-linecap:round;stroke-linejoin:round;color:var(--accent);flex:none}
        nav{display:flex;flex-direction:column;align-self:start;gap:2px}nav a{display:flex;align-items:center;white-space:nowrap;gap:9px;padding:7px 4px}
        @media(max-width:650px){body{padding:12px}main{grid-template-columns:minmax(0,1fr) max-content;gap:8px}.item{padding:4px 8px;grid-template-columns:minmax(0,1fr) 105px;gap:5px}.item svg{display:none}}
        """;

    private static string Icon(string shapes) => $"<svg aria-hidden='true' viewBox='0 0 24 24'>{shapes}</svg>";
    private static readonly string FileIcon = Icon("<path d='M6 3h8l4 4v14H6z M14 3v5h4'/>");
    private static readonly string NewIcon = Icon("<path d='M14 21H5V3h9l5 5v5 M14 3v5h5 M18 15v7 M14.5 18.5h7'/>");
    private static readonly string OpenIcon = Icon("<path d='M3 18V6h6l2 2h8v3 M3 20l3-8h16l-3 8z'/>");
    private static readonly string SearchIcon = Icon("<circle cx='10' cy='10' r='6'/><path d='m15 15 6 6'/>");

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
        var html = new StringBuilder($"""
            <!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Решения · YSAK</title><style>{Css}</style><script defer src="/ui/recent.js"></script></head>
            <body><h1>YSAK</h1><h2>Начать работу</h2><main><section class="recent" aria-label="Недавние решения">
            <label class="search"><input id="search" type="search" aria-label="Поиск в недавних решениях" placeholder="Поиск в недавних решениях">{SearchIcon}</label>
            <div class="list"><p id="no-match" class="empty" hidden>Совпадений нет.</p>
            """);
        if (entries.Length == 0) html.Append("<p class='empty'>Пока нет недавних решений.</p>");
        var today = DateTime.Today;
        var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        string Period(RecentSolution item)
        {
            var date = item.Opened.LocalDateTime.Date;
            if (date == today) return "Сегодня";
            if (date >= monday) return "На этой неделе";
            if (date >= new DateTime(today.Year, today.Month, 1)) return "В этом месяце";
            return "Ранее";
        }
        foreach (var group in entries.OrderByDescending(item => item.Opened).GroupBy(Period))
        {
            html.Append($"<details open><summary>{group.Key}</summary>");
            foreach (var item in group)
            {
                var file = WebUtility.HtmlEncode(item.File);
                var name = WebUtility.HtmlEncode(Path.GetFileName(item.File));
                var folder = WebUtility.HtmlEncode(Path.GetDirectoryName(item.File));
                var date = item.Opened.LocalDateTime.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                html.Append($"<form method='post' action='/solutions/open'><input type='hidden' name='file' value='{file}'><button class='item' title='{file}'>{FileIcon}<span><span class='title'>{name}</span><span class='path'>{folder}</span></span><time>{date}</time></button></form>");
            }
            html.Append("</details>");
        }
        var open = nativeDialogs ? "/pick/solution" : "/solutions/open";
        return html.Append($"""
            </div></section><nav aria-label="Действия с решением"><a href="/solutions/new">{NewIcon}Создать решение…</a>
            <a href="{open}">{OpenIcon}Открыть решение…</a></nav><form method="post" action="/solutions/open" hidden>
            <input id="file" name="file" type="hidden"></form></main></body></html>
            """).ToString();
    }
}
