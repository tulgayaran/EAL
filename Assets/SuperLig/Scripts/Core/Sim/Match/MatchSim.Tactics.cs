using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        public int SubsLeft(int team) => _t[team].SubsLeft;
        /// <summary>Kalan oyun içi değişiklik duraklaması (devre arası ve açık duraklama sayılmaz).</summary>
        public int SubWindowsLeft(int team) => _t[team].WindowsLeft;
        /// <summary>Şu an değişiklik yapılabilir mi: hak var ve (devre arası, açık duraklama ya da kalan duraklama).</summary>
        public bool CanSubNow(int team) => CanSub(_t[team]);
        public MatchRatings.Dials Dials(int team) => _t[team].D;

        /// <summary>Takımın yürürlükteki taktiği (stil, mentalite, yerleşmiş talimatlar) ve henüz yerleşmemiş talimat paketi (−1: yok).</summary>
        public Tactic TacticOf(int team) => _t[team].In.Tactic;
        /// <summary>Takımın oynadığı hazır taktik (kulübün yuvası 0–2; −1: hazır taktik yok ya da stil maç içinde elle değiştirildi).</summary>
        public int PresetOf(int team) => _t[team].Preset;
        /// <summary>Takımın şu an oynadığı dizilişin sırası (Lineup.Formations; insan kulübünde ardından kayıtlı özel dizilişleri; −1: ikisinden de olmayan şekil). TrackTactics her adımda günceller.</summary>
        public int FormationOf(int team) => _t[team].FormIdx;
        /// <summary>Hazır taktiğin maçtaki hâli (stil, mentalite, aşinalık, talimatlar; kurulmamış / yok: null) — maç içi taktik penceresi.</summary>
        public Tactic PresetTactic(int team, int slot) { var ps = _t[team].In.Presets; return ps != null && slot >= 0 && slot < ps.Length ? ps[slot] : null; }
        public long PendingInstructions(int team) => _t[team].PendingInstr;
        // Zamanlar motorun maç saniyesidir. İletim komutun kabul edildiği
        // pozisyonda başlar. Tahmin, yürütülebilen ilk simülasyon adımıdır.
        public (double sent, double due, double active, double replaces, double cancelled) InstructionTimes(int team)
        {
            var t = _t[team];
            double due = t.PendingInstr < 0 ? -1 : Math.Ceiling(t.PendingInstrAt / Dt) * Dt;
            return (t.InstrSentAt, due, t.InstrActiveAt, t.InstrReplaces, t.InstrCancelledAt);
        }

        private void CancelInstructions(TS t)
        {
            if (t.PendingInstr < 0) return;
            t.PendingInstr = -1;
            t.PendingInstrAt = -1;
            t.InstrCancelledAt = _tm;
            TacLog(t.Index, "INSTRUCTIONS", "pending change cancelled, current instructions retained");
        }

        /// <summary>İnsan takımının doldurulmamış boşlukları (sakatlanıp çıkan oyuncu, yeri): menajer yedeği bu oyuncunun "yerine" sokar — ApplySub(team, sakatın kimliği, yedek).</summary>
        public IEnumerable<(int playerId, string slot, bool gk)> Gaps(int team)
        {
            var t = _t[team];
            return t.Gaps.Select(g => (g.P.Id, HoleOf(t, g), g.Gk));   // kalede duran sakatlandıysa boş yer kaleye geçenin eski yeridir
        }
        /// <summary>Boşluğun yeri: kalede duran oyuncu çıktıysa kaleye geçenin boşalttığı yer (Holes), değilse çıkanın yeri. Gaps bunu bildirir, FillGap yedeği buraya koyar.</summary>
        private static string HoleOf(TS t, PS g) => t.Holes.TryGetValue(g.P.Id, out var h) ? h : g.Slot;
        /// <summary>Kalede duranı sakatlanıp çıkanların boşluk yerleri (oyuncu kimliği → yer; doldurulduktan sonra da kalır — ekran bekleyen değişikliği gösterim saatine kadar bununla yerleştirir).</summary>
        public IReadOnlyDictionary<int, string> HolesOf(int team) => _t[team].Holes;

        /// <summary>Maç içi mevki değişikliği: sahadaki oyuncu başka bir yere (boş yer ya da yer değiştirme — ikincisi iki komut). Kaleyi kim tutuyorsa kaleci odur (karar: menajer istediği oyuncuyu
        /// kaleye geçirir, kaleci de sahaya çıkabilir — Gk yerle gelir). Ev yerleri (şekil) yeniden kurulur, yer aşinalığı ve kanat rolleri yenilenir.</summary>
        public bool ApplyMove(int team, int playerId, string slotCode)
        {
            var t = _t[team]; var slot = slotCode == null ? null : Lineup.Slot(slotCode);
            var p = t.All.FirstOrDefault(x => x.P.Id == playerId && x.OnPitch);
            if (p == null || slot == null) return false;
            if (p.Slot == slotCode) return true;
            PlaceInSlot(p, slot);
            if (!_placing) RefreshShape(t);
            Emit(MatchEventType.Substitution, team, player: p.P.Id, text: slot.IsGk ? $"{Surname(p.P.Name)} goes in goal" : $"{Surname(p.P.Name)} moves to {slotCode}");
            if (_halfKick && !_placing) HalfKickReshape();
            return true;
        }

        /// <summary>Oyun kuralı: takım yedi kişinin altına inemez — sakatı yerine oyuncu almadan oyundan alma (ApplyWithdraw) bu sınırda reddedilir.</summary>
        public const int MinMen = 7;
        /// <summary>Sakatı yerine oyuncu almadan oyundan alma (insan takımı; MatchWithdrawCommand, Kind 7): yalnız sahada sakatlıkla (çok hafif / hafif) oynamayı sürdüren oyuncu. Değişiklik hakkı ve duraklama harcamaz;
        /// oyuncu çıkar, yeri boşluk olur (Gaps — hak ve duraklama kaldıysa sonradan yedekle doldurulur: ApplySub(out = onun kimliği)), takım eksik oynar (RefreshMenDials). Kalede duruyorsa
        /// (kaleci ya da kaleye geçmiş saha oyuncusu) başka biri kaleye geçer (ReplaceKeeper), boşluk onun boşalttığı yerdir (Holes). Top ondaysa serbest kalır, ölü topta vurucuysa vuruş başkasına geçer.
        /// Olay akışına değişiklik olayı yazılır (sakatlık olayı değil: canlı ekran durmaz, LATEST SCORES'a girmez).</summary>
        private void WithdrawInjured(int team, int playerId)
        {
            var t = _t[team];
            var p = t.All.First(x => x.P.Id == playerId);
            p.OnPitch = false; p.Rec.OffTime = _tm; t.Gaps.Add(p);
            if (!_placing) { RefreshWide(t); ResetSupport(t); }
            RefreshMenDials();
            if (_taker == p && _restart != Restart.None) _taker = ListedTaker(t, _restart, _restartX, _restartY) ?? NearestTaker(t);
            Emit(MatchEventType.Substitution, team, player: p.P.Id, text: $"{Surname(p.P.Name)} goes off injured — {t.In.Name} down to {t.Men}");
        }

        /// <summary>Devre arasında (ikinci yarının başlama vuruşu beklenirken) değişiklik / mevki komutu uygulanınca: başlama vuruşu dizilişi yeni kadroyla yeniden kurulur ve herkes yerinde başlar
        /// (giren oyuncu taç çizgisinden koşmaz); izlenen maçta devre arası karesi de yenilenir (ekran ikinci yarıyı yeni kadroyla açar).</summary>
        private void HalfKickReshape()
        {
            _taker = KickOffTaker(_restartTeam);
            foreach (var t in _t) KickOffShape(t, t.Index == _restartTeam);
            foreach (var t in _t) foreach (var p in t.Pitch) { p.X = Gx(t.Index, p.KX); p.Y = Gy(t.Index, p.KY); p.TX = p.X; p.TY = p.Y; p.VX = p.VY = 0; }
            if (KeepFrames && Frames.Count > 0)
            {
                var f = Frames[Frames.Count - 1];
                for (int i = 0; i < _all.Count && i < f.X.Length; i++) { var p = _all[i]; f.X[i] = p.OnPitch ? (float)p.X : -1f; f.Y[i] = p.OnPitch ? (float)p.Y : -1f; f.TX[i] = (float)p.TX; f.TY[i] = (float)p.TY; }
            }
        }


        /// <summary>Maç içi talimat değişikliği (15 talimat, Tactic.PackInstructions): hemen değil, 3–5 maç dakikası sonra (motorun kurasıyla) yerleşir — oyuncular yeni talimatı sahada ancak böyle alır. Aynı komut iki kez gelirse süre yeniden başlamaz.</summary>
        public void ApplyInstructions(int team, int a, int b) => ApplyInstructions(team, (long)a | ((long)b << 30));
        public void ApplyInstructions(int team, long packed)
        {
            var t = _t[team];
            var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 };
            if (t.PendingInstr == packed) return;
            if (tac.PackInstructions() == packed)
            {
                CancelInstructions(t);
                return;
            }
            t.InstrReplaces = t.PendingInstr >= 0 ? t.InstrSentAt : -1;
            t.InstrSentAt = _tm;
            t.InstrActiveAt = t.InstrCancelledAt = -1;
            t.PendingInstr = packed; t.PendingInstrAt = _tm + 180 + Rnd() * 120;
            var want = Tactic.UnpackInstructions(packed); var ch = new List<string>();
            for (int i = 0; i < Tactic.InstructionCount; i++) if (want[i] != tac.Instr[i]) ch.Add($"{Tactic.InstructionLabel((Instruction)i)} {Tactic.LevelLabel((Instruction)i, tac.Instr[i])} → {Tactic.LevelLabel((Instruction)i, want[i])}");
            var proj = new Tactic { Style = tac.Style, Mentality = tac.Mentality, Familiarity = tac.Familiarity, Instr = want };
            TacLog(team, "INSTRUCTIONS", (t.InstrReplaces >= 0 ? "replaced pending order · " : "") + string.Join(", ", ch) + $" · reaches the players in {(t.PendingInstrAt - _tm) / 60.0:0.0} min · dials then: {DialDiff(t.BaseD, MatchRatings.DialsOf(proj))}");
        }
        private void SettleInstructions(TS t)
        {
            if (t.PendingInstr < 0) return;
            t.InstrActiveAt = _tm;
            var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 }; var d0 = t.D.Clone();
            if (tac.PackInstructions() != t.PendingInstr) ResetSupport(t);
            tac.Instr = Tactic.UnpackInstructions(t.PendingInstr); t.In.Tactic = tac; t.BaseD = MatchRatings.DialsOf(tac); t.PendingInstr = -1; t.PendingInstrAt = -1; RefreshMenDials();
            Emit(MatchEventType.Substitution, t.Index, text: $"{t.In.Name}: new instructions take effect", secret: true);   // gizli: yorum şeridinde yok
            TacLog(t.Index, "IN EFFECT", "instructions now in play · " + DialDiff(d0, t.D));
        }

        /// <summary>Menajer çevrimdışı (MatchTakeoverCommand, Kind 5): takım bu andan yapay zekâ kulübü gibi yönetilir — yorgunluk değişiklikleri (AutoSubs), skora göre mentalite / talimat / bağırış (AiManage; profil kulübün AiProfile'ı),
        /// sakatlıkta hemen değişiklik (InjuryCheck). Taban: takımın o anki mentalitesi ve talimatları (menajerin bıraktığı yerden). Sakatlıkla boş kalmış yerler (Gaps) uygun yedek varsa hemen doldurulur. Olay akışına ve taktik kaydına yazılır.</summary>
        public void ApplyTakeover(int team)
        {
            var t = _t[team]; if (!t.In.Human) return;
            t.In.Human = false;
            t.AiBaseMent = t.In.Tactic?.Mentality ?? Mentality.Balanced; t.AiBaseInstr = t.In.Tactic?.InstrCopy() ?? new int[Tactic.InstructionCount]; t.AiNext = _tm; t.LastSubCheck = -1e9;
            t.LastReviewStop = -1;
            TakeOverChanges(t);
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: the assistant takes charge — manager offline");
            TacLog(team, "TAKEOVER", "manager offline — AI in charge from here (fatigue substitutions, mentality and instructions for the score; today's instructions as the base)");
        }

        /// <summary>Oynanan diziliş, stil ve mentaliteye göre saha içi uyumu yenile.</summary>
        private void RefreshFamiliarity(TS t, string why)
        {
            var fam = t.In.Fam; var tac = t.In.Tactic; if (fam == null || tac == null) return;
            double f = fam.Combined(t.FormIdx, tac.Style, tac.Mentality), f0 = tac.Familiarity, c0 = t.Coord;
            if (Math.Abs(f - f0) < 1e-9) return;
            tac.Familiarity = f;
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, f)) / 100.0;
            if (why != null) TacLog(t.Index, "FAMILIARITY", $"{why} — familiarity {f0:0} → {f:0} (coordination ×{c0:0.000} → ×{t.Coord:0.000})");
        }

        public void ApplyTactic(int team, TacticStyle style, Mentality mentality)
        {
            var t = _t[team]; var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 }; var d0 = t.D.Clone(); double fam0 = tac.Familiarity, coord0 = t.Coord; var style0 = tac.Style; var ment0 = tac.Mentality;
            // İnsan ve YZ için aynı hesap. Eski tek alanlı maç girdilerinde stil dizisi yedek olarak kalır.
            double fam = tac.Familiarity; var sf = t.In.StyleFamiliarity;
            if (t.In.Fam != null) fam = t.In.Fam.Combined(t.FormIdx, style, mentality);
            else if (style != tac.Style && sf != null && (int)style < sf.Length) fam = Math.Max(0, Math.Min(100, sf[(int)style]));
            var nt = new Tactic { Style = style, Mentality = mentality, Familiarity = fam, Instr = tac.InstrCopy(), Roles = tac.Roles.Copy() };
            t.In.Tactic = nt; t.BaseD = MatchRatings.DialsOf(nt); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, fam)) / 100.0;
            if (style != style0 || mentality != ment0) ResetSupport(t);
            if (style != style0) t.Preset = -1;   // stil elle değişti: artık hazır taktik değil (mentalite değişimi hazır taktiği bozmaz)
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: {Tactic.StyleLabel(style)} / {Tactic.MentalityLabel(mentality)}", secret: true);   // gizli: yorum şeridinde yok
            TacLog(team, "TACTIC", (style != style0 ? $"style {Tactic.StyleLabel(style0)} → {Tactic.StyleLabel(style)}" : $"style {Tactic.StyleLabel(style)}") + (mentality != ment0 ? $", mentality {Tactic.MentalityLabel(ment0)} → {Tactic.MentalityLabel(mentality)}" : $", mentality {Tactic.MentalityLabel(mentality)}")
                + (Math.Abs(fam - fam0) > 0.01 ? $" · familiarity {fam0:0} → {fam:0} (coordination ×{coord0:0.000} → ×{t.Coord:0.000})" : $" · familiarity {fam:0}") + " · " + DialDiff(d0, t.D));
        }

        /// <summary>HAZIR TAKTİĞE GEÇİŞ (kulübün üç taktik yuvasından biri; yalnız insan takımı — MatchTeamInput.Presets): stil ve mentalite o yuvanınki olur; aşinalık kulübün o seçeneklerdeki değerlerinin
        /// birleşik puanıdır (yuvanın kendi aşinalığı yoktur — elle stil / mentalite değiştirmekle aynı hesap). Yuvanın talimatları şimdikinden farklıysa olağan kuralla 3–5 dakikada yerleşir (ApplyInstructions).
        /// Diziliş bu komutla değişmez: mevki komutlarıyla gelir (ApplyMove — maç içi taktik penceresi sahadaki oyuncuları yuvanın dizilişine oturtur). false: yuva yok / kurulmamış.</summary>
        public bool ApplyPreset(int team, int slot)
        {
            var t = _t[team]; var pre = t.In.Presets != null && slot >= 0 && slot < t.In.Presets.Length ? t.In.Presets[slot] : null;
            if (pre == null) return false;
            var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 }; var d0 = t.D.Clone(); double fam0 = tac.Familiarity, coord0 = t.Coord; var style0 = tac.Style; var ment0 = tac.Mentality;
            double fam = t.In.Fam != null ? t.In.Fam.Combined(t.FormIdx, pre.Style, pre.Mentality) : tac.Familiarity;   // yuvanın kendi aşinalığı yoktur: oynanan diziliş + yuvanın stili + mentalitesi (diziliş mevki komutlarıyla değişince TrackTactics yeniden hesaplar)
            var nt = new Tactic { Style = pre.Style, Mentality = pre.Mentality, Familiarity = fam, Instr = tac.InstrCopy(), Roles = pre.Roles.Copy() };
            t.In.Tactic = nt; t.BaseD = MatchRatings.DialsOf(nt); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, fam)) / 100.0;
            if (t.Preset != slot || pre.Style != style0 || pre.Mentality != ment0) ResetSupport(t);
            t.Preset = slot;
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: tactic {slot + 1} — {Tactic.StyleLabel(pre.Style)} / {Tactic.MentalityLabel(pre.Mentality)}", secret: true);   // gizli: yorum şeridinde yok
            TacLog(team, "TACTIC", $"tactic {slot + 1}: " + (pre.Style != style0 ? $"style {Tactic.StyleLabel(style0)} → {Tactic.StyleLabel(pre.Style)}" : $"style {Tactic.StyleLabel(pre.Style)}") + (pre.Mentality != ment0 ? $", mentality {Tactic.MentalityLabel(ment0)} → {Tactic.MentalityLabel(pre.Mentality)}" : $", mentality {Tactic.MentalityLabel(pre.Mentality)}")
                + $" · familiarity {fam0:0} → {fam:0} (coordination ×{coord0:0.000} → ×{t.Coord:0.000}) · " + DialDiff(d0, t.D));
            long want = pre.PackInstructions();
            if (t.PendingInstr >= 0 ? t.PendingInstr != want : nt.PackInstructions() != want) ApplyInstructions(team, want);   // yuvanın talimatları: 3–5 dk sonra yerleşir (aynıysa dokunulmaz)
            return true;
        }

        /// <summary>Kanat rolleri (dizilişten): bek ya da kanat beki (satır ≥ 3, sütun 0/4) kanadında satır ≤ 2'de kimse yoksa LoneWide (4-4-2 elması, 4-3-1-2, 3-5-2, 5-3-2); kanat hücumcusu (WideAtt) = satır ≤ 2 kanat oyuncusu ya da LoneWide bek.</summary>
        // Rol ve görev mevkiye aittir (PS.Job). Mevki değişince eski koşu
        // talebi ve destek noktası yeni göreve taşınmamalı.
        private void PlaceInSlot(PS p, PitchSlot slot)
        {
            p.Slot = slot.Code;
            p.Row = slot.Row; p.Col = slot.Col; p.Gk = slot.IsGk;
            p.Fam = MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(p.P, slot));
            p.LinkChangedAt = _tm;
            p.RunUntil = p.ReqUntil = p.ShakeUntil = p.RunOnUntil = -1e9;
            p.PendingThird = null;
            if (!p.Gk) p.GkHands = p.GkSweep = p.GkClaim = p.GkRush = false;
        }

        private static void RefreshShape(TS t)
        {
            var homes = Homes(t.Pitch.Select(q => q.Slot));
            foreach (var p in t.Pitch)
                if (homes.TryGetValue(p.Slot, out var home)) { p.HX = home.x; p.HY = home.y; }
            RefreshWide(t);
            ResetSupport(t);
        }

        private static void RefreshWide(TS t)
        {
            foreach (var p in t.Pitch)
            {
                bool wing = p.Col == 0 || p.Col == 4;
                p.LoneWide = wing && p.Row >= 3 && !p.Gk && !t.Pitch.Any(q => q != p && !q.Gk && q.Row <= 2 && q.Col == p.Col);
                p.WideAtt = wing && !p.Gk && (p.Row <= 2 || p.LoneWide);
            }
        }

        /// <summary>Diziliş ev yerleri (takım bakışı, metre): satır → x (kaleci 5 · defans 17 · DM 27 · orta 36 · hücum ortası 44 · forvet 52), sütun → y (kanatlar 9/59, ortadakiler eşit aralık).</summary>
        private static Dictionary<string, (double x, double y)> Homes(IEnumerable<string> slots)
        {
            var res = new Dictionary<string, (double, double)>();
            foreach (var g in slots.Where(Lineup.IsPitchCode).GroupBy(s => Lineup.Slot(s).Row))
            {
                double x = g.Key switch { 5 => 5, 4 => 17, 3 => 27, 2 => 37, 1 => 46, _ => 55 };   // satır yerleri (kendi kale 0): savunma 17, DM 27, orta 37, hücum ortası / kanat 46, forvet 55 — hücumda blok topla kayar, savunmada hat kuralları keser
                var codes = g.OrderBy(c => Lineup.Slot(c).Col).ToList();
                var inner = codes.Where(c => Lineup.Slot(c).Col != 0 && Lineup.Slot(c).Col != 4).ToList();
                foreach (var c in codes.Where(c => Lineup.Slot(c).Col == 0 || Lineup.Slot(c).Col == 4)) res[c] = (x, Lineup.Slot(c).Col == 0 ? 9 : 59);
                for (int i = 0; i < inner.Count; i++)
                {
                    double y = inner.Count == 1 ? 34 : inner.Count == 2 ? (i == 0 ? 23 : 45) : 16 + 36.0 * i / (inner.Count - 1);
                    if (g.Key == 5) y = 34;
                    res[inner[i]] = (x, y);
                }
            }
            return res;
        }

        /// <summary>Hücum odağı alanında mı (takımın Attacking focus talimatı): Left / Right wing → o kanattaki saha oyuncuları (ev yeri orta çizgiden 10 m+ o yanda); Both wings → iki kanat (ev yeri 14 m+ dışarıda ya da kanat hücumcusu);
        /// Through the middle → orta koridor (ev yeri 10 m içinde, satır ≤ 2: forvet, hücum ortası, orta saha); Mixed → kimse. Alan oyuncusu hücumda 3 m önde durur ve daha çok sürer; rakip onu daha erken ve daha sıkı alır (öngörülebilirlik).</summary>
        /// <summary>HÜCUM ŞEKLİNİN ENİ (karar: genişlik talimatı sahada gözle görülür; GameConfig.MatchWidthShape, MatchFocusSpread): ev yerlerinin orta çizgiye uzaklığı ve destek noktalarının yanal açıklığı
        /// × (MatchWidthShape[0] + MatchWidthShape[1] × W) × (1 + MatchFocusSpread × FocusWide) — Both wings takımı açar, Through the middle toplar.</summary>
        private double WidthK(MatchRatings.Dials d) => (_c.MatchWidthShape[0] + _c.MatchWidthShape[1] * d.Width) * (1 + _c.MatchFocusSpread * d.FocusWide);
        /// <summary>KANAT OYUNCUSUNUN ÇİZGİYE UZAKLIĞI (m; top orta / son üçlükteyken): MatchWidthWing[0] − MatchWidthWing[1] × W − MatchFocusWing × FocusWide, en az MatchWidthWing[2], en çok 22
        /// (19,4 − 20,8 W: Control Possession'da Very narrow 15 m · Normal 10 m · Very wide 5 m; Wing Play 2,8 m; Both wings MatchFocusWing (4) m daha dışarıda, Through the middle o kadar içeride).</summary>
        private double WingOff(MatchRatings.Dials d) => Clamp(_c.MatchWidthWing[0] - _c.MatchWidthWing[1] * d.Width - _c.MatchFocusWing * d.FocusWide, _c.MatchWidthWing[2], 22);
        private static bool InFocus(TS t, PS p)
        {
            // Görev ve markaj için diziliş sütunu esas. Pas tercihi alıcının o anki konumunu kullanır.
            // İkili forvetler ve üçlü savunmanın dış stoperleri kanat oyuncusu değildir.
            if (p.Gk) return false;
            var D = t.D;
            if (D.FocusSide != 0) return p.Col == (D.FocusSide < 0 ? 0 : 4);
            bool wing = p.Col == 0 || p.Col == 4;
            if (D.FocusWide > 0) return wing;
            if (D.FocusWide < 0) return !wing && p.Row <= 2;
            return false;
        }

        private bool CounterPlan(int team) =>
            _t[team].In.Tactic?.Style == TacticStyle.CounterAttack && !HoldShape(team);

        // Öndeki oyuncuların sayısı tek başına yeterli değil. Geniş kesilen
        // sahada veya uzakta bekleyen bir hat hâlâ ilerleme fırsatı bırakabilir.
        private bool BlockRestored(int team, double bx)
        {
            int ahead = 0, centre = 0, close = 0;
            foreach (var q in _t[1 - team].Pitch)
            {
                double dx = Gx(team, q.X) - bx;
                if (q.Gk || dx <= 1) continue;
                ahead++;
                if (Math.Abs(q.Y - 34) < 14) centre++;
                if (dx < 16 && Math.Abs(q.Y - _b.Y) < 17) close++;
            }
            return ahead >= 7 && centre >= 3 && close >= 2;
        }

        private bool _counterClosed;
        private void ReassessBreak(PS h)
        {
            if (!CounterPlan(h.Team) || _counterClosed || _tm - _turnoverAt < 2 ||
                !(BreakOn(h.Team) || CounterActive(h.Team)) || !BlockRestored(h.Team, Gx(h.Team, h.X))) return;
            _counterClosed = true;
            _brkLive = _brkOn = false;
            if (_pressBrokenTeam == h.Team) _pressBrokenTeam = -1;
            h.Own.Runners.Clear();
        }

        private bool HoldShape(int team) => _t[team].In.Tactic?.Get(Instruction.CounterAttack) < 0;

        /// <summary>KONTRA BAŞLAR MI (karar; GameConfig.MatchBreak*): top kazananın KENDİ YARI SAHASINDA, canlı oyunda (duran top değil, kaleci değil) kazanıldı ve rakip EKSİK YAKALANDI —
        /// topun kale tarafında (rakibin kendi kalesine doğru) en çok MatchBreakBehind + MatchBreakDial × (Counter − 0,5) × 2 rakip saha oyuncusu var: kontra talimatlı takım daha kalabalık savunmaya da çıkar
        /// (Counter-attack 0,85 → +0,7), şekli koru emri otomatik kontrayı durdurur. MatchBreakBehind 0: kapalı.</summary>
        private bool BreakTrigger(PS p)
        {
            if (_c.MatchBreakBehind <= 0 || HoldShape(p.Team)) return false;
            double gx = Gx(p.Team, p.X); int def = 0;
            foreach (var o in _t[1 - p.Team].Pitch) if (!o.Gk && Gx(p.Team, o.X) > gx) def++;
            return def <= _c.MatchBreakBehind + _c.MatchBreakDial * (_t[p.Team].D.Counter - 0.5) * 2;
        }
        /// <summary>Ölçüm (kare tutulan maçta): başlayan kontraların anı ve takımı.</summary>
        public readonly List<(double t, int team)> Breaks = new List<(double, int)>();
        /// <summary>KONTRA SÜRÜYOR MU: başladığı sahiplik sürerken (top kaybedilince, ölü topta biter), en çok MatchBreakTime + 6 sn. Sürerken: hemen sürüş ve çabuk karar (Gain), önü açık sürücüye hız (hareket),
        /// ileri pasla geçilen rakibe dönüş süresi (PressBeaten), sayı durumuna göre bitirme (Decide).</summary>
        private bool BreakOn(int team) => _brkOn && !HoldShape(team) && _chain != null && _chain.Team == team && _tm - _brkAt <= _c.MatchBreakTime + 6;
        /// <summary>KONTRA — UZUN ADIM: taşıma noktası (takım çerçevesi) aynı doğrultuda MatchBreakStride m uzatılır (kale çizgisine 17 m'den, taç çizgisine 3 m'den çok yaklaşmaz) — sürücü ara noktada frenlemez, koşusunu sürdürür.</summary>
        private (double x, double y) BreakStride(double hx, double hy, double cx, double cy)
        {
            double dx = cx - hx, dy = cy - hy, dl = Math.Sqrt(dx * dx + dy * dy);
            if (_c.MatchBreakStride <= 0 || dl < 1 || dx <= 0) return (cx, cy);
            double ext = Math.Min(_c.MatchBreakStride, Math.Max(0, (L - 17 - cx) / (dx / dl)));
            return (cx + dx / dl * ext, Clamp(cy + dy / dl * ext, 3, W - 3));
        }
        /// <summary>KONTRADA SAYI: topu tutanın bakışıyla topun 8 m gerisine kadar (ve ilerisindeki) hücumcular ile topun kale tarafındaki (1 m paylı) savunmacılar — kaleciler hariç.</summary>
        private void BreakCounts(PS h, out int att, out int def)
        {
            double hx = Gx(h.Team, h.X); att = 0; def = 0;
            foreach (var m in _t[h.Team].Pitch) if (!m.Gk && Gx(h.Team, m.X) >= hx - 8) att++;
            foreach (var o in _t[1 - h.Team].Pitch) if (!o.Gk && Gx(h.Team, o.X) >= hx - 1) def++;
        }
        /// <summary>KONTRADA BİTİRME PAYI (GameConfig.MatchBreak*): kontra sürerken 0,5; sayı durumu elverişliyse — topun kale tarafındaki savunmacı ≤ topun 8 m gerisine kadar olan hücumcu + MatchBreakMen − 1
        /// (eşit ya da üstün) — 1. Decide bununla beklemeyi ve geri pası kısar, ileri pası / ara pası / sürüşü öne alır: kontra geriye dönmez, üstünlük erimeden bitirilir. Kaleci için 0.</summary>
        private double BreakAdv(PS h)
        {
            if (h.Gk) return 0;
            BreakCounts(h, out int att, out int def);
            return att + _c.MatchBreakMen - def >= 1 ? 1 : 0.5;
        }
        /// <summary>KONTRA SAYILMASI (her adımda, topu tutanla): başlamış kontra (_brkLive) MatchBreakTime sn içinde son üçlüğe varınca bir kez değerlendirilir — yol en az MatchBreakDist m,
        /// ortalama hız en az MatchBreakSpeed m/s ve sayı durumu elverişliyse (savunmacı ≤ hücumcu + MatchBreakMen) sahiplik KONTRA işaretlenir (MatchChain.Counter), takımın sayacı artar (Stats.Counters)
        /// ve yorum satırı yazılır ("… counter-attack — 3 v 2"). Yalnız kayıt: oyunu değiştirmez, kura çekmez.</summary>
        private void BreakWatch(PS h)
        {
            if (!_brkLive || _chain == null || h.Team != _chain.Team) return;
            double dtb = _tm - _brkAt; if (dtb > _c.MatchBreakTime) { _brkLive = false; return; }
            double hx = Gx(h.Team, h.X); if (hx <= 70) return;
            _brkLive = false;   // son üçlüğe ilk giriş: tek değerlendirme
            if (hx - _brkX0 < _c.MatchBreakDist || (hx - _brkX0) / Math.Max(0.5, dtb) < _c.MatchBreakSpeed) return;
            BreakCounts(h, out int att, out int def); if (def > att + _c.MatchBreakMen) return;
            _chain.Counter = true; _t[h.Team].Stats.Counters++;
            Emit(MatchEventType.Counter, h.Team, lane: LaneOf(h.Team, h.Y), phase: MatchPhase.Create, player: h.P.Id, text: $"{_t[h.Team].In.Name} counter-attack — {att} v {def}");
        }

        /// <summary>Geçiş (kontra) sürüyor mu: top kazanıldıktan sonraki 2 + 4 × Counter sn her zaman; ondan sonra 12 sn'ye kadar, RAKİBİN SAVUNMASI KURULMADIYSA — topun ilerisinde (kendi kalelerine doğru)
        /// 6 + 2 × (Counter − 0,5) × 2'den az rakip saha oyuncusu varken (Counter-attack 6,8 → en çok 6; Hold shape 5,2 → en çok 5). Kontra, blok yerleşene kadar sürer: ileri seçeneklere prim, karar hızlı, sürüş uzun.</summary>
        private bool CounterActive(int team)
        {
            // Rakip presinin kırılması bir fırsattır. Şekli koru emri varken otomatik kontra başlatmaz.
            if (HoldShape(team)) return false;
            double dC = _t[team].D.Counter, since = _tm - _turnoverAt;
            if (team == _pressBrokenTeam && _tm - _pressBrokenAt < _pressBrokenFor) return true;   // pres kırıldı (PressBeaten): rakibin presi geçildi — geçiş yeniden başlar
            if (_counterClosed && _chain != null && _chain.Team == team) return false;
            if (since < 2.0 + 4.0 * dC) return true;
            if (since >= 12.0 || dC <= 0.05) return false;
            double bx = Gx(team, _b.X); int ahead = 0;
            foreach (var q in _t[1 - team].Pitch) if (!q.Gk && Gx(team, q.X) > bx + 1.0) ahead++;
            return ahead < 6.0 + 2.0 * (dC - 0.5) * 2;
        }

        // Pas veya çalımla baskıdan çıkıldı. Alıcı kapalıysa veya rakip yerleşikse geçiş yok.
        private void OpenTransition(PS h, PS presser, double x, double y, bool switched, double space)
        {
            if (_c.MatchPressBreakMen <= 0 || (_pressBrokenTeam == h.Team && _tm - _pressBrokenAt < _pressBrokenFor)) return;
            var def = _t[1 - h.Team];
            double aggr = Clamp((def.D.Press - 0.5) * 2, 0, 1);
            if (_tm - _turnoverAt < 2.0 + 4.0 * def.D.CounterPress)
                aggr = Math.Max(aggr, Clamp((def.D.CounterPress - 0.5) * 2, 0, 1));
            if (aggr <= 0) return;
            int behind = 0;
            double depth = Gx(h.Team, x);
            foreach (var d in def.Pitch)
            {
                if (d.Gk) continue;
                double delta = depth - Gx(h.Team, d.X);
                if (delta < 1 && Dist(d.X, d.Y, x, y) < space) return;
                if (delta > 1 || (switched && delta > -4 && Math.Abs(d.Y - y) > 20)) behind++;
            }
            if (behind < _c.MatchPressBreakMen) return;
            _pressBrokenAt = _tm; _pressBrokenTeam = h.Team;
            _pressBrokenFor = _c.MatchPressBreakTime * (0.5 + 0.5 * aggr);
            PressBreaks[h.Team]++;
            if (_c.MatchPressBreakTurn > 0 && Gx(h.Team, presser.X) < depth - 1)
                presser.BeatenUntil = Math.Max(presser.BeatenUntil, _tm + _c.MatchPressBreakTurn * aggr);
        }
        /// <summary>KAPANMIŞ SAVUNMA: savunan takımın kendi ceza sahası bölgesindeki saha oyuncusu sayısı (hücum edenin bakışı: kale çizgisine MatchPackedDepth m, orta eksene MatchPackedHalfWidth m içinde).</summary>
        private int Packed(int attTeam)
        {
            int n = 0; double x0 = L - _c.MatchPackedDepth, hw = _c.MatchPackedHalfWidth;
            foreach (var o in _t[1 - attTeam].Pitch) if (!o.Gk && Gx(attTeam, o.X) > x0 && Math.Abs(Gy(attTeam, o.Y) - 34) < hw) n++;
            return n;
        }

        /// <summary>Sahiplik el değiştirdi: kaybeden takımın kayıp anı (geçiş gecikmesi) ve savunma bloğu yükseklik sapması yenilenir; herkesin evre sapması yeniden çekilir.</summary>
        // Uyum eksikliği pas desteği ve yerleşimde görünür. Bireysel vuruşu değiştirmez.
        // Topu yeni alan oyuncudan gelen işareti takım arkadaşları farklı hızda okur.
        // Ortak düzeni bilen oyuncu için ek bekleme yok. Beceri puanları değişmez.
        private static double CoordinationGap(PS p)
        {
            double gap = Clamp(1 - (p.Own.In.Tactic?.Familiarity ?? 100) / 100.0, 0, 1);
            if (gap == 0) return 0;
            double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 60.0;
            return gap * (1 - 0.55 * read);
        }

        // Pas, hareketten sonraki uçuş çözümünde tamamlanır. Bir sonraki
        // hareket kararını yarım saniyelik adımın ortasında değerlendir.
        private double CueAge(PS holder) => Math.Max(0.5 * Dt, _tm - holder.ReceivedAt - 0.5 * Dt);

        private double LinkGap(PS p)
        {
            // Değişiklik yalnızca yeni bağlantının iki ucunu ilgilendirir.
            double fresh = Clamp(1 - (_tm - p.LinkChangedAt) / 300, 0, 1);
            double gap = CoordinationGap(p);
            return gap + (1 - gap) * 0.35 * fresh;
        }

        private double LinkDelay(PS p, PS holder) =>
            (0.75 * LinkGap(p) + 0.25 * LinkGap(holder)) * (1 - p.Prep.Support);

        private static void ResetSupport(TS t)
        {
            t.SupportFor = -1;
            foreach (var p in t.Pitch) p.SupportUntil = -1;
        }

        private static double OrganisationError(PS p) => 1 + 2.5 * (1 - p.Own.Coord);
        private static double SupportWeight(PS p) => (1 + p.Prep.Support) * p.Own.Coord;

        // Rolün yönünü koru. Takımın fiilen uyguladığı pas, risk ve genişlik
        // tercihleri koşunun boyunu belirler. Stil ve mentalite zaten D içinde.
        private static (double x, double y) PlannedOffset(PS p, bool possession, double bx)
        {
            var move = RoleOffset(p, possession, bx);
            if (p.Job == 0) return move;
            var d = p.Own.D;
            var role = LinkOf(p.Role);
            if (!possession)
            {
                if (p.Role == PlayerRole.Stopper || p.Role == PlayerRole.BallWinningMidfielder)
                    move.x *= Clamp(0.50 + 0.55 * d.Press + 0.38 * d.Line, 0.55, 1.25);
                return move;
            }
            if (move.x > 0)
            {
                double advance = 0.45 * d.Forward + 0.25 * d.Risk + 0.18 * d.Tempo + 0.12 * d.Reception;
                if (role == Link.Runner) advance += 0.28 * (d.Direct - 0.5);
                if (role == Link.Inside) advance += 0.16 * (0.5 - d.Patience);
                move.x *= Clamp(0.46 + advance, 0.55, 1.32);
            }
            if (role == Link.Outside)
                move.y *= Clamp(0.54 + 0.85 * d.Width + 0.15 * d.FocusWide, 0.45, 1.35);
            if (role == Link.Maker || role == Link.Wall || role == Link.Distributor)
                if (move.x < 0) move.x *= 1.16 - 0.32 * d.Direct;
            return move;
        }

        // Team coordinates in metres. Bias open-play targets only. The path, speed, spacing,
        // collision and offside checks further down still apply.
        private static double RoleWeight(PS p)
        {
            if (p.Job == 0) return 0;
            double fit = 0.55 + 0.45 * RolePlan.Fit(p.P, p.Job) / 20;
            return fit * (0.88 + 0.12 * p.Own.In.Practice(p.P.Id, p.Job) / 100);
        }

        private static (double x, double y) RoleOffset(PS p, bool possession, double ballX)
        {
            if (p.Job == 0) return (0, 0);
            double k = RoleWeight(p), side = p.Col < 2 ? -1 : p.Col > 2 ? 1 : (p.HY < 34 ? -1 : 1);
            // Smoothly blend first build-up, midfield and the last third.
            double build = Clamp((48 - ballX) / 26, 0, 1);
            double final = Clamp((ballX - 48) / 28, 0, 1);
            double depth = 0, wide = 0;
            if (!possession)
            {
                switch (p.Role)
                {
                    case PlayerRole.Cover: depth = -2.6; break;
                    case PlayerRole.Stopper: depth = 1.8; break;
                    case PlayerRole.Anchor: depth = -2.7; wide = -1.3; break;
                    case PlayerRole.BoxToBox: depth = -2.0 - 3 * build; break;
                    case PlayerRole.PressingForward: depth = -2.3; break;
                    case PlayerRole.Poacher: depth = 3.0; break;
                    case PlayerRole.BallWinningMidfielder: depth = 1.5; break;
                }
                depth += p.Intent * (p.Row >= 3 ? 0.65 : 1.3);
                depth *= 1 - 0.55 * build;
            }
            else
            {
                depth = p.Intent * (2.5 + 2 * final);
                switch (p.Role)
                {
                    case PlayerRole.CentralDefender: depth = -0.6; break;
                    case PlayerRole.Stopper: depth = 1.2; break;
                    case PlayerRole.Cover: depth = -2.6; break;
                    case PlayerRole.BallPlayingDefender: depth = 1.2 + 1.6 * build; wide = 1.8 * build; break;
                    case PlayerRole.FullBack: depth += p.Intent * 2 - 1; wide = 1; break;
                    case PlayerRole.WingBack: depth += 3.8 + 2 * final; wide = 2.7; break;
                    case PlayerRole.InvertedFullBack: depth -= 2; wide = -7.8; break;
                    case PlayerRole.Anchor: depth = -4.2; wide = -1.2; break;
                    case PlayerRole.HalfBack: depth = -5.5 - 4 * build; wide = -2; break;
                    case PlayerRole.DeepLyingPlaymaker: depth -= 4.4 + 2 * build; break;
                    case PlayerRole.CentralMidfielder: depth += 0.8 * final; break;
                    case PlayerRole.BoxToBox: depth += 1.4 + 5.6 * final - 2.5 * build; break;
                    case PlayerRole.BallWinningMidfielder: depth -= 1.8; break;
                    case PlayerRole.Mezzala: wide = 4.8; depth += 2; break;
                    case PlayerRole.AdvancedPlaymaker: depth -= 2.2; wide = -1; break;
                    case PlayerRole.AttackingMidfielder: depth += p.Cfg.MatchRoleBoost[6] * final; break;   // son üçlükte ileri kayma (MatchRoleBoost[6])
                    case PlayerRole.ShadowStriker: depth += 3 * final; wide = -1.4; break;
                    case PlayerRole.Winger: wide = 4.8; break;
                    case PlayerRole.InsideForward: wide = -4 - 4 * final; depth += 1.8; break;
                    case PlayerRole.InvertedWinger: wide = -3.5 - 2 * final; break;
                    case PlayerRole.WidePlaymaker: wide = -4.5; depth -= 3.5; break;
                    case PlayerRole.AdvancedForward: depth += p.Cfg.MatchRoleBoost[8]; wide = 2.5; break;   // son çizgide kalır (MatchRoleBoost[8])
                    case PlayerRole.TargetForward: depth -= 2.1; wide = -1.7; break;
                    case PlayerRole.FalseNine: depth -= 8.2 - 3 * final; wide = -0.7; break;
                    case PlayerRole.PressingForward: depth -= 0.8; break;
                    case PlayerRole.Poacher: depth += 1.8; wide = -2.4; break;
                    case PlayerRole.CompleteForward: depth -= 2.4 * build; wide = 1.5; break;
                }
            }
            return (depth * k, wide * k * side);
        }

        /// <summary>Kart veya sakatlık alan paylaşımını ve koşu yükünü değiştirir.
        /// Yeni taktiği menajer seçer. AI, sayısal üstünlüğe ve eksiğe AiManage içinde tepki verir.</summary>
        /// <summary>Farkta vites düşürme kurası: takım başına maçta bir kez; maç tohumundan çekilir (motorun zarını tüketmez). Yalnız yapay zekânın yönettiği takım seçilebilir; MatchCoastAiShare 0 ise kimse seçilmez.</summary>
        private void DrawCoast(TS t, int i)
        {
            if (t.CoastDrawn) return;
            t.CoastDrawn = true; var cr = new Random(unchecked(_matchSeed * 31 + 7919 + i));
            double ch = _c.MatchCoastAiChanceMin + cr.NextDouble() * Math.Max(0, _c.MatchCoastAiChanceMax - _c.MatchCoastAiChanceMin);
            t.CoastPick = _c.MatchCoastAiShare > 0 && t.In != null && !t.In.Human && cr.NextDouble() < ch;
        }

        /// <summary>Skor değişince: seçilmiş bir takımın farkı eşiği geçti ya da eşiğin altına indi mi (düğmeler ancak o zaman yeniden kurulur).</summary>
        private bool CoastChanged()
        {
            if (_r == null || _c.MatchCoastLead <= 0) return false;
            for (int i = 0; i < 2; i++)
            {
                var t = _t[i]; DrawCoast(t, i); if (!t.CoastPick) continue;
                int lead = ScoreMargin(i);
                if ((lead >= _c.MatchCoastLead) != t.CoastOn) return true;
            }
            return false;
        }

        private void RefreshMenDials()
        {
            for (int i = 0; i < 2; i++)
            {
                var t = _t[i];
                t.Missing = Math.Max(0, 11 - t.Men);
                var d = t.BaseD.Clone();
                // Geçici kenar talimatının etkisi beş dakikada söner.
                double f = t.ShUntil > -1e8 ? Clamp((t.ShUntil - _tm) / 300.0, 0, 1) : 0;
                if (f > 0) { d.Tempo = Clamp(d.Tempo + t.ShTempo * f, 0, 1); d.Press = Clamp(d.Press + t.ShPress * f, 0, 1); d.Risk = Clamp(d.Risk + t.ShRisk * f, 0, 1); d.Line = Clamp(d.Line + t.ShLine * f, 0, 1); d.Tackle = Clamp(d.Tackle + t.ShTackle * f, 0, 1); d.Forward = Clamp(d.Forward + t.ShForward * f, 0, 1); }
                else if (t.ShUntil > -1e8) t.ShUntil = -1e9;
                t.ShFoul = 1 + t.ShFoulK * f; t.ShErr = 1 + t.ShErrK * f;
                // FARKTA VİTES DÜŞÜRME (karar): yalnız yapay zekânın yönettiği ve bu maç için kurayla seçilen takım (şans MatchCoastAiChanceMin … Max; kura maç tohumundan, motorun zarını tüketmez),
                // MatchCoastLead ve üstü farkla öndeyken düğmelerini MatchCoastDials × MatchCoastAiShare kadar kaydırır; zaman geçirmesi en az MatchCoastTimeWaste × MatchCoastAiShare olur. İnsan takımının talimatı değişmez.
                DrawCoast(t, i); t.CoastOn = false;
                if (t.CoastPick && _r != null && _c.MatchCoastLead > 0 && _c.MatchCoastDials != null && _c.MatchCoastDials.Length >= 4)
                {
                    int lead = ScoreMargin(i);
                    if (lead >= _c.MatchCoastLead) { t.CoastOn = true; var cd = _c.MatchCoastDials; double sh = _c.MatchCoastAiShare; d.Tempo = Clamp(d.Tempo + cd[0] * sh, 0, 1); d.Press = Clamp(d.Press + cd[1] * sh, 0, 1); d.Risk = Clamp(d.Risk + cd[2] * sh, 0, 1); d.Forward = Clamp(d.Forward + cd[3] * sh, 0, 1); d.TimeWaste = Math.Max(d.TimeWaste, _c.MatchCoastTimeWaste * sh); }
                }
                t.D = d;
            }
        }

        /// <summary>Takımın bir sonraki bağırışı dinleyeceği an (maç saniyesi; henüz bağırılmadıysa −1e9). Ekran kalan süreyi düğmelerde gösterir.</summary>
        public double ShoutAvailableAt(int team) => _t[team].ShoutAt > -1e8 ? _t[team].ShoutAt + _t[team].ShoutCd : -1e9;

        /// <summary>Bağırışın bağlamı: 1 yerinde (takım olumlu karşılar) · 0 nötr (küçük etki) · −1 ters teper · −2 tepkisiz. Bağlam: skor farkı, kalan dakika, devre, takımın canlı puan ortalaması, topla oynama payı, kartlar / fauller, az önce yenen gol.
        /// Ekran ipucu göstermez, yapay zekâ menajer de bakmaz (AiShout); değerlendirmeyi yalnız motor uygularken yapar (canlı = gün sonu).</summary>
        public (int fit, string hint) ShoutFit(int team, Shout sh)
        {
            var t = _t[team]; var o = _t[1 - team];
            int gf = team == 0 ? _r.HomeGoals : _r.AwayGoals, ga = team == 0 ? _r.AwayGoals : _r.HomeGoals, diff = gf - ga;
            double left = (_r.TotalSeconds - _tm) / 60.0, prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            double avg = 0; int n = 0; foreach (var p in t.Pitch) { avg += p.Rec.RatingAt(prog); n++; } avg = n > 0 ? avg / n : 6.7;
            double controlled = t.Stats.PossessionSeconds + o.Stats.PossessionSeconds;
            double poss = controlled > 60 ? t.Stats.PossessionSeconds / controlled : 0.5;
            bool justConceded = _lastGoalTm > -1e8 && _tm - _lastGoalTm < 300 && _lastGoalTeam >= 0 && _lastGoalTeam != team;
            int cards = t.Stats.Yellows + 2 * t.Stats.Reds, fouls = t.Stats.Fouls, angry = 0, distracted = 0;
            foreach (var p in t.Pitch) { if (p.Anger >= 0.5) angry++; if (p.Distract >= 0.5) distracted++; }
            switch (sh)
            {
                case Shout.Encourage:
                    if (diff >= 3) return (-2, "Cruising — they don't need it");
                    if (diff <= -3) return (-2, "Too far gone — it falls on deaf ears");
                    if (diff >= -1 && diff <= 0) return (1, diff == 0 ? "Level — a push from the bench lifts them" : "A goal down — they'll respond");
                    return (0, diff > 0 ? "Already ahead — a small lift" : "Two down — a small lift at best");
                case Shout.DemandMore:
                    if (diff <= -2) return (-1, "Two or more down — pressure they can't take");
                    if (diff >= 1 && poss < 0.47) return (1, "Ahead but sitting back — they'll push up");
                    if (diff == 0 && _halfTime) return (1, "Level in the second half — they'll go for it");
                    return (0, "They'll raise the tempo a little");
                case Shout.Concentrate:
                    if (diff <= -1) return (-1, "Behind — this only makes them cautious");
                    if (diff >= 1 && left <= 25) return (1, "Protecting a lead late on — heads stay switched on");
                    if (distracted >= 3) return (1, "Minds wandering — this switches them back on");
                    return (0, "A touch more care on the ball");
                case Shout.CalmDown:
                    if (diff <= -2) return (-1, "Losing — calm isn't what they need");
                    if (cards >= 2 || fouls >= 8) return (1, "Cards and fouls piling up — they'll rein it in");
                    if (angry >= 2) return (1, "Tempers fraying — this cools them down");
                    if (justConceded && diff >= -1) return (1, "Rattled after conceding — this settles them");
                    return (0, "Takes a little heat out of the tackles");
                case Shout.Praise:
                    if (diff <= -1 || avg < 6.4) return (-1, "They're not playing well — praise rings hollow");
                    if (diff >= 2 || avg >= 7.0) return (1, "Earned — they'll keep it up");
                    return (0, "A pat on the back");
                default:
                    if (diff >= 1 || avg >= 6.8) return (-1, "They're playing well — a rollicking backfires");
                    if (diff <= -1 && avg < 6.5) return (1, "Behind and poor — the strong characters will react");
                    return (0, "A kick up the backside — the weaker characters may sulk");
            }
        }

        private static double ShoutResponse(PS p, Shout shout, bool negative)
        {
            double pro = Personality(p, HiddenAttr.Professionalism);
            double pressure = Personality(p, HiddenAttr.Pressure);
            double resolve = Clamp((p.A.Fm(Attr.Determination) - 10) / 10.0, -1, 1);
            double response;
            if (negative) response = -0.16 * pressure - 0.12 * pro - 0.08 * resolve;
            else switch (shout)
            {
                case Shout.Encourage:
                    response = 0.16 * resolve - 0.24 * p.Mood;
                    break;
                case Shout.DemandMore:
                    response = 0.15 * pressure + 0.12 * Personality(p, HiddenAttr.Ambition);
                    break;
                case Shout.Concentrate:
                    response = 0.16 * pro + 0.12 * (p.A.Fm(Attr.Concentration) - 10) / 10.0;
                    break;
                case Shout.CalmDown:
                    response = 0.18 * Personality(p, HiddenAttr.Temperament) + 0.12 * pro;
                    break;
                case Shout.Praise:
                    response = 0.10 * pro - 0.22 * p.Mood;
                    break;
                default: response = 0; break;
            }
            return 1 + Clamp(response, -0.30, 0.30);
        }

        /// <summary>Bağlam ve sürpriz kurası takımın tepkisini seçer. Kişilik ve ruh hâli
        /// oyuncu başına şiddeti değiştirir. Azarlamanın ikinci etkisi on dakika sonra gelir.</summary>
        public bool ApplyShout(int team, Shout sh)
        {
            var t = _t[team];
            if (t.ShoutAt > -1e8 && _tm < t.ShoutAt + t.ShoutCd) return false;
            var (fit, _) = ShoutFit(team, sh);
            t.ShoutAt = _tm; t.ShoutCd = 900 + Rnd() * 300;
            bool surprise = false;
            {   // sürpriz (GameConfig.MatchShoutSurprisePct): düşük olasılıkla takım bağırışı beklenmedik karşılar — tepki bir kademe kayar (yerinde → nötr; nötr → yarı yarıya yerinde / ters; ters → nötr; tepkisiz değişmez).
                // Kura her bağırışta çekilir (zar sırası sonuca bağlı değil).
                double u = Rnd() * 100, sp = _c.MatchShoutSurprisePct;
                if (u < sp && fit != -2) { surprise = true; fit = fit == 0 ? (u < sp / 2 ? 1 : -1) : 0; }
            }
            t.ShTempo = t.ShPress = t.ShRisk = t.ShLine = t.ShTackle = t.ShForward = t.ShFoulK = t.ShErrK = 0; t.ShUntil = _tm + 900; t.BerateAt = -1e9;
            double m = 0; string react = fit == 1 ? "the players respond" : fit == 0 ? "a few heads nod" : fit == -1 ? "the players look unsettled" : "no reaction";
            switch (sh)
            {
                case Shout.Encourage: if (fit == 1) { m = 0.20; t.ShRisk = 0.05; t.ShForward = 0.03; } else if (fit == 0) m = 0.07; break;
                case Shout.DemandMore: if (fit == 1) { m = 0.15; t.ShTempo = 0.05; t.ShPress = 0.05; } else if (fit == 0) { m = 0.04; t.ShTempo = 0.03; t.ShPress = 0.03; } else { m = -0.25; t.ShTempo = 0.03; } break;
                case Shout.Concentrate: if (fit == 1) { m = 0.08; t.ShRisk = -0.08; t.ShLine = -0.05; t.ShErrK = -0.05; } else if (fit == 0) { m = 0.03; t.ShRisk = -0.04; t.ShErrK = -0.03; } else { m = -0.10; t.ShTempo = -0.05; }
                    if (fit >= 0) foreach (var p in t.Pitch) p.Distract *= 1 - (fit == 1 ? 0.60 : 0.30) * ShoutResponse(p, sh, false);   // dalgınlık dağılır
                    break;
                case Shout.CalmDown: if (fit == 1) { m = 0.15; t.ShTackle = -0.15; t.ShFoulK = -0.20; } else if (fit == 0) { m = 0.04; t.ShTackle = -0.08; t.ShFoulK = -0.10; } else { m = -0.10; t.ShTackle = -0.08; }
                    if (fit >= 0) foreach (var p in t.Pitch) p.Anger *= 1 - (fit == 1 ? 0.60 : 0.30) * ShoutResponse(p, sh, false);   // öfke yatışır
                    break;
                case Shout.Praise: if (fit == 1) m = 0.25; else if (fit == 0) m = 0.10; else m = -0.30; break;
                default:
                    if (fit == 1) { m = -0.15; t.ShTempo = 0.08; t.ShPress = 0.08; t.ShUntil = _tm + 600; t.BerateAt = _tm + 600; t.BerateK = 1.0; react = "stung into a reaction"; }
                    else if (fit == 0) { m = -0.10; t.ShTempo = 0.04; t.ShPress = 0.04; t.ShUntil = _tm + 600; t.BerateAt = _tm + 600; t.BerateK = 0.6; react = "a few heads drop, a few bristle"; }
                    else { m = -0.40; foreach (var p in t.Pitch) { p.Anger = Math.Min(1, p.Anger + 0.30 * p.AngerK); } }   // yersiz azar: oyuncular menajere kızar
                    break;
            }
            double mood0 = 0, w0 = 0; int n0 = 0; foreach (var p in t.Pitch) { mood0 += p.Mood; w0 += p.MoodW; n0++; }
            if (m != 0) foreach (var p in t.Pitch) Bump(p, m * ShoutResponse(p, sh, m < 0));
            double mood1 = 0; foreach (var p in t.Pitch) mood1 += p.Mood; if (n0 > 0) { mood0 /= n0; mood1 /= n0; w0 /= n0; }
            if (fit == 1) _r.ShoutScore[team]++; else if (fit == -1) _r.ShoutScore[team]--;
            RefreshMenDials();
            Emit(MatchEventType.Shout, team, success: fit >= 0, text: $"{t.In.Name} {(_halfKick ? "at half-time" : "bench")}: \"{Shouts.Label(sh)}!\" — {react}", secret: true);   // devre arasında verilen bağırış (ikinci yarı başlamadan uygulanır) soyunma odası konuşmasıdır: yorum satırı "at half-time"
            {   // taktik kaydı: bağlam, ruh hali (takım ortalaması ve nitelik çarpanı), 15 dakikalık düğme payları, faul / pas hatası / nitelik katsayıları, bekleme
                var (_, hint) = ShoutFit(team, sh); var parts = new List<string>();
                if (t.ShTempo != 0) parts.Add($"tempo {t.ShTempo:+0.00;-0.00}"); if (t.ShPress != 0) parts.Add($"press {t.ShPress:+0.00;-0.00}"); if (t.ShRisk != 0) parts.Add($"risk {t.ShRisk:+0.00;-0.00}"); if (t.ShLine != 0) parts.Add($"line {t.ShLine:+0.00;-0.00}"); if (t.ShTackle != 0) parts.Add($"tackle {t.ShTackle:+0.00;-0.00}"); if (t.ShForward != 0) parts.Add($"forward {t.ShForward:+0.00;-0.00}");
                if (t.ShFoulK != 0) parts.Add($"fouls ×{1 + t.ShFoulK:0.00}"); if (t.ShErrK != 0) parts.Add($"pass error ×{1 + t.ShErrK:0.00}");
                string fitTxt = (fit == 1 ? "fits" : fit == 0 ? "neutral" : fit == -1 ? "backfires" : "no reaction") + (surprise ? " — unexpected reaction" : "");
                TacLog(team, "SHOUT", $"{Shouts.Label(sh)} — {fitTxt} ({hint}) · team mood {MoodText(mood0)} → {MoodText(mood1)} (attributes ×{1 + (mood1 - mood0) * w0:0.000}, fades over ~15 min)"
                    + (parts.Count > 0 ? $" · for {(t.ShUntil - _tm) / 60.0:0} min: {string.Join(", ", parts)}" : "") + (t.BerateAt > -1e8 ? " · individual response in 10 min" : "") + $" · next shout in {t.ShoutCd / 60.0:0.0} min");
            }
            return true;
        }

        // =====================================================================
        // Oyuncu değişiklikleri
        // =====================================================================

        private PS BestSub(TS t, PS outP)
        {
            if (!outP.Gk && !t.In.Human)
                return ChooseReplacement(t, outP, outP.Slot, ChangeNeed.Injury);
            var slot = Lineup.Slot(outP.Slot);
            return t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper == outP.Gk &&
                !_waiting.Any(r => r.Team == t.Index && r.Edits.Any(e => e.Kind == 0 && e.B == b.P.Id)))
                .OrderByDescending(b => (slot == null ? b.P.Ovr : PositionFit.BestAtSlot(b.P, slot.Code).ovr)
                    - Lineup.ConditionPenalty * Math.Max(0, Lineup.ConditionFull - b.Energy) - 4 * b.Load.Fatigue)
                .FirstOrDefault();
        }

        private void Substitute(TS t, PS outP, PS inP, string slotCode)
        {
            if (!CanSub(t)) throw new InvalidOperationException("Substitution outside a valid stoppage.");
            if (outP.OnPitch) { outP.OnPitch = false; outP.Rec.OffTime = _tm; }   // boş yere giriş: sakatın çıkış dakikası korunur
            var slot = Lineup.Slot(slotCode);
            inP.OnPitch = true; inP.Rec.OnTime = _tm; inP.Rec.Slot = slotCode;
            PlaceInSlot(inP, slot);
            inP.HX = outP.HX; inP.HY = outP.HY; inP.KX = outP.KX; inP.KY = outP.KY; inP.X = Gx(t.Index, 52); inP.Y = outP.HY < 34 ? -0.5 : W + 0.5; inP.TX = outP.X; inP.TY = outP.Y;   // orta çizgi hizasından, yerine yakın taçtan girer (karşı taçtan sahayı boydan boya koşmasın)
            if (!_placing)
            {
                RefreshShape(t);
                if (!t.In.Human && outP.Slot != slotCode) RefreshAiRoles(t);
            }
            if (!HalfBreak)
            {
                if (!InWindow(t)) t.WindowsLeft--;
                t.LastStop = _stop;
                t.WindowAt = _tm;   // AI karar aralığı için zaman, pencere sayımı için duruş kimliği.
            }
            t.SubsLeft--; Bump(inP, 0.10); inP.LastTouch = _tm;   // oyuna giren taze ve hevesli (dalgınlık sayacı girişten başlar)
            // Ölü topta çıkan oyuncu vurucuysa vuruş topa en yakın saha oyuncusuna geçer (eskiden vurucu sahada olmayınca ExecuteRestart listenin ilkini — kaleciyi — topa ışınlıyordu)
            if (_taker == outP && _restart != Restart.None) _taker = ListedTaker(t, _restart, _restartX, _restartY) ?? NearestTaker(t);
            Emit(MatchEventType.Substitution, t.Index, player: inP.P.Id, other: outP.P.Id, text: $"Substitution ({t.In.Name}): {Surname(inP.P.Name)} for {Surname(outP.P.Name)}");
        }
    }
}
