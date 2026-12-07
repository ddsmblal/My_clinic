"""تحويل دليل الاستخدام (Markdown) إلى صفحة HTML مستقلة تُعرض داخل البرنامج."""
import html
import re
import sys

src, dst = sys.argv[1], sys.argv[2]
lines = open(src, encoding="utf-8").read().splitlines()


def inline(text: str) -> str:
    text = text.replace("\\\\", "\\")
    text = html.escape(text, quote=False)
    text = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", text)
    text = re.sub(r"`(.+?)`", r"<code>\1</code>", text)
    return text


out: list[str] = []
toc: list[tuple[str, str]] = []
title = ""
i = 0
para: list[str] = []
list_stack: list[str] = []  # 'ol' / 'ul' حسب مستوى الإزاحة


def flush_para():
    if para:
        out.append("<p>" + inline(" ".join(para)) + "</p>")
        para.clear()


def close_lists(level: int = 0):
    while len(list_stack) > level:
        out.append(f"</li></{list_stack.pop()}>")


while i < len(lines):
    line = lines[i]
    stripped = line.strip()

    if not stripped:
        flush_para()
        i += 1
        continue

    # سطر التاريخ والكاتب تحت العنوان لا يظهر في البرنامج
    if i < 4 and "@" in stripped and not stripped.startswith("#"):
        i += 1
        continue

    if stripped.startswith("```"):
        flush_para(); close_lists()
        i += 1
        while i < len(lines) and not lines[i].strip().startswith("```"):
            i += 1
        i += 1
        # المعادلة الوحيدة في الدليل: معادلة الباقي
        out.append('<div class="formula">الباقي = مجموع تكاليف المعالجات المقترحة − مجموع دفعات الجلسات</div>')
        continue

    m = re.match(r"^(#{1,3})\s+(.*)$", stripped)
    if m:
        flush_para(); close_lists()
        level, text = len(m.group(1)), m.group(2)
        if level == 1:
            title = text
        elif level == 2:
            anchor = f"s{len(toc) + 1}"
            toc.append((anchor, text))
            out.append(f'<h2 id="{anchor}">{inline(text)}</h2>')
        else:
            out.append(f"<h3>{inline(text)}</h3>")
        i += 1
        continue

    if stripped.startswith("|"):
        flush_para(); close_lists()
        rows = []
        while i < len(lines) and lines[i].strip().startswith("|"):
            rows.append([c.strip() for c in lines[i].strip().strip("|").split("|")])
            i += 1
        out.append("<table><thead><tr>" + "".join(f"<th>{inline(c)}</th>" for c in rows[0]) + "</tr></thead><tbody>")
        for r in rows[2:]:
            out.append("<tr>" + "".join(f"<td>{inline(c)}</td>" for c in r) + "</tr>")
        out.append("</tbody></table>")
        continue

    m = re.match(r"^(\s*)(\d+\.|-)\s+(.*)$", line)
    if m:
        flush_para()
        indent = len(m.group(1).expandtabs(4))
        level = 1 + indent // 3
        kind = "ol" if m.group(2)[0].isdigit() else "ul"
        if len(list_stack) < level:
            while len(list_stack) < level:
                out.append(f"<{kind}><li>")
                list_stack.append(kind)
        else:
            close_lists(level)
            if list_stack[-1] != kind:
                out.append(f"</li></{list_stack.pop()}><{kind}><li>")
                list_stack.append(kind)
            else:
                out.append("</li><li>")
        out.append(inline(m.group(3)))
        i += 1
        continue

    close_lists()
    para.append(stripped)
    i += 1

flush_para()
close_lists()

toc_html = "".join(
    f'<li><a href="#" onclick="go(\'{a}\');return false;">{inline(t)}</a></li>' for a, t in toc
)

page = f"""<!DOCTYPE html>
<!-- saved from url=(0014)about:internet -->
<html lang="ar" dir="rtl">
<head>
<meta charset="utf-8">
<meta http-equiv="X-UA-Compatible" content="IE=edge">
<title>{html.escape(title)}</title>
<style>
body {{ font-family: "Segoe UI", Tahoma, Arial, sans-serif; font-size: 15px; line-height: 1.75;
       color: #1F2937; background: #F8FAFB; margin: 0; }}
header {{ background: #2563EB; color: #fff; padding: 18px 32px; }}
header h1 {{ margin: 0; font-size: 24px; }}
header p {{ margin: 4px 0 0; color: #DBEAFE; font-size: 14px; }}
main {{ max-width: 980px; margin: 0 auto; padding: 8px 32px 48px; }}
nav {{ background: #fff; border: 1px solid #E5E7EB; border-radius: 8px; padding: 12px 20px; margin: 20px 0; }}
nav h2 {{ margin: 0 0 6px; font-size: 17px; border: 0; padding: 0; }}
nav ol {{ margin: 0; columns: 2; }}
nav a {{ color: #2563EB; text-decoration: none; }}
nav a:hover {{ text-decoration: underline; }}
h2 {{ font-size: 21px; color: #1E3A8A; border-bottom: 2px solid #BFDBFE; padding-bottom: 4px; margin-top: 36px; }}
h3 {{ font-size: 17px; color: #1D4ED8; margin-top: 24px; }}
table {{ border-collapse: collapse; width: 100%; margin: 12px 0; background: #fff; }}
th, td {{ border: 1px solid #E5E7EB; padding: 7px 10px; text-align: right; vertical-align: top; }}
th {{ background: #EFF6FF; color: #1E3A8A; }}
tr:nth-child(even) td {{ background: #F9FAFB; }}
li {{ margin: 3px 0; }}
.formula {{ background: #ECFDF5; border: 1px solid #A7F3D0; border-radius: 6px; padding: 10px 14px;
            font-weight: 600; text-align: center; margin: 12px 0; }}
.top {{ position: fixed; left: 20px; bottom: 20px; background: #2563EB; color: #fff; border-radius: 20px;
        padding: 6px 14px; text-decoration: none; font-size: 13px; }}
@media print {{ .top, nav {{ display: none; }} header {{ background: none; color: #000; }} }}
</style>
<script>
function go(id) {{ var e = document.getElementById(id); if (e) e.scrollIntoView(); }}
function doPrint() {{ window.print(); }}
</script>
</head>
<body>
<header id="top"><h1>{html.escape(title)}</h1><p>اضغط F1 في أي وقت لفتح هذا الدليل.</p></header>
<main>
<nav><h2>المحتويات</h2><ol>{toc_html}</ol></nav>
{chr(10).join(out)}
</main>
<a class="top" href="#" onclick="go('top');return false;">⬆ الأعلى</a>
</body>
</html>
"""
open(dst, "w", encoding="utf-8").write(page)
print("sections:", len(toc), "bytes:", len(page.encode("utf-8")))
