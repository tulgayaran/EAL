#!/usr/bin/env python3
"""
SuperLig-Tasarim.md -> tek dosya HTML + PDF (koyu zemin, Notepad++ benzeri renkler).
Kullanım: python md2html.py [girdi.md] [cikti.html] [light]
  light → beyaz fonlu sürüm: SuperLig-Tasarim-Beyaz.html/.pdf (şemalar koyu kalır, ekran görüntüsü gibi)
"""
import re, sys, html, datetime
import markdown

src = sys.argv[1] if len(sys.argv) > 1 else "FM2026-Tasarim.md"
dst = sys.argv[2] if len(sys.argv) > 2 else "SuperLig-Tasarim.html"
LIGHT = len(sys.argv) > 3 and sys.argv[3] == "light"   # beyaz fonlu sürüm (SuperLig-Tasarim-Beyaz.pdf)
if LIGHT: dst = dst.rsplit(".", 1)[0] + "-Beyaz.html"

# Renk paleti (koyu / beyaz)
C = dict(bg="#1e1e1e", fg="#d4d4d4", acc="#ff8c3c", rule="#444", h4="#e0c060", bullet="#ffffff", strong="#ffd866",
         code="#a9dc76", codebg="#2a2a2a", num="#79b8ff", done="#7ee787", todo="#ff7b72", border="#444", foot="#777", footrule="#333")
if LIGHT:
    C = dict(bg="#ffffff", fg="#222222", acc="#c05a10", rule="#bbb", h4="#8a6d00", bullet="#333333", strong="#7a4a00",
             code="#1f6f2a", codebg="#f0f0f0", num="#0b57b8", done="#1a7f37", todo="#c0392b", border="#bbb", foot="#888", footrule="#ccc")

text = open(src, encoding="utf-8").read()

# [x] / [ ] kutucukları
text = re.sub(r"^(\s*)- \[x\] ", r'\1- <span class="done">[x]</span> ', text, flags=re.M)
text = re.sub(r"^(\s*)- \[ \] ", r'\1- <span class="todo">[ ]</span> ', text, flags=re.M)

body = markdown.markdown(text, extensions=["fenced_code", "tables", "sane_lists"])


# Sayılar mavi (etiket dışındaki metinde)
def color_numbers(m):
    return f'<span class="num">{m.group(0)}</span>'
def colorize(seg):
    return re.sub(r"(?<![\w#-])\d[\d.,]*(?![\w-])", color_numbers, seg)
parts = re.split(r"(<[^>]+>)", body)
body = "".join(p if p.startswith("<") else colorize(p) for p in parts)

# ![...](x.svg) -> SVG içeriğini gömerek (PDF'te de görünür)
import os
def _inline_svg(m):
    path = os.path.join(os.path.dirname(os.path.abspath(src)), m.group(1))
    if os.path.exists(path):
        return '<div class="sema">' + open(path, encoding="utf-8").read() + '</div>'
    return m.group(0)
body = re.sub(r'<p><img alt="[^"]*" src="([^"]+\.svg)"\s*/?></p>', _inline_svg, body)

title = re.search(r"^# (.+)$", open(src, encoding="utf-8").read(), re.M)
title = title.group(1) if title else "Tasarım Notları"

page = f"""<!DOCTYPE html>
<html lang="tr"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{html.escape(title)}</title>
<style>
 body{{background:{C['bg']};color:{C['fg']};font-family:Consolas,"Courier New",monospace;font-size:15px;
      line-height:1.5;margin:0;padding:24px 32px;max-width:1200px}}
 h1{{color:{C['acc']};font-size:1.6em;margin:.2em 0 .6em}}
 h2{{color:{C['acc']};font-size:1.3em;margin:1.4em 0 .4em;border-bottom:1px solid {C['rule']};padding-bottom:4px}}
 h3{{color:{C['acc']};font-size:1.1em;margin:1.2em 0 .3em}}
 h4{{color:{C['h4']};font-size:1em;margin:1em 0 .2em}}
 h2::before{{content:"## ";color:{C['acc']}}} h3::before{{content:"### ";color:{C['acc']}}}
 ul{{list-style:none;padding-left:1.2em;margin:.2em 0}}
 li{{margin:.15em 0}} li::before{{content:"- ";color:{C['bullet']}}}
 li li::before{{content:"· "}}
 strong{{color:{C['strong']}}}
 code{{color:{C['code']};background:{C['codebg']};padding:0 4px;border-radius:3px}}
 .num{{color:{C['num']}}}
 .done{{color:{C['done']};font-weight:bold}} .todo{{color:{C['todo']};font-weight:bold}}
 p{{margin:.4em 0}}
 table{{border-collapse:collapse;margin:.6em 0}} td,th{{border:1px solid {C['border']};padding:3px 8px}}
 .sema{{margin:12px 0;page-break-inside:avoid;break-inside:avoid}} .sema svg{{max-width:100%;max-height:250mm;width:auto;height:auto}}
 .foot{{margin-top:2em;color:{C['foot']};font-size:.85em;border-top:1px solid {C['footrule']};padding-top:6px}}
</style></head><body>
{body}
<div class="foot">Oluşturma: {datetime.date.today().isoformat()} — kaynak: {html.escape(src)}</div>
</body></html>"""

open(dst, "w", encoding="utf-8").write(page)
print("yazıldı:", dst, len(page), "bayt")

# --- PDF (telefonda/WhatsApp'ta güvenli okuma) ---
try:
    import asyncio, os
    from playwright.async_api import async_playwright
    async def _pdf():
        async with async_playwright() as p:
            b = await p.chromium.launch()
            pg = await b.new_page()
            await pg.goto("file://" + os.path.abspath(dst))
            await pg.add_style_tag(content="body{padding:0;max-width:none;font-size:11.5px} @page{margin:12mm;background:%s} html{background:%s}" % (C["bg"], C["bg"]))
            await pg.pdf(path=dst.rsplit(".",1)[0] + ".pdf", format="A4", print_background=True,
                         margin={"top":"0","bottom":"0","left":"0","right":"0"})
            await b.close()
    asyncio.run(_pdf())
    print("yazıldı:", dst.rsplit(".",1)[0] + ".pdf")
except Exception as e:
    print("PDF üretilemedi (playwright yok?):", e)

# --- Şemalar ayrı PDF (SuperLig-Semalar.pdf): her şema bir yatay sayfa (yalnızca koyu sürümde) ---
try:
    if LIGHT: raise RuntimeError("beyaz sürümde şema PDF'i üretilmez")
    import glob
    svgs = sorted(glob.glob(os.path.join(os.path.dirname(os.path.abspath(src)), "sema_*.svg")))
    order = ["genel", "home", "inbox", "squad", "tactics", "staff", "schedule", "competitions", "scouting", "transfers", "finances", "player"]
    svgs.sort(key=lambda f: order.index(os.path.basename(f)[5:-4]) if os.path.basename(f)[5:-4] in order else 99)
    if svgs:
        pages = "".join(f'<div class="pg">{open(f, encoding="utf-8").read()}</div>' for f in svgs)
        html_s = f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>
 html,body{{margin:0;background:#1e1e1e}} @page{{size:A4 landscape;margin:8mm;background:#1e1e1e}}
 .pg{{page-break-after:always;display:flex;align-items:center;justify-content:center;height:190mm}}
 .pg svg{{width:100%;height:auto;max-height:190mm}}
 </style></head><body>{pages}</body></html>"""
        tmp = os.path.join(os.path.dirname(os.path.abspath(dst)), "_semalar.html")
        open(tmp, "w", encoding="utf-8").write(html_s)
        async def _pdf2():
            async with async_playwright() as p:
                b = await p.chromium.launch(); pg = await b.new_page()
                await pg.goto("file://" + tmp)
                await pg.pdf(path=os.path.join(os.path.dirname(os.path.abspath(dst)), "SuperLig-Semalar.pdf"),
                             format="A4", landscape=True, print_background=True, prefer_css_page_size=True)
                await b.close()
        asyncio.run(_pdf2()); os.remove(tmp)
        print("yazıldı: SuperLig-Semalar.pdf", len(svgs), "şema")
except Exception as e:
    print("Şema PDF üretilemedi:", e)
