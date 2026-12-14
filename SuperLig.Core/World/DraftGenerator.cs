using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Draft'ın BİLİNEN OYUNCULARINI üretir (GameConfig: bant A'nın tamamı + DraftListOthers, bantlar, sabit B/C/D karışımı).
    ///   • TEK ORTAK PLAYER DATABASE (karar): draft'ta menajere özel liste yoktur — herkes aynı veritabanından (draft'ın bütün oyuncuları) seçer. Bilinen oyuncular HERKESE AYNIDIR:
    ///     küme bir kez seçilir (koltuktan bağımsız kura) ve her koltuğa aynen yazılır (DraftSeatState.Offered — Knowledge.DraftListed bunu okur; draft kapanınca kulübün scout listesi olur).
    ///     Veritabanındaki öteki herkes NONE görünür ve değeri aralıktır; o da listeye eklenir (GameSession.DraftToggle).
    ///   • Bant A (OVR ≥ DraftBandA) bilinenlerin içindedir ve hepsi FULL tanınır (GameConfig.KnowBandAFull).
    ///   • Ünlülerden sonraki DraftListOthers yer BİLGİ SEVİYELERİNE oyunun paylarıyla TAM dağıtılır (karar; Knowledge.Shares — full / good / fair / kalan poor: 150 yerde 21 / 54 / 75 / 0 — POOR payı yok):
    ///     oyuncunun derecesi kuradır (Knowledge.PublicLabel); sayıyı SEÇİM tutturur. Bilinenlerde NONE yoktur.
    ///   • Aynı yerler B / C / D bantlarına SABİT oranla paylaştırılır (DraftMix, herkese aynı) — scout bütçesi listeyi değil, yalnızca
    ///     aralık belirsizliğini (CA/PA ve nitelik aralıkları, scout tahmin doğruluğu) etkiler. Seviye × bant tablosu satır ve sütun toplamları korunarak tam sayıya yuvarlanır (Cells).
    ///   • Her hücrede (bant × seviye) mevki dengesi: GK %10 · D %35 · M %35 · F %20 (havuz oranı), seed'li rastgele (seed + koltuk).
    ///   • U21 listesine düşenler (yaş ≤ 21 ve OVR &lt; 70) draft listesine girmez. Lig kulüplerinin oyuncuları girer (ikame kuralı). Havuz kulüplerinin (Club.PoolOnly) oyuncuları girmez (World.InDraftScope).
    /// </summary>
    public static class DraftGenerator
    {
        private static readonly double[] GroupShare = { 0.10, 0.35, 0.35, 0.20 };   // GK, D, M, F

        /// <summary>Draft havuzunda mı (bantlardan bağımsız temel şart): U21'e düşmüyor (yaş &gt; U21MaxAge ya da OVR ≥ U21MaxOvr) ve OVR ≥ bant D tabanı.</summary>
        public static bool InPool(Player p)
        {
            var c = GameConfig.Current;
            return p != null && !(p.Age <= c.U21MaxAge && p.Ovr < c.U21MaxOvr) && p.Ovr >= c.DraftBandD;
        }

        /// <summary>Süperstar: GameConfig.DraftStars ad listesindeki oyuncu (Vinícius Júnior, Mbappé, Haaland, Yamal, Messi, Ronaldo, Bellingham) — ilk sezon draft listelerine girmez, arayarak da alınamaz, transfer teklifi yapılamaz.</summary>
        public static bool Superstar(Player p)
        {
            var stars = GameConfig.Current.DraftStars;
            return p != null && stars != null && Array.IndexOf(stars, p.Name) >= 0;
        }
        /// <summary>İlk sezonda süperstar alınamaz (draft ve transfer); sonraki sezonlarda serbest.</summary>
        public static bool StarLocked(World world, Player p) => world.Calendar.Season <= 1 && Superstar(p);

        /// <summary>Bant harfi: A ≥ DraftBandA, B ≥ DraftBandB, C ≥ DraftBandC, D ≥ DraftBandD, altı "-".</summary>
        public static string Band(Player p)
        {
            var c = GameConfig.Current;
            if (p == null) return "-";
            return p.Ovr >= c.DraftBandA ? "A" : p.Ovr >= c.DraftBandB ? "B" : p.Ovr >= c.DraftBandC ? "C" : p.Ovr >= c.DraftBandD ? "D" : "-";
        }
        public static readonly string[] Bands = { "A", "B", "C", "D" };

        /// <summary>Günlük özeti "A 12 / B 8 / C 5 / D 3".</summary>
        public static string BandSummary(IEnumerable<Player> list)
        {
            var l = list.ToList();
            return string.Join(" / ", Bands.Select(b => $"{b} {l.Count(p => Band(p) == b)}"));
        }
        /// <summary>Günlük özeti "tam 10 / good 8 / fair 6 / none 4" (kamu bilgisi).</summary>
        public static string InfoSummary(World world, IEnumerable<Player> list)
        {
            var l = list.ToList();
            return string.Join(" / ", Knowledge.Labels.Where(k => k != "scouted" && k != "none").Select(k => $"{(k == "full" ? "tam" : k)} {l.Count(p => Knowledge.PublicLabel(world, p) == k)}"));
        }

        /// <summary>Bilinen oyuncuları üretir ve koltuğa yazar (draft açılınca — Start bir kez üretip öteki koltuklara kopyalar). Kura koltuktan bağımsızdır: aynı dünya ve seed'le her koltukta aynı küme.
        /// Var olan istek listesi korunur. Günlüğe alt başlık: karışım, bant × bilgi tablosu, her bandın kotaları ve seçilen oyuncular.</summary>
        public static void Generate(World world, int seat, int seed)
        {
            var c = GameConfig.Current;
            var st = world.Draft.Seats[seat];
            var club = world.GetHumanClub(seat);
            var rng = new Random(unchecked(seed * 7919 + 17));   // koltuktan bağımsız: bilinen oyuncular herkese aynı
            st.Offered.Clear();

            bool Eligible(Player p) => InPool(p) && world.InDraftScope(p) && !StarLocked(world, p) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman) && !world.Draft.SoldPlayerIds.Contains(p.Id) && !st.PrePicks.Contains(p.Id);   // süperstarlar (hücum, OVR ≥ DraftStarOvr) ilk sezon listede yok   // insan kulübüne gidenler (ön seçim imzası, açık artırma) listeye girmez
            var pool = world.Players.Where(Eligible).ToList();

            // Bant A: herkese tam (ön seçimler hariç — yerleri B/C/D'ye gider)
            var bandA = pool.Where(p => p.Ovr >= c.DraftBandA).OrderByDescending(p => p.Value).ToList();
            st.Offered.AddRange(bandA.Select(p => p.Id));
            st.BandCounts[0] = bandA.Count;
            st.ReplacedInBandA = st.PrePicks.Count(id => world.GetPlayer(id)?.Ovr >= c.DraftBandA);

            // B/C/D karışımı (yüzde): sabit, herkese aynı (scout bütçesinden bağımsız). Bant ve bilgi seviyesi kotaları tam sayıdır (en büyük kalan yöntemi): toplamları tam DraftListOthers
            double[] mix = Normalize(c.DraftMix);
            int remaining = Math.Max(0, c.DraftListOthers);   // ünlülerden sonraki yer sayısı (bant A'nın büyüklüğünden bağımsız)
            var bands = new[]
            {
                (lo: c.DraftBandB, hi: c.DraftBandA - 1), (lo: c.DraftBandC, hi: c.DraftBandB - 1), (lo: c.DraftBandD, hi: c.DraftBandC - 1)
            };
            int[] bandQuota = Apportion(remaining, new[] { mix[0], mix[1], mix[2] });
            var (shFull, shGood, shFair) = Knowledge.Shares(world);
            double[] levelShare = { Math.Max(0, shFull), Math.Max(0, shGood), Math.Max(0, shFair), Math.Max(0, 100 - shFull - shGood - shFair) };
            int[] levelQuota = Apportion(remaining, levelShare);            // full / good / fair / poor (150 yerde 21 / 54 / 75 / 0)
            int[,] cell = Cells(levelQuota, bandQuota);                    // [seviye, bant]: satır toplamı seviye kotası, sütun toplamı bant kotası
            var pickedByBand = new List<Player>[3];
            var quotaLog = new string[3];
            var levelGot = new int[LevelLabels.Length];
            for (int b = 0; b < 3; b++)
            {
                int quota = bandQuota[b];
                var inBand = pool.Where(p => p.Ovr >= bands[b].lo && p.Ovr <= bands[b].hi).ToList();
                var byLevel = inBand.ToLookup(p => Knowledge.PublicLabel(world, p));
                var picked = new List<Player>(); var cellLog = new List<string>(); int shortfall = 0;
                for (int l = 0; l < LevelLabels.Length; l++)
                {
                    int want = cell[l, b]; if (want <= 0) continue;
                    var inCell = byLevel[LevelLabels[l]].ToList();
                    int[] gq = Apportion(want, GroupShare);
                    var mine = new List<Player>();
                    for (int g = 0; g < 4; g++) mine.AddRange(inCell.Where(p => (int)p.Position.Group() == g).OrderBy(_ => rng.Next()).Take(gq[g]));
                    if (mine.Count < want) mine.AddRange(inCell.Except(mine).OrderBy(_ => rng.Next()).Take(want - mine.Count));   // mevki grubunda aday yetmedi: aynı seviyeden tamamla
                    picked.AddRange(mine); levelGot[l] += mine.Count; shortfall += want - mine.Count;
                    cellLog.Add($"{LevelLabels[l]} {mine.Count}/{want}");
                }
                // Hücrede aday yetmediyse (küçük dünya): bandın kalanından, seviyesine bakmadan tamamla — liste eksik kalmasın
                int before = picked.Count;
                if (picked.Count < quota) picked.AddRange(inBand.Except(picked).OrderBy(_ => rng.Next()).Take(quota - picked.Count));
                st.Offered.AddRange(picked.OrderByDescending(p => p.Value).Select(p => p.Id));
                st.BandCounts[b + 1] = picked.Count;
                pickedByBand[b] = picked;
                var gHave = new int[4]; var gGot = new int[4];
                for (int g = 0; g < 4; g++) { gHave[g] = inBand.Count(p => (int)p.Position.Group() == g); gGot[g] = picked.Count(p => (int)p.Position.Group() == g); }
                quotaLog[b] = $"kota {quota} (%{mix[b]:0.#} × {remaining}) → {string.Join(", ", cellLog)}; GK {gGot[0]} / D {gGot[1]} / M {gGot[2]} / F {gGot[3]}, seviyesiz tamamlama {picked.Count - before}{(shortfall > 0 ? $" (hücrelerde eksik {shortfall})" : "")}; havuzda {inBand.Count} oyuncu (GK {gHave[0]} / D {gHave[1]} / M {gHave[2]} / F {gHave[3]})";
            }

            // Bilgi: scout listesi KnownPlayerIds'e yazılmaz — draft boyunca herkes aynı bilgiyle görür (Knowledge: kamu payı herkese tam, gerisi
            // sabit belirsizlikle kısmi). Veri yalnızca imzayla açılır. Bütçe farkı oyun başlayınca (kulübün ScoutLevel'ı) devreye girer.
            var offered = st.Offered.Select(world.GetPlayer).ToList();
            GameLog.Sub($"Bilinen oyuncular üretildi (herkese aynı; koltuk {seat} {club?.Name} üzerinden)");
            GameLog.Line($"Karışım B/C/D %{Fmt(mix)} (sabit, scout bütçesinden bağımsız) → liste {st.Offered.Count}: " +
                         $"A {st.BandCounts[0]} (herkese tam liste), B {st.BandCounts[1]}, C {st.BandCounts[2]}, D {st.BandCounts[3]}; ön seçim {st.PrePicks.Count} (A bandından {st.ReplacedInBandA} → yerleri B/C/D'ye); " +
                         $"rastgele tohum {seed} (koltuktan bağımsız); toplam değer {Money.Format(offered.Sum(p => p.Value))}");
            GameLog.Line($"Kamu bilgisi (herkese aynı): {InfoSummary(world, offered)}");
            GameLog.Line($"Bilgi seviyesi kotaları (bant dışı {remaining} yer; paylar %{Fmt(levelShare)}): " + string.Join(" · ", LevelLabels.Select((k, l) => $"{k} {levelGot[l]}/{levelQuota[l]}")));
            var rows = new List<string[]>();
            for (int b = 0; b < 4; b++)
            {
                var l = offered.Where(p => Band(p) == Bands[b]).ToList();
                rows.Add(BandRow(world, Bands[b], l));
            }
            rows.Add(BandRow(world, "Toplam", offered));
            GameLog.Table(new[] { "Bant", "Oyuncu", "tam", "good", "fair", "poor", "ort. OVR", "ort. yaş", "kaleci", "Σ değer" }, rows,
                new[] { false, true, true, true, true, true, true, true, true, true });
            GameLog.Line($"Bant A ({bandA.Count}): " + string.Join(", ", bandA.Select(p => $"{p.Name} ({p.Ovr}, {Knowledge.PublicLabel(world, p)})")));
            for (int b = 0; b < 3; b++)
            {
                GameLog.Line($"Bant {Bands[b + 1]} ({bands[b].lo}–{bands[b].hi}): {quotaLog[b]}");
                GameLog.Line("   " + string.Join(", ", pickedByBand[b].OrderByDescending(p => p.Value).Select(p => $"{p.Name} ({p.Position} {p.Ovr}, {p.Age}, {Knowledge.PublicLabel(world, p)}, {Money.Format(p.Value)})")));
            }
        }

        private static string[] BandRow(World world, string name, List<Player> l) => new[]
        {
            name, l.Count.ToString(),
            l.Count(p => Knowledge.PublicLabel(world, p) == "full").ToString(), l.Count(p => Knowledge.PublicLabel(world, p) == "good").ToString(),
            l.Count(p => Knowledge.PublicLabel(world, p) == "fair").ToString(), l.Count(p => Knowledge.PublicLabel(world, p) == "poor").ToString(),
            l.Count == 0 ? "-" : l.Average(p => p.Ovr).ToString("0.0"), l.Count == 0 ? "-" : l.Average(p => p.Age).ToString("0.0"),
            l.Count(p => p.IsGoalkeeper).ToString(), Money.Format(l.Sum(p => p.Value))
        };

        /// <summary>Scout listesinin bilgi seviyeleri, kota sırasıyla (Knowledge.PublicLabel etiketleri).</summary>
        private static readonly string[] LevelLabels = { "full", "good", "fair", "poor" };

        /// <summary>Toplamı ağırlıklara göre TAM SAYILARA böler (en büyük kalan yöntemi): önce aşağı yuvarlar, kalan birimleri kesri en büyük olana verir (eşitlikte öndeki). Toplam her zaman total'dır.</summary>
        public static int[] Apportion(int total, double[] weights)
        {
            int n = weights.Length; var r = new int[n]; if (total <= 0 || n == 0) return r;
            double sum = 0; foreach (var w in weights) sum += Math.Max(0, w);
            if (sum <= 0) { r[0] = total; return r; }
            var frac = new double[n]; int used = 0;
            for (int i = 0; i < n; i++) { double x = total * Math.Max(0, weights[i]) / sum; r[i] = (int)Math.Floor(x + 1e-9); frac[i] = x - r[i]; used += r[i]; }
            for (int k = used; k < total; k++)
            {
                int best = 0; for (int i = 1; i < n; i++) if (frac[i] > frac[best] + 1e-9) best = i;
                r[best]++; frac[best] = -1;
            }
            return r;
        }

        /// <summary>Satır (seviye) ve sütun (bant) toplamları verilen tabloyu tam sayılarla doldurur: beklenen değer satır × sütun / toplam; önce aşağı yuvarlanır, kalan birimler kesri en büyük
        /// hücreye — satırında ve sütununda açık olan — verilir. Satır ve sütun toplamları aynen korunur (iki kota da tutar).</summary>
        public static int[,] Cells(int[] rows, int[] cols)
        {
            int nr = rows.Length, nc = cols.Length; var m = new int[nr, nc];
            int total = rows.Sum(); if (total <= 0 || total != cols.Sum()) return m;
            var frac = new double[nr, nc]; var rLeft = (int[])rows.Clone(); var cLeft = (int[])cols.Clone();
            for (int i = 0; i < nr; i++) for (int j = 0; j < nc; j++)
            {
                double x = (double)rows[i] * cols[j] / total; m[i, j] = (int)Math.Floor(x + 1e-9); frac[i, j] = x - m[i, j]; rLeft[i] -= m[i, j]; cLeft[j] -= m[i, j];
            }
            for (int left = rLeft.Sum(); left > 0; left--)
            {
                int bi = -1, bj = -1;
                for (int i = 0; i < nr; i++) for (int j = 0; j < nc; j++)
                    if (rLeft[i] > 0 && cLeft[j] > 0 && (bi < 0 || frac[i, j] > frac[bi, bj] + 1e-9)) { bi = i; bj = j; }
                if (bi < 0) break;   // olmaz: satır açığı toplamı = sütun açığı toplamı
                m[bi, bj]++; frac[bi, bj] = -1; rLeft[bi]--; cLeft[bj]--;
            }
            return m;
        }

        /// <summary>Karışımı yüzdeye normalize eder (toplam 100).</summary>
        public static double[] Normalize(double[] m)
        {
            var r = (double[])m.Clone(); double sum = r.Sum();
            if (sum > 0) for (int i = 0; i < r.Length; i++) r[i] = r[i] * 100.0 / sum;
            return r;
        }

        /// <summary>Draft'ı açar: bilinen oyuncular bir kez üretilir ve her dolu koltuğa aynen yazılır (tek ortak veritabanı — karar); günlüğe yazar.</summary>
        public static void Start(World world, bool[] occupied, int seed)
        {
            var c = GameConfig.Current;
            world.Draft = new DraftState { Active = true };
            GameLog.Section("Kuruluş draft'ı");
            GameLog.Line($"Tek adım, tek ortak Player Database: bilinen oyuncular bant A + {c.DraftListOthers} (herkese aynı), öteki herkes NONE (değeri aralık — bütçede alt sınır); bant A ≥ {c.DraftBandA} FULL; bilinenlerde bilgi: %{c.KnowPublicPct} full{(c.KnowPublicBandA ? " + bant A" : "")}, %{c.KnowGoodPct} good, %{c.KnowFairPct} fair (çarpan {c.KnowMinFactor}–1 × sabit seviye {c.KnowDraftLevel}); imza açar; " +
                         $"B {c.DraftBandB}–{c.DraftBandA - 1}, C {c.DraftBandC}–{c.DraftBandB - 1}, D {c.DraftBandD}–{c.DraftBandC - 1}; karışım (B/C/D %, sabit): {Fmt(Normalize(c.DraftMix))}; " +
                         $"istek toplam {c.DraftWishMin}–{c.DraftWishMax}, en az {c.DraftMinGoalkeepers} kaleci; Σ bonservis + Σ yıllık maaş ≤ transfer bütçesi");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!occupied[s]) continue;
                var club = world.GetHumanClub(s);
                world.Draft.Seats[s] = new DraftSeatState { Seat = s, ScoutPct = 0, Phase = DraftPhase.Scouting };
                GameLog.Line($"Koltuk {s} {club?.Name}: draft açıldı");
            }
            // Bilinen oyuncular bir kez üretilir (ilk dolu koltukta), öteki koltuklara aynen kopyalanır: herkes aynı veritabanını aynı bilgiyle görür
            int first = -1;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!occupied[s] || world.Draft.Seats[s] == null) continue;
                if (first < 0) { Generate(world, s, seed); first = s; continue; }
                var src = world.Draft.Seats[first]; var dst = world.Draft.Seats[s];
                dst.Offered.Clear(); dst.Offered.AddRange(src.Offered);
                dst.BandCounts = (int[])src.BandCounts.Clone(); dst.ReplacedInBandA = src.ReplacedInBandA;
                GameLog.Line($"Koltuk {s} {world.GetHumanClub(s)?.Name}: bilinen oyuncular aynı ({dst.Offered.Count})");
            }
            // Personel adımı (teknik ekip ve scout seçimi; Sim.StaffDraft) draft'ın SON adımıdır: oyuncular imzalanınca açılır (GameSession.OpenStaffStage)
        }

        private static string Fmt(double[] m) => string.Join("/", m.Select(v => v.ToString("0")));
    }
}
