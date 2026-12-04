using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Her insan koltuğuna sunulacak scout listesini üretir (GameConfig: DraftListSize, bantlar, sabit B/C/D karışımı).
    ///   • Liste draft açılınca üretilir (tek adım — karar; ön seçim adımı yoktur). Menajer listenin dışından da oyuncu ekleyebilir (arama; GameSession.DraftToggle): o oyuncular
    ///     NONE görünür ve değerleri aralıktır (Knowledge.DraftListed).
    ///   • Bant A (OVR ≥ DraftBandA) HERKESE tam verilir — en iyi oyuncular herkesin listesinde olsun (adalet) — ve hepsi FULL tanınır (GameConfig.KnowBandAFull).
    ///   • Listede NONE yoktur: kamu bilgisinin payları full / good / fair arasında bölünür (GameConfig.KnowPublicPct / KnowGoodPct / KnowFairPct toplamı 100).
    ///   • Kalan yerler B / C / D bantlarına SABİT oranla paylaştırılır (DraftMix, herkese aynı) — scout bütçesi listeyi değil, yalnızca
    ///     aralık belirsizliğini (CA/PA ve nitelik aralıkları, scout tahmin doğruluğu) etkiler.
    ///   • Her bantta mevki dengesi: GK %10 · D %35 · M %35 · F %20 (havuz oranı), seed'li rastgele (seed + koltuk).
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
            return string.Join(" / ", Knowledge.Labels.Where(k => k != "scouted").Select(k => $"{(k == "full" ? "tam" : k)} {l.Count(p => Knowledge.PublicLabel(world, p) == k)}"));
        }

        /// <summary>Koltuğun scout listesini üretir (draft açılınca — Start). Var olan istek listesi / liste dışı seçimler korunur.
        /// Günlüğe alt başlık: karışım, bant × bilgi tablosu, her bandın mevki kotaları ve rastgele seçilen oyuncular (bant A herkese aynı — dünya kurulumunda listelenir).</summary>
        public static void Generate(World world, int seat, int seed)
        {
            var c = GameConfig.Current;
            var st = world.Draft.Seats[seat];
            var club = world.GetHumanClub(seat);
            var rng = new Random(unchecked(seed * 7919 + seat * 131 + 17));
            st.Offered.Clear();

            bool Eligible(Player p) => InPool(p) && world.InDraftScope(p) && !StarLocked(world, p) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman) && !world.Draft.SoldPlayerIds.Contains(p.Id) && !st.PrePicks.Contains(p.Id);   // süperstarlar (hücum, OVR ≥ DraftStarOvr) ilk sezon listede yok   // insan kulübüne gidenler (ön seçim imzası, açık artırma) listeye girmez
            var pool = world.Players.Where(Eligible).ToList();

            // Bant A: herkese tam (ön seçimler hariç — yerleri B/C/D'ye gider)
            var bandA = pool.Where(p => p.Ovr >= c.DraftBandA).OrderByDescending(p => p.Value).ToList();
            st.Offered.AddRange(bandA.Select(p => p.Id));
            st.BandCounts[0] = bandA.Count;
            st.ReplacedInBandA = st.PrePicks.Count(id => world.GetPlayer(id)?.Ovr >= c.DraftBandA);

            // B/C/D karışımı (yüzde): sabit, herkese aynı (scout bütçesinden bağımsız)
            double[] mix = Normalize(c.DraftMix);
            int remaining = Math.Max(0, c.DraftListSize - bandA.Count);
            var bands = new[]
            {
                (lo: c.DraftBandB, hi: c.DraftBandA - 1), (lo: c.DraftBandC, hi: c.DraftBandB - 1), (lo: c.DraftBandD, hi: c.DraftBandC - 1)
            };
            var pickedByBand = new List<Player>[3];
            var quotaLog = new string[3];
            for (int b = 0; b < 3; b++)
            {
                int quota = b < 2 ? (int)Math.Round(remaining * mix[b] / 100.0) : Math.Max(0, remaining - st.BandCounts[1] - st.BandCounts[2]);   // son bant kalanı alır: liste tam DraftListSize
                var inBand = pool.Where(p => p.Ovr >= bands[b].lo && p.Ovr <= bands[b].hi).ToList();
                var picked = new List<Player>();
                var gq = new int[4]; var gHave = new int[4];
                for (int g = 0; g < 4; g++)
                {
                    gq[g] = (int)Math.Round(quota * GroupShare[g]);
                    gHave[g] = inBand.Count(p => (int)p.Position.Group() == g);
                    var cand = inBand.Where(p => (int)p.Position.Group() == g).OrderBy(_ => rng.Next()).Take(gq[g]);
                    picked.AddRange(cand);
                }
                // Yuvarlama açığı: bandın kalanından tamamla
                int before = picked.Count;
                var extra = inBand.Except(picked).OrderBy(_ => rng.Next()).Take(Math.Max(0, quota - picked.Count));
                picked.AddRange(extra);
                st.Offered.AddRange(picked.OrderByDescending(p => p.Value).Select(p => p.Id));
                st.BandCounts[b + 1] = picked.Count;
                pickedByBand[b] = picked;
                quotaLog[b] = $"kota {quota} (%{mix[b]:0.#} × {remaining}) → GK {gq[0]} / D {gq[1]} / M {gq[2]} / F {gq[3]}, tamamlama {picked.Count - before}; havuzda {inBand.Count} oyuncu (GK {gHave[0]} / D {gHave[1]} / M {gHave[2]} / F {gHave[3]})";
            }

            // Bilgi: scout listesi KnownPlayerIds'e yazılmaz — draft boyunca herkes aynı bilgiyle görür (Knowledge: kamu payı herkese tam, gerisi
            // sabit belirsizlikle kısmi). Veri yalnızca imzayla açılır. Bütçe farkı oyun başlayınca (kulübün ScoutLevel'ı) devreye girer.
            var offered = st.Offered.Select(world.GetPlayer).ToList();
            GameLog.Sub($"Koltuk {seat} {club?.Name} — scout listesi üretildi (scout %{st.ScoutPct:0.#}, seviye {club?.ScoutLevel:0.0})");
            GameLog.Line($"Karışım B/C/D %{Fmt(mix)} (sabit, scout bütçesinden bağımsız) → liste {st.Offered.Count}: " +
                         $"A {st.BandCounts[0]} (herkese tam liste), B {st.BandCounts[1]}, C {st.BandCounts[2]}, D {st.BandCounts[3]}; ön seçim {st.PrePicks.Count} (A bandından {st.ReplacedInBandA} → yerleri B/C/D'ye); " +
                         $"rastgele tohum {seed}+koltuk; toplam değer {Money.Format(offered.Sum(p => p.Value))}");
            GameLog.Line($"Kamu bilgisi (herkese aynı): {InfoSummary(world, offered)}");
            var rows = new List<string[]>();
            for (int b = 0; b < 4; b++)
            {
                var l = offered.Where(p => Band(p) == Bands[b]).ToList();
                rows.Add(BandRow(world, Bands[b], l));
            }
            rows.Add(BandRow(world, "Toplam", offered));
            GameLog.Table(new[] { "Bant", "Oyuncu", "tam", "good", "fair", "none", "ort. OVR", "ort. yaş", "kaleci", "Σ değer" }, rows,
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
            l.Count(p => Knowledge.PublicLabel(world, p) == "fair").ToString(), l.Count(p => Knowledge.PublicLabel(world, p) == "none").ToString(),
            l.Count == 0 ? "-" : l.Average(p => p.Ovr).ToString("0.0"), l.Count == 0 ? "-" : l.Average(p => p.Age).ToString("0.0"),
            l.Count(p => p.IsGoalkeeper).ToString(), Money.Format(l.Sum(p => p.Value))
        };

        /// <summary>Karışımı yüzdeye normalize eder (toplam 100).</summary>
        public static double[] Normalize(double[] m)
        {
            var r = (double[])m.Clone(); double sum = r.Sum();
            if (sum > 0) for (int i = 0; i < r.Length; i++) r[i] = r[i] * 100.0 / sum;
            return r;
        }

        /// <summary>Draft'ı açar: her dolu koltuğun scout listesi hemen üretilir (tek adım — karar); günlüğe yazar.</summary>
        public static void Start(World world, bool[] occupied, int seed)
        {
            var c = GameConfig.Current;
            world.Draft = new DraftState { Active = true };
            GameLog.Section("Kuruluş draft'ı");
            GameLog.Line($"Tek adım: scout listesi {c.DraftListSize} oyuncu + arayarak liste dışından ekleme (liste dışı oyuncu NONE, değeri aralık — bütçede alt sınır); bant A ≥ {c.DraftBandA} herkese tam ve FULL; listede bilgi: %{c.KnowPublicPct} full{(c.KnowPublicBandA ? " + bant A" : "")}, %{c.KnowGoodPct} good, %{c.KnowFairPct} fair (çarpan {c.KnowMinFactor}–1 × sabit seviye {c.KnowDraftLevel}); imza açar; " +
                         $"B {c.DraftBandB}–{c.DraftBandA - 1}, C {c.DraftBandC}–{c.DraftBandB - 1}, D {c.DraftBandD}–{c.DraftBandC - 1}; karışım (B/C/D %, sabit): {Fmt(Normalize(c.DraftMix))}; " +
                         $"istek toplam {c.DraftWishMin}–{c.DraftWishMax}, en az {c.DraftMinGoalkeepers} kaleci; Σ bonservis + Σ yıllık maaş ≤ transfer bütçesi");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!occupied[s]) continue;
                var club = world.GetHumanClub(s);
                world.Draft.Seats[s] = new DraftSeatState { Seat = s, ScoutPct = 0, Phase = DraftPhase.Scouting };
                GameLog.Line($"Koltuk {s} {club?.Name}: draft açıldı");
            }
            for (int s = 0; s < World.HumanSeats; s++) if (occupied[s] && world.Draft.Seats[s] != null) Generate(world, s, seed);   // scout listeleri hemen (ön seçim adımı yok)
            // Personel adımı (teknik ekip ve scout seçimi; Sim.StaffDraft) draft'ın SON adımıdır: oyuncular imzalanınca açılır (GameSession.OpenStaffStage)
        }

        private static string Fmt(double[] m) => string.Join("/", m.Select(v => v.ToString("0")));
    }
}
