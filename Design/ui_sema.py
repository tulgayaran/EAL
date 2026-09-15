#!/usr/bin/env python3
"""Arayüz şemaları (SVG) üretir; md2html bunları belgeye gömer."""
MENU = ["Home", "Inbox", "Squad", "Tactics", "Staff", "Training", "Schedule",
        "Competitions", "Scouting", "Transfers", "Finances"]

BG, PANEL, LINE, TXT, DIM, ACC, GRN = "#1e1e1e", "#2a2a2e", "#555", "#d4d4d4", "#888", "#ff8c3c", "#7ee787"

def frame(w, h, title):
    return [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}" '
            f'font-family="Consolas,Courier New,monospace" font-size="13">',
            f'<rect width="{w}" height="{h}" fill="{BG}" stroke="{LINE}"/>',
            f'<text x="{w/2}" y="20" fill="{ACC}" text-anchor="middle" font-size="15" font-weight="bold">{title}</text>']

def sidebar(out, x, y, h, active):
    w = 150
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{PANEL}" stroke="{LINE}"/>')
    out.append(f'<text x="{x+w/2}" y="{y+22}" fill="{DIM}" text-anchor="middle" font-size="11">SOL MENÜ</text>')
    for i, m in enumerate(MENU):
        yy = y + 40 + i*30
        if m == active:
            out.append(f'<rect x="{x+6}" y="{yy-14}" width="{w-12}" height="24" fill="#3a3a44" stroke="{ACC}"/>')
        out.append(f'<text x="{x+16}" y="{yy+3}" fill="{TXT if m==active else DIM}">{m}</text>')

def topbar(out, x, y, w, club="Kulüp Adı", date="Paz 30 Oca 2027"):
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="44" fill="{PANEL}" stroke="{LINE}"/>')
    out.append(f'<circle cx="{x+24}" cy="{y+22}" r="12" fill="#444" stroke="{LINE}"/>')
    out.append(f'<text x="{x+46}" y="{y+27}" fill="{TXT}">{club} — Menajer Adı</text>')
    out.append(f'<text x="{x+w-215}" y="{y+27}" fill="{DIM}" text-anchor="end">{date}</text>')
    out.append(f'<rect x="{x+w-130}" y="{y+8}" width="120" height="28" rx="4" fill="#3b5bdb"/>')
    out.append(f'<text x="{x+w-70}" y="{y+27}" fill="#fff" text-anchor="middle" font-weight="bold">CONTINUE ▶▶</text>')
    # hazır göstergesi (ağ)
    for i in range(4):
        out.append(f'<circle cx="{x+w-150-i*14}" cy="{y+22}" r="5" fill="{GRN if i<2 else "#555"}"/>')

def box(out, x, y, w, h, title, lines=(), mark=""):
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{PANEL}" stroke="{LINE}"/>')
    out.append(f'<text x="{x+8}" y="{y+17}" fill="{ACC}" font-size="12" font-weight="bold">{title}</text>')
    if mark:
        out.append(f'<text x="{x+w-8}" y="{y+17}" fill="{DIM}" text-anchor="end" font-size="12">{mark}</text>')
    for i, l in enumerate(lines):
        out.append(f'<text x="{x+8}" y="{y+36+i*15}" fill="{DIM}" font-size="11">{l}</text>')

def genel():
    W, H = 900, 420
    o = frame(W, H, "Şema 1 — Genel yerleşim (her sayfada aynı)")
    sidebar(o, 10, 36, H-46, None)
    topbar(o, 170, 36, W-180)
    o.append(f'<rect x="170" y="90" width="{W-180}" height="{H-100}" fill="#232326" stroke="{LINE}" stroke-dasharray="4 3"/>')
    o.append(f'<text x="{170+(W-180)/2}" y="{H/2+10}" fill="{DIM}" text-anchor="middle" font-size="14">İÇERİK ALANI — seçilen menünün sayfası</text>')
    o.append(f'<text x="{170+(W-180)/2}" y="{H/2+32}" fill="{DIM}" text-anchor="middle" font-size="11">Home ve Inbox\'ta alt sekme şeridi YOK; içerik doğrudan başlar</text>')
    o.append(f'<text x="{W-190}" y="{H-14}" fill="{DIM}" text-anchor="end" font-size="10">Üst şerit: logo · kulüp – menajer · tarih · 4 kişi hazır göstergesi · CONTINUE</text>')
    o.append('</svg>')
    return "\n".join(o)

def home():
    W, H = 900, 560
    o = frame(W, H, "Şema 2 — HOME sayfası ([+] dolu · [~] yer tutucu, sistem gelince dolar)")
    sidebar(o, 10, 36, H-46, "Home")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    g = 8; c = (cw-3*g)/4; X = [x0 + i*(c+g) for i in range(4)]
    box(o, X[0], y0, 2*c+g, 110, "NEXT MATCH", ["Rakip v Biz · tarih · 5. v 4.", "Stad · hava · rakip menajer", "Önceki karşılaşmalar"], "[+]")
    box(o, X[2], y0, c, 110, "TEAM NEWS", ["Rakip: sakat/cezalı", "Biz: sakat/cezalı/şüpheli"], "[+]")
    box(o, X[3], y0, c, 110, "FIXTURES", ["26/01 A Ferencváros 3-0", "29/01 H Chelsea 2-1", "05/02 A Man Utd  LIG"], "[+]")
    y1 = y0+118; h1, h2 = 160, 162
    box(o, X[0], y1, c, h1+g+h2, "LEAGUE TABLE", ["sıra grafiği", "1. Liverpool 51", "2. Arsenal 50", "3. Man City 44", "4. BİZ 44", "…"], "[+]")
    box(o, X[1], y1, c, h1, "PLAYER STATS", ["Gol kralı · rating", "asist · pas % · MoM", "sarı kart"], "[~]")
    box(o, X[1], y1+h1+g, c, h2, "TEAM STATS", ["gol atılan/yenilen", "kart · seyirci", "lig içi sıra"], "[~]")
    fw = 2*c+g
    box(o, X[2], y1, fw, h1+40, "FINANCE & SALARY", ["[ bakiye grafiği  Tem → Haz ]", "OVERALL BALANCE  £—        PROFIT/(LOSS) THIS SEASON  £—", "TRANSFER BUDGET  £—  · orijinal bütçe · satış payı", "WAGE BUDGET  £— p/w  · harcanan · taahhüt · kalan"], "[~]")
    box(o, X[2], y1+h1+40+g, fw, h2-40, "TRAINING", ["haftalık program · taktik stil · en kötü antrenman"], "[~]")
    o.append(f'<text x="{X[2]+fw-8}" y="{y1+h1+h2+g-4}" fill="{DIM}" font-size="9" text-anchor="end">Targets ve Promises Home\'da yok (karar 2026-09-12)</text>')
    o.append('</svg>')
    return "\n".join(o)

def inbox():
    W, H = 900, 400
    o = frame(W, H, "Şema 3 — INBOX (alt sekme şeridi yok)")
    sidebar(o, 10, 36, H-46, "Inbox")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    o.append(f'<rect x="{x0}" y="{y0}" width="260" height="{H-100}" fill="{PANEL}" stroke="{LINE}"/>')
    o.append(f'<text x="{x0+8}" y="{y0+17}" fill="{ACC}" font-size="12" font-weight="bold">MESAJ LİSTESİ</text>')
    items = [("Yönetim", "Sezon hedefi güncellendi", True), ("Basın", "Maç sonrası basın toplantısı", True),
             ("Scout", "Rapor: 3 oyuncu", False), ("Oyuncu", "Arda Güler: süre istiyor", False),
             ("Transfer", "Teklif geldi: £24M", False), ("Rakip menajer", "Açıklaman haber oldu", False)]
    for i, (k, t, unread) in enumerate(items):
        yy = y0+30+i*42
        if i == 1:
            o.append(f'<rect x="{x0+4}" y="{yy-4}" width="252" height="38" fill="#3a3a44" stroke="{ACC}"/>')
        o.append(f'<text x="{x0+12}" y="{yy+10}" fill="{TXT if unread else DIM}" font-size="11" font-weight="{"bold" if unread else "normal"}">{k}</text>')
        o.append(f'<text x="{x0+12}" y="{yy+25}" fill="{DIM}" font-size="10">{t}</text>')
    o.append(f'<rect x="{x0+268}" y="{y0}" width="{cw-268}" height="{H-100}" fill="{PANEL}" stroke="{LINE}"/>')
    o.append(f'<text x="{x0+276}" y="{y0+17}" fill="{ACC}" font-size="12" font-weight="bold">SEÇİLİ MESAJ</text>')
    for i, l in enumerate(["Maç sonrası basın toplantısı", "", "Soru 1: Bugün ... hakkında ne düşünüyorsunuz?", "  ( ) cevap A   ( ) cevap B   ( ) cevap C", "", "Eylem butonları: Cevapla · Basın sorumlusuna devret · Arşivle"]):
        o.append(f'<text x="{x0+276}" y="{y0+40+i*16}" fill="{DIM}" font-size="11">{l}</text>')
    o.append('</svg>')
    return "\n".join(o)

def squad():
    W, H = 900, 520
    o = frame(W, H, "Şema 4 — SQUAD / Overview (alt sekmeler: Overview · Registration · All Players)")
    sidebar(o, 10, 36, H-46, "Squad")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    # alt sekme şeridi
    o.append(f'<rect x="{x0}" y="{y0}" width="{cw}" height="26" fill="{PANEL}" stroke="{LINE}"/>')
    for i, (t, act) in enumerate([("Overview", True), ("Registration", False), ("All Players", False)]):
        xx = x0 + 10 + i*110
        if act: o.append(f'<rect x="{xx-6}" y="{y0+22}" width="90" height="2" fill="{ACC}"/>')
        o.append(f'<text x="{xx}" y="{y0+18}" fill="{TXT if act else DIM}" font-size="12">{t}</text>')
    # araç satırı
    y = y0+34
    o.append(f'<text x="{x0+6}" y="{y+14}" fill="{ACC}" font-size="12" font-weight="bold">PLAYERS</text>')
    o.append(f'<rect x="{x0+80}" y="{y}" width="120" height="20" rx="3" fill="#3a3a44"/><text x="{x0+90}" y="{y+14}" fill="{DIM}" font-size="10">Selection Info ▾</text>')
    o.append(f'<rect x="{x0+cw-200}" y="{y}" width="90" height="20" rx="3" fill="#3a3a44"/><text x="{x0+cw-190}" y="{y+14}" fill="{DIM}" font-size="10">Quick Pick ▾</text>')
    o.append(f'<rect x="{x0+cw-100}" y="{y}" width="90" height="20" rx="3" fill="#3a3a44"/><text x="{x0+cw-90}" y="{y+14}" fill="{DIM}" font-size="10">Filter ▾</text>')
    # mevki filtre butonları
    y += 28
    for i, t in enumerate(["GK","DR","DCR","DCL","DL","MCR","MCL","AMR","AMC","AML","STC","S1","S2","S3","S4","S5","S6","S7"]):
        xx = x0 + 6 + i*38
        o.append(f'<rect x="{xx}" y="{y}" width="34" height="18" rx="3" fill="#2f6f4f" stroke="{LINE}"/>')
        o.append(f'<text x="{xx+17}" y="{y+13}" fill="{TXT}" font-size="9" text-anchor="middle">{t}</text>')
    # tablo başlığı
    y += 28
    cols = [("PKD",0),("INF",50),("NAME",85),("POS",300),("CON",400),("SHP",440),("MORALE",480),("HAPPY",560),("LAST 5",625),("APP",670),("GL",698),("AS",716)]
    o.append(f'<rect x="{x0}" y="{y}" width="{cw}" height="18" fill="{PANEL}" stroke="{LINE}"/>')
    for t, dx in cols:
        o.append(f'<text x="{x0+6+dx}" y="{y+13}" fill="{DIM}" font-size="9" font-weight="bold">{t}</text>')
    rows = [('GK', '', 'F. Jörgensen', 'GK', '♥', '▲', 'Ext. Poor', 'Alienated', '12', '0', '0'),
            ('DR', '', 'J. Frimpong', 'D/WB/M (R)', '♥', '▲', 'Exceptional', 'Very Happy', '25', '2', '2'),
            ('DCR', 'Wnt', 'N. Schlotterbeck', 'D (LC), DM', '♥', '▲', 'Really Good', 'Very Happy', '23', '3', '1'),
            ('DCL', 'Rst', 'P. Torres', 'D (C), DM', '♥', '▲', 'Really Good', 'Satisfied', '19', '3', '1'),
            ('DL', '', 'K. Tsimikas', 'D/WB/M (L)', '♥', '▲', 'Superb', 'Happy', '20', '1', '4'),
            ('MCR', 'Wnt', 'Danilo', 'DM, M (C)', '♥', '▲', 'Quite Good', 'Concerned', '27', '4', '9'),
            ('MCL', 'Inj', 'X. Simons', 'M (C), AM', '✚', '▲', 'Quite Good', 'Concerned', '14', '2', '8'),
            ('AMR', 'Wnt', 'L. Sinisterra', 'M/AM (RL)', '♥', '▲', 'Ext. Poor', 'Alienated', '17', '5', '4'),
            ('AMC', 'Inj', 'A. Güler', 'M (R), AM (RC)', '✚', '▲', 'Superb', 'Concerned', '5', '2', '6'),
            ('AML', 'Agn', 'T. Magno', 'M (L), AM, ST', '♥', '▲', 'Exceptional', 'Satisfied', '25', '12', '8'),
            ('STC', '', 'E. Wahi', 'AM (L), ST (C)', '♥', '▲', 'Perfect', 'Concerned', '25', '13', '0'),
            ('S1', 'Spt', 'E. Martínez', 'GK', '♥', '▲', 'Okay', 'Satisfied', '25', '0', '0'),
            ('S2', 'Wtg', 'M. van de Ven', 'D (LC), WB (L)', '♥', '▲', 'Okay', 'Satisfied', '28', '0', '1'),
            ('–', 'Unr', 'A. Bella-Kotchap', 'D (C)', '♥', '▼', 'Fair', 'Concerned', '1', '0', '0')]
    for r, row in enumerate(rows):
        yy = y + 32 + r*17
        if r % 2 == 0: o.append(f'<rect x="{x0}" y="{yy-12}" width="{cw}" height="17" fill="#242428"/>')
        slotcol = "#3b5bdb" if row[0].startswith(("GK","D","M","A","S")) and not row[0].startswith("S") else ("#555" if row[0] in ("–",) else "#223676")
        if row[0].startswith("S"): slotcol = "#223676"
        if row[0] == "–": slotcol = "#555"
        o.append(f'<rect x="{x0+4}" y="{yy-11}" width="34" height="14" rx="3" fill="{slotcol}"/>')
        o.append(f'<text x="{x0+21}" y="{yy}" fill="#fff" font-size="8" text-anchor="middle">{row[0]}</text>')
        if row[1]:
            col = {"Inj":"#c0392b","Rst":"#b9770e","Unr":"#c0392b"}.get(row[1], "#2f6f4f")
            o.append(f'<rect x="{x0+52}" y="{yy-11}" width="26" height="14" rx="2" fill="{col}"/>')
            o.append(f'<text x="{x0+65}" y="{yy}" fill="#fff" font-size="7" text-anchor="middle">{row[1]}</text>')
        for (t, dx), val in zip(cols[2:], row[2:]):
            fill = TXT if t == "NAME" else DIM
            if t == "CON": fill = "#7ee787" if val == "♥" else "#ff5555"
            if t == "MORALE": fill = "#ff7b72" if "Poor" in val or val=="Fair" else ("#7ee787" if val in ("Exceptional","Superb","Perfect") else "#e0c060")
            o.append(f'<text x="{x0+6+dx}" y="{yy}" fill="{fill}" font-size="9">{val}</text>')
    o.append(f'<text x="{x0+cw-6}" y="{H-12}" fill="{DIM}" font-size="10" text-anchor="end">All Players sekmesi: düz liste — INF · NAME · POS · NAT · HEIGHT · WEIGHT · AGE · VALUE (OVR yok)</text>')
    o.append('</svg>')
    return "\n".join(o)

def tactics():
    W, H = 900, 560
    o = frame(W, H, "Şema 5 — TACTICS / Overview (tek sekme)")
    sidebar(o, 10, 36, H-46, "Tactics")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    o.append(f'<rect x="{x0}" y="{y0}" width="{cw}" height="26" fill="{PANEL}" stroke="{LINE}"/>')
    o.append(f'<rect x="{x0+4}" y="{y0+22}" width="70" height="2" fill="{ACC}"/>')
    o.append(f'<text x="{x0+10}" y="{y0+18}" fill="{TXT}" font-size="12">Overview</text>')
    y = y0+34
    # sol panel: talimatlar
    box(o, x0, y, 105, H-y-10, "TAKTİK", ["Stil: Control Poss.", "Mentality: Balanced", "", "IN POSSESSION", " talimatlar…", " [CHANGE]", "", "IN TRANSITION", " talimatlar…", " [CHANGE]", "", "OUT OF POSS.", " talimatlar…", " [CHANGE]"], "[?]")
    # saha
    px, pw, ph = x0+113, 290, H-y-10
    o.append(f'<rect x="{px}" y="{y}" width="{pw}" height="ph" fill="#1f6f3f" stroke="{LINE}"/>'.replace('height="ph"', f'height="{ph}"'))
    o.append(f'<rect x="{px+10}" y="{y+40}" width="{pw-20}" height="{ph-60}" fill="none" stroke="#7fbf9f"/>')
    o.append(f'<line x1="{px+10}" y1="{y+40+(ph-60)/2}" x2="{px+pw-10}" y2="{y+40+(ph-60)/2}" stroke="#7fbf9f"/>')
    o.append(f'<circle cx="{px+pw/2}" cy="{y+40+(ph-60)/2}" r="25" fill="none" stroke="#7fbf9f"/>')
    o.append(f'<text x="{px+pw/2}" y="{y+16}" fill="#fff" font-size="11" text-anchor="middle" font-weight="bold">4-2-3-1 WIDE  ·  slot [1] 2 3</text>')
    o.append(f'<text x="{px+pw/2}" y="{y+30}" fill="#cfe" font-size="9" text-anchor="middle">Familiarity ▮▮▮▮▯  Intensity ▮▮▮▯▯</text>')
    def card(cx, cy, role, name):
        o.append(f'<rect x="{cx-27}" y="{cy-9}" width="54" height="11" rx="2" fill="#2a2a2e" stroke="{LINE}"/>')
        o.append(f'<text x="{cx}" y="{cy}" fill="{TXT}" font-size="7" text-anchor="middle">{role}</text>')
        o.append(f'<rect x="{cx-27}" y="{cy+3}" width="54" height="11" rx="2" fill="#3a3a44"/>')
        o.append(f'<text x="{cx}" y="{cy+12}" fill="{DIM}" font-size="7" text-anchor="middle">{name}</text>')
    yb = y+40; hb = ph-60; cxm = px+pw/2
    card(cxm, yb+40, "AF – At", "Wahi")
    card(px+50, yb+95, "W – At", "T. Magno"); card(cxm, yb+95, "AM – Su", "A. Güler"); card(px+pw-50, yb+95, "IF – Su", "Sinisterra")
    card(cxm-45, yb+160, "DLP – Su", "Simons"); card(cxm+45, yb+160, "AP – Su", "Danilo")
    card(px+40, yb+235, "WB – Su", "Tsimikas"); card(cxm-35, yb+235, "BPD – De", "Torres"); card(cxm+35, yb+235, "BPD – De", "Schlott."); card(px+pw-40, yb+235, "WB – At", "Frimpong")
    card(cxm, yb+hb-25, "SK – Su", "Jörgensen")
    o.append(f'<text x="{px+6}" y="{y+ph-8}" fill="#cfe" font-size="8">Team Fluidity: Flexible</text>')
    # yedekler
    sx = px+pw+8
    box(o, sx, y, 80, ph, "SUBS", ["1 Martínez", "17 Van de Ven", "25 João Pedro", "22 Olise", "19 Ferguson", "10 Cherki", "24 Miretti", "71 Kellyman", "16 Guéhi"], "[+]")
    # sağ tablo
    tx = sx+88; tw = x0+cw-tx
    o.append(f'<rect x="{tx}" y="{y}" width="{tw}" height="{ph}" fill="{PANEL}" stroke="{LINE}"/>')
    o.append(f'<text x="{tx+6}" y="{y+14}" fill="{ACC}" font-size="10" font-weight="bold">KADRO TABLOSU</text>')
    o.append(f'<text x="{tx+tw-6}" y="{y+14}" fill="{DIM}" font-size="10" text-anchor="end">[?]</text>')
    hdr = ["POS","ROLE","★","PLAYER","CON","SHP","MO","LOAD","AVR"]
    xs = [0, 22, 58, 84, 132, 150, 168, 184, 205]
    for h_, dx in zip(hdr, xs):
        o.append(f'<text x="{tx+6+dx}" y="{y+30}" fill="{DIM}" font-size="6.5" font-weight="bold">{h_}</text>')
    rows = [("GK","SK Su","★★★","Jörgensen","♥","▲","✓","Med","6.88","6.76"),("DCR","BPD De","★★★½","Schlotterb.","♥","▲","✓","Hvy","7.10","6.97"),
            ("DCL","BPD De","★★★","P. Torres","♥","▲","✓","Hvy","6.94","7.10"),("DL","WB Su","★★★","Tsimikas","♥","▲","✓","Med","6.68","6.95"),
            ("MCR","AP Su","★★★★","Danilo","♥","▲","✓","Med","7.14","7.14"),("MCL","DLP Su","★★★","X. Simons","✚","▲","✓","Hvy","7.54","7.01"),
            ("AMR","IF Su","★★★","Sinisterra","♥","▲","!","Hvy","7.76","7.15"),("AMC","AM Su","★★½","A. Güler","✚","▲","✓","Hvy","7.10","7.14"),
            ("AML","W At","★★★★","T. Magno","♥","▲","✓","Hvy","7.38","7.17"),("STC","AF At","★★★","E. Wahi","♥","▲","✓","Hvy","6.68","6.92"),
            ("S1","","","E. Martínez","♥","▲","✓","Lgt","6.78","6.90"),("S2","","","van de Ven","♥","▲","✓","Hvy","7.14","6.95"),
            ("S3","","","João Pedro","♥","▲","✓","Lgt","6.78","6.85"),("–","","","Bella-Kotchap","♥","▼","✓","Lgt","6.84","6.50")]
    for r, row in enumerate(rows):
        yy = y+44+r*15
        if r%2==0: o.append(f'<rect x="{tx+1}" y="{yy-10}" width="{tw-2}" height="15" fill="#242428"/>')
        row = row[:8] + (row[9],)
        for (dx, val, i) in zip(xs, row, range(9)):
            fill = TXT if i==3 else ("#e0c060" if i==2 else ("#7ee787" if val=="♥" else ("#ff5555" if val in ("✚","!") else DIM)))
            o.append(f'<text x="{tx+6+dx}" y="{yy}" fill="{fill}" font-size="6.5">{val}</text>')
    o.append(f'<text x="{tx+6}" y="{y+ph-8}" fill="{DIM}" font-size="7">Araçlar: Selection Info · Selection Advice · Quick Pick · Filter</text>')
    o.append('</svg>')
    return "\n".join(o)

def tabs(o, x0, y0, cw, names, active):
    o.append(f'<rect x="{x0}" y="{y0}" width="{cw}" height="26" fill="{PANEL}" stroke="{LINE}"/>')
    xx = x0+10
    for t in names:
        w = 8*len(t)+14
        if t == active: o.append(f'<rect x="{xx-6}" y="{y0+22}" width="{w}" height="2" fill="{ACC}"/>')
        o.append(f'<text x="{xx}" y="{y0+18}" fill="{TXT if t==active else DIM}" font-size="12">{t}</text>')
        xx += w + 14

def staff():
    W, H = 900, 520
    o = frame(W, H, "Şema 6 — STAFF / Overview (sekmeler: Overview · Coaching · Recruitment · Medical · Staff Search)")
    sidebar(o, 10, 36, H-46, "Staff")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    tabs(o, x0, y0, cw, ["Overview","Coaching Team","Recruitment Team","Medical Team","Staff Search"], "Overview")
    y = y0+34; g = 8; c = (cw-2*g)/3
    cards = [("COACHING TEAM", "17 kişi", ["1/1 Assistant Manager", "9/9 Coaches (Gen/GK/Fit)", "1/1 Set Piece Coach", "1/1 Head Perf. Analyst", "3/6 Performance Analyst"], ["GkS","GkH","GkD","Def","Att","Fit","Men","Tec","TCo","SPC","Mgm"]),
             ("RECRUITMENT TEAM", "20 kişi", ["1/1 Director of Football", "1/1 Chief Scout", "13/14 Scout", "3/5 Recruitment Analyst", "1/1 Loan Manager"], ["JudgeP","JudgeA","AnaD"]),
             ("MEDICAL TEAM", "9 kişi", ["1/1 Head Physio", "1/1 Chief Doctor", "4/4 Physio", "2/3 Sports Scientist"], ["Phy","SpS"])]
    import random
    random.seed(3)
    for i, (title, n, roles, attrs) in enumerate(cards):
        x = x0 + i*(c+g)
        box(o, x, y, c, 150, title, [n, "Yönetim ekip büyüklüğünden memnun.", ""] + roles, "[+]")
        # kişi ikonları
        for k in range(12):
            o.append(f'<circle cx="{x+12+k*13}" cy="{y+58}" r="4" fill="{"#5fb3d9" if k<9 else "#444"}"/>')
        # karşılaştırma grafiği
        gy = y+160; gh = H-gy-22
        o.append(f'<rect x="{x}" y="{gy}" width="{c}" height="{gh}" fill="{PANEL}" stroke="{LINE}"/>')
        o.append(f'<text x="{x+8}" y="{gy+15}" fill="{ACC}" font-size="11" font-weight="bold">{title.split()[0]} — LİG KARŞILAŞTIRMA</text>')
        o.append(f'<text x="{x+c-8}" y="{gy+15}" fill="{DIM}" font-size="11" text-anchor="end">[?]</text>')
        o.append(f'<line x1="{x+8}" y1="{gy+32}" x2="{x+c-8}" y2="{gy+32}" stroke="#e0c060"/>')
        o.append(f'<text x="{x+c/2}" y="{gy+28}" fill="#e0c060" font-size="8" text-anchor="middle">Ligde en yüksek</text>')
        base = gy+gh-28
        o.append(f'<line x1="{x+8}" y1="{base}" x2="{x+c-8}" y2="{base}" stroke="#5599ff"/>')
        o.append(f'<text x="{x+c/2}" y="{base+12}" fill="#5599ff" font-size="8" text-anchor="middle">Ligde en düşük</text>')
        bw = (c-16)/len(attrs)
        for k, a in enumerate(attrs):
            hgt = random.randint(30, base-gy-45)
            bx = x+8+k*bw+bw/2
            o.append(f'<rect x="{bx-4}" y="{base-hgt}" width="8" height="{hgt}" fill="#4cd964"/>')
            o.append(f'<text x="{bx}" y="{base+24}" fill="{DIM}" font-size="7" text-anchor="middle">{a}</text>')
    o.append('</svg>')
    return "\n".join(o)

def schedule():
    W, H = 900, 540
    o = frame(W, H, "Şema 7 — SCHEDULE / Fixtures (sekmeler: Fixtures · Calendar)")
    sidebar(o, 10, 36, H-46, "Schedule")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    tabs(o, x0, y0, cw, ["Fixtures","Calendar"], "Fixtures")
    y = y0+34
    lw = cw-190
    o.append(f'<text x="{x0+6}" y="{y+12}" fill="{ACC}" font-size="11" font-weight="bold">FIXTURES</text>')
    o.append(f'<rect x="{x0+lw-190}" y="{y-2}" width="110" height="18" rx="3" fill="#3a3a44"/><text x="{x0+lw-182}" y="{y+11}" fill="{DIM}" font-size="9">Season 2027/28 ‹ ›</text>')
    o.append(f'<rect x="{x0+lw-70}" y="{y-2}" width="70" height="18" rx="3" fill="#3a3a44"/><text x="{x0+lw-60}" y="{y+11}" fill="{DIM}" font-size="9">Filter ▾</text>')
    y += 26
    hdr = [("DATE",0),("TIME",78),("OPPOSITION",112),("TV",300),("VENUE",325),("RESULT",365),("COMPETITION",420)]
    o.append(f'<rect x="{x0}" y="{y}" width="{lw}" height="16" fill="{PANEL}" stroke="{LINE}"/>')
    for t, dx in hdr: o.append(f'<text x="{x0+6+dx}" y="{y+12}" fill="{DIM}" font-size="8" font-weight="bold">{t}</text>')
    rows = [("OCAK 2028",),
            ("Cmt 01/01","15:00","Burnley","📺","A","B","3-3","Süper Lig"),
            ("Çar 05/01","19:30","Crystal Palace","","H","G","2-1","Kupa 1 — 3. tur"),
            ("Cmt 08/01","15:00","Newcastle","📺","H","M","0-1","Süper Lig"),
            ("Çar 19/01","19:30","PSV","📺","A","G","5-1","UEFA — Lig aşaması"),
            ("Cmt 22/01","15:00","Reading","","A","G","3-2","Kupa 2 — 4. tur"),
            ("Cmt 29/01","15:00","Chelsea","","H","G","2-1","Süper Lig"),
            ("ŞUBAT 2028",),
            ("Cmt 05/02","15:00","Man United","","A","","","Süper Lig"),
            ("Çar 09/02","19:30","Man City","","H","","","Süper Lig"),
            ("Cmt 12/02","15:00","Arsenal","📺","H","","","Süper Lig"),
            ("Çar 23/02","19:45","Swansea","","H","","","Kupa 1 — 5. tur"),
            ("MART 2028",),
            ("Çar 01/03","19:45","(belirsiz)","","","","","UEFA — Son 16")]
    yy = y+18
    for r in rows:
        if len(r) == 1:
            o.append(f'<text x="{x0+8}" y="{yy+11}" fill="{DIM}" font-size="7.5" font-weight="bold">{r[0]}</text>'); yy += 16; continue
        cup = "Süper Lig" not in r[7]
        nxt = r[0] == "Cmt 05/02"
        fill = "#2b3a55" if cup else ("#3a3a44" if nxt else "#242428")
        o.append(f'<rect x="{x0}" y="{yy}" width="{lw}" height="17" fill="{fill}"/>')
        vals = [r[0], r[1], r[2], r[3], r[4], "", r[7]]
        for (t, dx), v in zip(hdr, vals):
            o.append(f'<text x="{x0+6+dx}" y="{yy+12}" fill="{TXT if t=="OPPOSITION" else DIM}" font-size="8.5">{v}</text>')
        if r[5]:
            col = {"G":"#4cd964","B":"#e0c060","M":"#ff5555"}[r[5]]
            o.append(f'<circle cx="{x0+6+370}" cy="{yy+8.5}" r="4" fill="{col}"/>')
            o.append(f'<text x="{x0+6+380}" y="{yy+12}" fill="{TXT}" font-size="8.5">{r[6]}</text>')
        yy += 18
    o.append(f'<text x="{x0+6}" y="{H-14}" fill="{DIM}" font-size="8">[U21 Fixtures ›] [U18 Fixtures ›]  ·  Arrange Friendly</text>')
    # sağ panel
    rx = x0+lw+8; rw = cw-lw-8
    box(o, rx, y0+34, rw, H-y0-44, "MAN UNITED (A) · 6 GÜN", ["", "", "", "5. sıra · Deplasman", "Süper Lig", "Cmt 5 Şub 2028 15:00", "Old Trafford · Yağışlı 9°C", "", "KURALLAR", "5 değişiklik / 3 duraklama", "9 yedek", "", "TEAM NEWS", "Rakip: Chiarodia (sakat)", "Biz: Güler (sakat), Simons (?)", "", "[Previous Meetings ›]"], "[+]")
    o.append(f'<circle cx="{rx+rw/2}" cy="{y0+34+50}" r="16" fill="#8b1a1a" stroke="#ddd"/>')
    o.append('</svg>')
    return "\n".join(o)

def competitions():
    W, H = 900, 560
    o = frame(W, H, "Şema 8 — COMPETITIONS (tek ekran, 4 turnuva sütunu)")
    sidebar(o, 10, 36, H-46, "Competitions")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    g = 8; c = (cw-3*g)/4
    cols = [("SÜPER LİG", "#2b4a7a", "Hedef: UEFA'ya katıl", 0.8),
            ("UEFA", "#1a3fbf", "Hedef: rekabetçi ol", 0.7),
            ("KUPA 1", "#3a3a44", "Hedef: en az çeyrek final", 0.6),
            ("KUPA 2", "#1f7a4f", "Hedef: en az 4. tur", 0.5)]
    for i, (name, col, exp, perf) in enumerate(cols):
        x = x0 + i*(c+g); y = y0
        o.append(f'<rect x="{x}" y="{y}" width="{c}" height="34" rx="3" fill="{col}"/>')
        o.append(f'<text x="{x+c/2}" y="{y+22}" fill="#fff" font-size="11" font-weight="bold" text-anchor="middle">{name}</text>')
        y += 42
        o.append(f'<text x="{x+4}" y="{y+10}" fill="{DIM}" font-size="8">{exp}</text>')
        o.append(f'<rect x="{x+4}" y="{y+16}" width="{c-8}" height="5" fill="#333"/>')
        o.append(f'<rect x="{x+4}" y="{y+16}" width="{(c-8)*perf}" height="5" fill="{ACC}"/>')
        y += 30
        body_h = H-y-90
        o.append(f'<rect x="{x}" y="{y}" width="{c}" height="{body_h}" fill="{PANEL}" stroke="{LINE}"/>')
        if i == 0:
            o.append(f'<text x="{x+6}" y="{y+13}" fill="{DIM}" font-size="8">Form ●●○●●   Sıra grafiği ~~~</text>')
            teams = [("1","Liverpool","51","#1f5a3a"),("2","Arsenal","50","#1f5a3a"),("3","Man City","44","#1f5a3a"),("4","BİZ","44","#2f6f4f"),("5","Man Utd","42","#2a4a3a"),("6","Newcastle","40","#2a4a3a"),("7","Fulham","39","#242428"),("8","Burnley","39","#242428"),("…","","","#242428"),("18","West Ham","19","#5a2a2a"),("19","C. Palace","16","#5a2a2a"),("20","Leicester","15","#5a2a2a")]
            o.append(f'<text x="{x+6}" y="{y+30}" fill="{DIM}" font-size="7" font-weight="bold">POS  TEAM            P  W  D  L  GD PTS</text>')
            for k, (p_, t, pts, bg) in enumerate(teams):
                yy = y+36+k*15
                o.append(f'<rect x="{x+2}" y="{yy}" width="{c-4}" height="14" fill="{bg}"/>')
                o.append(f'<text x="{x+6}" y="{yy+10}" fill="{TXT if t=="BİZ" else DIM}" font-size="7.5">{p_:>2}  {t:<14} 24 .. .. ..  ..  {pts}</text>')
        elif i == 1:
            o.append(f'<text x="{x+6}" y="{y+13}" fill="{DIM}" font-size="8">Lig aşaması (format: açık nokta)</text>')
            rows = [("1","Q1","Liverpool","22","#1f5a3a"),("2","Q2","Inter","21","#1f5a3a"),("3","Q3","Man City","20","#1f5a3a"),("4","Q4","R. Madrid","19","#1f5a3a"),("5","Q5","BİZ","19","#2f6f4f"),("6","Q6","Barcelona","18","#1f5a3a"),("…","","","","#242428"),("9","PI","Sevilla","16","#2b3a55"),("10","PI","Bayer 04","14","#2b3a55"),("…","","","","#242428"),("25","","Celtic","6","#5a2a2a")]
            for k, (p_, q, t, pts, bg) in enumerate(rows):
                yy = y+22+k*15
                o.append(f'<rect x="{x+2}" y="{yy}" width="{c-4}" height="14" fill="{bg}"/>')
                o.append(f'<text x="{x+6}" y="{yy+10}" fill="{TXT if t=="BİZ" else DIM}" font-size="7.5">{p_:>2} {q:<3} {t:<12} {pts}</text>')
        elif i == 2:
            o.append(f'<text x="{x+6}" y="{y+13}" fill="{DIM}" font-size="8">5. tur eşleşmeleri</text>')
            pairs = ["Man City  v  Derby","BİZ  v  Swansea","Man Utd  v  Brentford","Coventry/M'boro  v  Bristol C.","Arsenal  v  Nottm Forest","Spurs/Burnley  v  Newcastle"]
            for k, pr in enumerate(pairs):
                o.append(f'<text x="{x+6}" y="{y+30+k*14}" fill="{TXT if "BİZ" in pr else DIM}" font-size="7.5">{pr}</text>')
            o.append(f'<text x="{x+c/2}" y="{y+130}" fill="{DIM}" font-size="8" text-anchor="middle">Sonraki tur: 23/02/2028</text>')
            o.append(f'<circle cx="{x+c/2-30}" cy="{y+165}" r="16" fill="#7a2a4a" stroke="#ddd"/>')
            o.append(f'<text x="{x+c/2}" y="{y+169}" fill="{TXT}" font-size="10" text-anchor="middle">v</text>')
            o.append(f'<circle cx="{x+c/2+30}" cy="{y+165}" r="16" fill="#eee" stroke="#333"/>')
            o.append(f'<text x="{x+c/2-30}" y="{y+195}" fill="{DIM}" font-size="7.5" text-anchor="middle">BİZ</text>')
            o.append(f'<text x="{x+c/2+30}" y="{y+195}" fill="{DIM}" font-size="7.5" text-anchor="middle">Swansea</text>')
        else:
            o.append(f'<text x="{x+c/2}" y="{y+60}" fill="{DIM}" font-size="8" text-anchor="middle">Turnuva devam ediyor</text>')
            o.append(f'<text x="{x+c/2}" y="{y+76}" fill="#ff7b72" font-size="8" text-anchor="middle">4. turda Leeds\'e elendik</text>')
        # alt istatistikler
        sy = y+body_h+6
        for k, (lbl, val) in enumerate([("TOP GOALSCORER", "E. Wahi · 11"), ("HIGHEST AVG RATING", "Danilo · 7.22"), ("MOST ASSISTS", "T. Magno · 7")]):
            o.append(f'<text x="{x+4}" y="{sy+k*20+8}" fill="{DIM}" font-size="6.5" font-weight="bold">{lbl}</text>')
            o.append(f'<text x="{x+4}" y="{sy+k*20+17}" fill="{TXT}" font-size="7.5">{val}</text>')
        o.append(f'<text x="{x+4}" y="{H-10}" fill="{DIM}" font-size="7">[Team Stats] [Player Stats] [Rules]</text>')
    o.append('</svg>')
    return "\n".join(o)

def scouting():
    W, H = 900, 540
    o = frame(W, H, "Şema 9 — SCOUTING (tek ekran)")
    sidebar(o, 10, 36, H-46, "Scouting")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    # üst bilgi şeridi
    o.append(f'<rect x="{x0}" y="{y0}" width="{cw}" height="40" fill="{PANEL}" stroke="{LINE}"/>')
    info = [("TRANSFER WINDOW","● Açık · 1 gün"),("SCOUTING RANGE","Avrupa ▾"),("SCOUTING BUDGET","£150K"),("TRANSFER BUDGET","£12.5M"),("WAGE BUDGET","£4.6M p/w")]
    for i, (k, v) in enumerate(info):
        xx = x0 + 8 + i*(cw/5)
        o.append(f'<text x="{xx}" y="{y0+14}" fill="{DIM}" font-size="7.5" font-weight="bold">{k}</text>')
        o.append(f'<text x="{xx}" y="{y0+30}" fill="{"#4cd964" if "Açık" in v else TXT}" font-size="10">{v}</text>')
    y = y0+48
    # sol: odaklar
    lw = 190
    box(o, x0, y, lw, 200, "RECRUITMENT FOCUSES", [], "[+]")
    for k, f in enumerate(["İngiltere · Kanat · ≤23","Almanya · CB · ≤25","Portekiz · Tüm mevki · ≤21","Hollanda · ST","Arjantin · Tüm mevki"]):
        yy = y+28+k*26
        o.append(f'<rect x="{x0+6}" y="{yy}" width="{lw-12}" height="20" rx="3" fill="#3a3a44"/>')
        o.append(f'<text x="{x0+12}" y="{yy+14}" fill="{TXT}" font-size="8">{f}</text>')
        o.append(f'<text x="{x0+lw-10}" y="{yy+14}" fill="{DIM}" font-size="8" text-anchor="end">› ✎ ✕</text>')
    box(o, x0, y+208, lw, H-y-218, "SCOUTING COVERAGE", ["", "", "", "", "", "", "   [dünya haritası —", "    taranan bölgeler renkli]"], "[?]")
    o.append(f'<ellipse cx="{x0+lw/2}" cy="{y+208+70}" rx="70" ry="38" fill="#2b3a55"/>')
    o.append(f'<ellipse cx="{x0+lw/2+10}" cy="{y+208+60}" rx="18" ry="12" fill="{ACC}"/>')
    # sağ: öneriler tablosu
    tx = x0+lw+8; tw = cw-lw-8
    o.append(f'<rect x="{tx}" y="{y}" width="{tw}" height="{H-y-10}" fill="{PANEL}" stroke="{LINE}"/>')
    o.append(f'<text x="{tx+6}" y="{y+14}" fill="{ACC}" font-size="11" font-weight="bold">SCOUTING RECOMMENDATIONS</text>')
    o.append(f'<text x="{tx+tw-6}" y="{y+14}" fill="{DIM}" font-size="11" text-anchor="end">[+]</text>')
    hdr = [("INF",0),("NAME / KULÜP",34),("POS",190),("AGE",250),("TYPE",275),("VALUE",370),("REC",440),("KNOWLEDGE",470)]
    for t, dx in hdr: o.append(f'<text x="{tx+6+dx}" y="{y+30}" fill="{DIM}" font-size="7" font-weight="bold">{t}</text>')
    rows = [("","L. McCabe / Bristol City","M/AM (C)","21","Rapor istendi","Satılık değil","B-","Kapsamlı"),
            ("Wnt","S. Amo-Ameyaw / Southampton","AM (RL), ST","21","Odak (öncelik)","£29M–£35M","B","Kapsamlı"),
            ("","K. Konaté / Chelsea","ST (C)","23","Odak (öncelik)","£105M–£122M","B-","Kapsamlı"),
            ("Loa","C. McLennan / Middlesbrough","AM (RL)","18","Rapor istendi","£12.5M–£17.5M","B-","Kapsamlı"),
            ("Bid","J. Byrne / Norwich","D (RC), DM","20","Rapor istendi","£5.4M–£6.6M","B+","Kapsamlı"),
            ("","L. Yoro / LOSC","D (C)","22","Menajer teklifi","£72M–£89M","A-","Sınırlı"),
            ("","J. Veloso / FC Porto","M (C), AM","19","Menajer teklifi","£11.5M–£14M","B-","Az"),
            ("Wnt","Óscar / Valencia","DM, M (C)","19","Menajer teklifi","£14.5M","B-","Kapsamlı"),
            ("Wnt","S. Pavlović / R. Madrid","D (C)","26","Odak (öncelik)","£58M–£82M","A","Kapsamlı"),
            ("Loa","K. Gierczak / Wolfsburg","ST (C)","18","Rapor istendi","£140K–£1.4M","B-","Kapsamlı")]
    for r, row in enumerate(rows):
        yy = y+44+r*30
        if r%2==0: o.append(f'<rect x="{tx+1}" y="{yy-10}" width="{tw-2}" height="30" fill="#242428"/>')
        if row[0]:
            col = {"Wnt":"#2f6f4f","Loa":"#2f6f4f","Bid":"#6f6f2f"}[row[0]]
            o.append(f'<rect x="{tx+4}" y="{yy-6}" width="22" height="12" rx="2" fill="{col}"/><text x="{tx+15}" y="{yy+3}" fill="#fff" font-size="6.5" text-anchor="middle">{row[0]}</text>')
        name, club = row[1].split(" / ")
        o.append(f'<text x="{tx+6+34}" y="{yy}" fill="{TXT}" font-size="8">{name}</text>')
        o.append(f'<text x="{tx+6+34}" y="{yy+11}" fill="{DIM}" font-size="7">{club}</text>')
        for (t, dx), v in zip(hdr[2:6], row[2:6]):
            o.append(f'<text x="{tx+6+dx}" y="{yy+4}" fill="{DIM}" font-size="7.5">{v}</text>')
        rec = row[6]; rc = "#4cd964" if rec.startswith("A") else "#e0c060"
        o.append(f'<circle cx="{tx+6+448}" cy="{yy+1}" r="8" fill="none" stroke="{rc}" stroke-width="1.5"/>')
        o.append(f'<text x="{tx+6+448}" y="{yy+4}" fill="{rc}" font-size="7" text-anchor="middle" font-weight="bold">{rec}</text>')
        o.append(f'<text x="{tx+6+470}" y="{yy+4}" fill="{DIM}" font-size="7.5">{row[7]}</text>')
    o.append('</svg>')
    return "\n".join(o)

def transfers():
    W, H = 900, 480
    o = frame(W, H, "Şema 10 — TRANSFERS / Transfer Centre (sekmeler: Transfer Centre · Clauses)")
    sidebar(o, 10, 36, H-46, "Transfers")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    tabs(o, x0, y0, cw, ["Transfer Centre","Clauses"], "Transfer Centre")
    y = y0+34
    o.append(f'<rect x="{x0}" y="{y}" width="{cw}" height="40" fill="{PANEL}" stroke="{LINE}"/>')
    info = [("SORUMLU","Menajer Adı"),("SCOUTING CENTRE","19 öneri · 16 aktif"),("TRANSFER BUDGET","£12.5M (gelecek: £19.6M)"),("WAGE BUDGET","£310K p/w kullanılabilir")]
    for i, (k, v) in enumerate(info):
        xx = x0 + 8 + i*(cw/4)
        o.append(f'<text x="{xx}" y="{y+14}" fill="{DIM}" font-size="7.5" font-weight="bold">{k}</text>')
        o.append(f'<text x="{xx}" y="{y+30}" fill="{TXT}" font-size="9.5">{v}</text>')
    y += 48
    o.append(f'<text x="{x0+4}" y="{y+10}" fill="{ACC}" font-size="10" font-weight="bold">CLAUSES › 1 madde alınıp satılabilir</text>')
    o.append(f'<text x="{x0+cw-4}" y="{y+10}" fill="{DIM}" font-size="10" text-anchor="end">[?]</text>')
    o.append(f'<rect x="{x0+4}" y="{y+16}" width="150" height="30" rx="3" fill="{PANEL}" stroke="{LINE}"/>')
    o.append(f'<text x="{x0+12}" y="{y+29}" fill="{TXT}" font-size="8.5">K. Ashmore</text><text x="{x0+12}" y="{y+40}" fill="{DIM}" font-size="7.5">%30 satış payı ›</text>')
    y += 58
    o.append(f'<text x="{x0+4}" y="{y+10}" fill="{ACC}" font-size="10" font-weight="bold">TRANSFER ACTIVITY</text>')
    o.append(f'<text x="{x0+cw-4}" y="{y+10}" fill="{DIM}" font-size="8" text-anchor="end">☐ Hide Inactive Deals   [Show Filters]   [+]</text>')
    y += 18
    for i, (t, act) in enumerate([("All",True),("In",False),("Out",False)]):
        xx = x0+8+i*40
        if act: o.append(f'<rect x="{xx-4}" y="{y+12}" width="30" height="2" fill="{ACC}"/>')
        o.append(f'<text x="{xx}" y="{y+9}" fill="{TXT if act else DIM}" font-size="9">{t}</text>')
    y += 20
    hdr = [("NAME",0),("CLUB",200),("POSITION",340),("STATUS",480),("COST",600),("",680)]
    for t, dx in hdr: o.append(f'<text x="{x0+6+dx}" y="{y+10}" fill="{DIM}" font-size="7.5" font-weight="bold">{t}</text>')
    y += 16
    groups = [("DEFANS", [("S. Bajčetić · 23 · Kiralık","5 teklif","DM · Defensive Midfielder","Teklifler bekliyor","—","#5a2a2a"),
                          ("M. Guéhi · 27 · Bonservis","Arsenal","D (C)","Karşı teklif geldi","£71M","#2b3a55")]),
              ("ORTA SAHA", [("Óscar · 19 · Bonservis (gelen)","Valencia","DM, M (C)","Görüşme sürüyor","£14.5M","#2f4f3f")])]
    for gname, rows in groups:
        o.append(f'<text x="{x0+6}" y="{y+10}" fill="{DIM}" font-size="7.5" font-weight="bold">{gname}</text>'); y += 14
        for r in rows:
            o.append(f'<rect x="{x0}" y="{y}" width="{cw}" height="26" fill="{r[5]}"/>')
            for (t, dx), v in zip(hdr[:5], r[:5]):
                o.append(f'<text x="{x0+6+dx}" y="{y+16}" fill="{TXT if t=="NAME" else DIM}" font-size="8.5">{v}</text>')
            o.append(f'<text x="{x0+6+680}" y="{y+17}" fill="{DIM}" font-size="10">✓  ◔  ✕   ›</text>')
            y += 28
    o.append(f'<rect x="{x0}" y="{H-28}" width="{cw}" height="18" fill="{PANEL}" stroke="{LINE}"/>')
    o.append(f'<text x="{x0+cw-6}" y="{H-15}" fill="{DIM}" font-size="8" text-anchor="end">Potansiyel maaş tasarrufu: £47K p/w · Potansiyel transfer geliri: £550K   [?]</text>')
    o.append('</svg>')
    return "\n".join(o)

def finances():
    W, H = 900, 560
    o = frame(W, H, "Şema 11 — FINANCES / Summary (tüm sekmeler alınır)")
    sidebar(o, 10, 36, H-46, "Finances")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    tabs(o, x0, y0, cw, ["Summary","Income","Expenditure","Wages","FFP","Debt/Loans","Sponsors","Projection"], "Summary")
    y = y0+34; rw = 160; mw = cw-rw-8
    import random; random.seed(7)
    def area(x, yy, w, h, title, val, col, neg=False, mark="[+]", gh=None):
        gh = gh or h
        o.append(f'<rect x="{x}" y="{yy}" width="{w}" height="{h}" fill="{PANEL}" stroke="{LINE}"/>')
        o.append(f'<text x="{x+8}" y="{yy+14}" fill="{ACC}" font-size="9" font-weight="bold">{title}</text>')
        o.append(f'<text x="{x+8}" y="{yy+28}" fill="{"#ff7b72" if neg else TXT}" font-size="11" font-weight="bold">{val}</text>')
        o.append(f'<text x="{x+w-8}" y="{yy+14}" fill="{DIM}" font-size="9" text-anchor="end">{mark}</text>')
        pts = []; n = 24
        for k in range(n):
            px = x+10+k*(w-20)/(n-1); py = yy+gh-10-random.randint(5, gh-50)
            pts.append(f"{px},{py}")
        path = f"M{x+10},{yy+gh-10} L" + " L".join(pts) + f" L{x+w-10},{yy+gh-10} Z"
        o.append(f'<path d="{path}" fill="{col}" opacity="0.8"/>')
        o.append(f'<text x="{x+10}" y="{yy+gh-2}" fill="{DIM}" font-size="6.5">Tem 2026            Oca 2027            Tem 2027            Oca 2028</text>')
    area(x0, y, mw, 110, "OVERALL BALANCE", "£18,420,000", "#d94c7a")
    area(x0, y+118, mw, 100, "PROFIT / LOSS · bu ay: (£2.3M) · bu sezon: £4.1M · geçen sezon: £9.8M", "", "#a05bd1")
    hw = (mw-8)/2
    area(x0, y+226, hw, 150, "INCOME THIS MONTH", "£6,120,000", "#bbb", gh=88)
    area(x0+hw+8, y+226, hw, 150, "EXPENDITURE THIS MONTH", "£8,440,000", "#6cbf3a", gh=88)
    inc = ["Gate Receipts £1.1M","Season Tickets £0","TV Revenue £3.2M","Merchandising £0.9M","Players Sold £0","Prize Money £0.9M"]
    exp = ["Player Wages £5.6M","Bonuses £0.8M","Staff Wages £0.6M","Non-Football £0.3M","Transfer Exp. £1.1M"]
    for k, t in enumerate(inc): o.append(f'<text x="{x0+8+(k%2)*(hw/2)}" y="{y+226+100+(k//2)*10}" fill="{DIM}" font-size="6.5">{t}</text>')
    for k, t in enumerate(exp): o.append(f'<text x="{x0+hw+16+(k%2)*(hw/2)}" y="{y+226+100+(k//2)*10}" fill="{DIM}" font-size="6.5">{t}</text>')
    # FFP
    fy = y+384
    o.append(f'<text x="{x0}" y="{fy+8}" fill="{ACC}" font-size="9" font-weight="bold">FINANCIAL FAIR PLAY PROGRESS  [?]</text>')
    for k, t in enumerate(["Süper Lig 2027/28 — kurallara uyumlu ✓", "UEFA 2027/28 — kurallara uyumlu ✓"]):
        o.append(f'<rect x="{x0+k*(hw+8)}" y="{fy+14}" width="{hw}" height="26" fill="#1f7a4f"/>')
        o.append(f'<text x="{x0+k*(hw+8)+8}" y="{fy+31}" fill="#fff" font-size="8">{t}</text>')
    # sağ panel
    rx = x0+mw+8
    box(o, rx, y, rw, H-y-10, "BUDGETS", ["TRANSFER BUDGET", "£12.5M", " başlangıç £25M; satış", " gelirinin %100'ü eklenir", "", "WAGE BUDGET", "£4.67M p/w", " harcanan £4.36M p/w", "", "SCOUTING BUDGET", "£150K", "", "ADJUST BUDGETS", "[Make Budget Adjustment ▾]", "[Make Board Request ▾]", "", "KREDİ", " kalan £8M · %6 · 3 yıl"], "[+]")
    o.append('</svg>')
    return "\n".join(o)

def player():
    W, H = 900, 620
    o = frame(W, H, "Şema 12 — OYUNCU sayfası (Player › Overview; listeden tıklayınca açılır, ‹ ile geri)")
    sidebar(o, 10, 36, H-46, "Squad")
    topbar(o, 170, 36, W-180)
    x0, y0, cw = 170, 90, W-180
    # başlık
    o.append(f'<rect x="{x0}" y="{y0}" width="22" height="22" rx="3" fill="#3a3a44" stroke="{LINE}"/><text x="{x0+11}" y="{y0+16}" fill="{TXT}" text-anchor="middle" font-size="14">‹</text>')
    o.append(f'<text x="{x0+30}" y="{y0+12}" fill="{TXT}" font-size="14" font-weight="bold">Armel Bella-Kotchap</text>')
    o.append(f'<text x="{x0+30}" y="{y0+24}" fill="{DIM}" font-size="9">D (C)  ·  Aston Villa  ·  26 years old  ·  Germany   (alt sekme yok; FM’in Contract/Transfer/Development/Reports/History sekmeleri [?])</text>')
    g = 8
    # üst kartlar
    y = y0+32; h = 62; c3 = (cw-2*g)/3
    box(o, x0, y, c3, h, "IDENTITY", ["[photo] Germany · 26 years old", "190 cm · 87 kg · caps: —"], "[+]")
    box(o, x0+c3+g, y, c3, h, "CONTRACT", ["Aston Villa · value: —", "wage: — · until: — · status: —"], "[~]")
    box(o, x0+2*(c3+g), y, c3, h, "COACH SUMMARY", ["★★★½☆  Regular who could still improve", "POTENTIAL ABILITY  ★★★★☆ (mavi)"], "[+]")
    # orta
    y += h+g; h2 = 232; lw, rw = 150, 140; mw = cw-lw-rw-2*g
    box(o, x0, y, lw, h2, "POSITIONS", [], "[+]")
    px, py, pw, ph = x0+20, y+26, lw-40, 140
    o.append(f'<rect x="{px}" y="{py}" width="{pw}" height="{ph}" fill="#1e4a2e" stroke="#7aa"/>')
    o.append(f'<line x1="{px}" y1="{py+ph/2}" x2="{px+pw}" y2="{py+ph/2}" stroke="#7aa"/><circle cx="{px+pw/2}" cy="{py+ph/2}" r="14" fill="none" stroke="#7aa"/>')
    o.append(f'<rect x="{px+pw*0.22}" y="{py}" width="{pw*0.56}" height="{ph*0.15}" fill="none" stroke="#7aa"/><rect x="{px+pw*0.22}" y="{py+ph*0.85}" width="{pw*0.56}" height="{ph*0.15}" fill="none" stroke="#7aa"/>')
    o.append(f'<circle cx="{px+pw/2}" cy="{py+ph*0.80}" r="6" fill="{GRN}" stroke="#fff" stroke-width="1.5"/>')
    o.append(f'<circle cx="{px+pw*0.84}" cy="{py+ph*0.78}" r="4" fill="{ACC}"/>')
    o.append(f'<text x="{x0+lw/2}" y="{py+ph+14}" fill="{DIM}" font-size="9" text-anchor="middle">D (RC)</text>')
    o.append(f'<text x="{x0+8}" y="{py+ph+34}" fill="{DIM}" font-size="9" font-weight="bold">ROLE AND DUTY</text>')
    o.append(f'<text x="{x0+8}" y="{py+ph+48}" fill="{DIM}" font-size="8">Tactics ile gelecek</text>')
    # nitelikler
    mx = x0+lw+g
    box(o, mx, y, mw, h2, "ATTRIBUTES (1–20; GK: Goalkeeping block)", [], "[+]")
    cols = [("TECHNICAL", ["Ball Control 11", "Crossing 7", "Dribbling 11", "Finishing 6", "Free Kick Accuracy 4", "Heading 15", "Long Passing 12", "Long Shots 7", "Marking 15", "Penalties 6", "Short Passing 14", "Tackling 14"]),
            ("MENTAL", ["Aggression 10", "Anticipation 1", "Bravery 1", "Composure 12", "Concentration 1", "Decisions 1", "Determination 1", "Flair 1", "Leadership 1", "Positioning 8", "Teamwork 1", "Vision 9", "Work Rate 1"]),
            ("PHYSICAL", ["Acceleration 14", "Agility 12", "Balance 15", "Jumping 16", "Sprint Speed 16", "Stamina 12", "Strength 16", "", "Height 190 cm", "Weight 87 kg"])]
    colw = (mw-16)/3
    for k, (t, lines) in enumerate(cols):
        cx = mx+8+k*colw
        o.append(f'<text x="{cx}" y="{y+34}" fill="{DIM}" font-size="9" font-weight="bold">{t}</text>')
        for i, l in enumerate(lines):
            if not l: continue
            v = int(l.split()[-1].replace("cm","").replace("kg","")) if l.split()[-1].isdigit() else None
            if v is not None:
                col = GRN if v >= 15 else ("#e0c060" if v >= 10 else "#ff7b72")
                o.append(f'<rect x="{cx}" y="{y+40+i*11.6}" width="{(colw-10)*v/20}" height="10" fill="{col}" opacity="0.18"/>')
                o.append(f'<text x="{cx+2}" y="{y+48+i*11.6}" fill="{TXT}" font-size="8">{" ".join(l.split()[:-1])}</text>')
                o.append(f'<text x="{cx+colw-12}" y="{y+48+i*11.6}" fill="{col}" font-size="8" font-weight="bold" text-anchor="end">{v}</text>')
            else:
                o.append(f'<text x="{cx+2}" y="{y+48+i*11.6}" fill="{DIM}" font-size="8">{l}</text>')
    o.append(f'<text x="{mx+mw-8}" y="{y+h2-6}" fill="{DIM}" font-size="8" text-anchor="end">OVR ve PAC/SHO/… yok — yalnızca ham nitelikler (EA İngilizce adları), 1–20, değer çubuğu</text>')
    # sağ bilgi
    rx = mx+mw+g
    box(o, rx, y, rw, h2, "INFO", ["PREFERRED FOOT", " Right · weak foot ★★★", "SKILL MOVES ★★", "REPUTATION  —  [~]", "PERSONALITY —  [~]", "MEDIA DESC. —  [~]", "PLAYER TRAITS", " • Aerial Fortress", " • Bruiser", " (EA play style'ları)"], "[+]")
    # widget satırı 1
    y += h2+g; h3 = 92; c4 = (cw-3*g)/4
    box(o, x0, y, c4, h3, "FITNESS", ["Fully fit", "Condition 100% ▮▮▮▮▮▮▮▮", "Match sharpness 50% ▮▮▮▮▯▯▯▯", "Injury risk: —"], "[+]")
    box(o, x0+c4+g, y, c4, h3, "TRAINING", ["Training focus: —", "Intensity: — · rating: —", "(Training ile gelecek)"], "[~]")
    box(o, x0+2*(c4+g), y, c4, h3, "CONTRACT", ["Wage: — p/w", "Bonuses / clauses: —", "Expires: — (finans ile)"], "[~]")
    box(o, x0+3*(c4+g), y, c4, h3, "BANS", ["No bans", "Lig/Kupa/UEFA kart", "sayaçları (maç motoru)"], "[~]")
    # widget satırı 2
    y += h3+g; h4 = H-y-16; c3b = (cw-2*g)/3
    box(o, x0, y, c3b, h4, "FORM", ["▁▃▅▂▆▇▅  son maç puanları", "Av. rating — · 0 goals · 0 assists"], "[+]")
    box(o, x0+c3b+g, y, c3b, h4, "SEASON STATS", ["COMPETITION  APPS GLS AST AVR", "Süper Lig      0   0   0   —", "Cup 1 / Cup 2 / UEFA  —"], "[+]")
    box(o, x0+2*(c3b+g), y, c3b, h4, "TRANSFER STATUS", ["Not transfer listed", "Loan: — · instructions: —"], "[~]")
    o.append(f'<text x="{x0+cw-6}" y="{H-4}" fill="{DIM}" font-size="8" text-anchor="end">Alınmayan FM widget’ları: Dynamics · Biography · Playing Time Pathway · Plans · Career Stats</text>')
    o.append('</svg>')
    return "\n".join(o)

if __name__ == "__main__":
    import sys
    parts = {"genel": genel(), "home": home(), "inbox": inbox(), "squad": squad(), "tactics": tactics(), "staff": staff(), "schedule": schedule(), "competitions": competitions(), "scouting": scouting(), "transfers": transfers(), "finances": finances(), "player": player()}
    for k, v in parts.items():
        open(f"sema_{k}.svg", "w", encoding="utf-8").write(v)
    print("svg yazıldı")
