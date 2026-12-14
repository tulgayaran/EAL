using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// SCOUT RAPORU (karar): GameConfig.ScoutReportDays günde bir (14 = iki haftada bir, pazartesi) insan kulübünün scout kadrosu yeni oyuncular bildirir (GameSession.PostScoutReports;
    /// gelen kutusuna oyuncu listeli Scout mesajı). Kurallar:
    ///   • SAYI scout sayısıyla orantılıdır: GENEL TARAMADAKİ her scout (ScoutJobs — oyuncu izleme, talimatlı arama ve rakip analizindekiler getirmez) raporda ScoutReportPerScout oyuncu getirir
    ///     ([en az, en çok] = 1–1, scout başına kurayla; karar: raporda scout sayısı kadar oyuncu).
    ///   • OYUNCULAR scout listesinden bağımsızdır: dünyadaki bütün kulüplerin A takımı oyuncuları ve serbestler (kendi kulübü, U21 kadroları ve transferi anlaşılmış oyuncular hariç). Nitelik
    ///     yıldızı (Player.BaseStars) ScoutReportMinStars'ın (2★) altındaki oyuncu gelmez (karar: 1½★ ve altı raporu dolduruyordu — dünyadaki oyuncuların ≈ %69'u). Seçimler yıldız dilimlerine
    ///     eşit dağıtılır (ScoutReportBands = 3,0: 2–2½★ · 3★ ve üstü); dilimin içinde kura eşit olasılıklıdır.
    ///   • BİLGİ DÜZEYİ (karar: scoutlanan oyuncuların çoğu tam görünür): oyuncu %ScoutReportFullPct (80) olasılıkla TAM (3 — scout tahmini, INFO "scouted": her değer tek sayı, isabeti oyuncuyu
    ///     getiren scoutun Judging niteliklerinden — Knowledge.Viewed / BeliefDev; Club.ScoutViews), değilse GOOD (2) gelir. Scoutun kendi yıldızı düzeyi değiştirmez; scout kalitesi tahminin
    ///     isabetinde ve scout sayısı oyuncu sayısındadır.
    ///     Kulübün o düzeyde zaten bildiği oyuncu gelmez (Knowledge.LevelIndex &lt; hedef).
    /// Düzeyi kulübe GameSession yazar: tam → Club.KnownPlayerIds, good → Club.ScoutReports (görünen düzey = max(liste, rapor)) ve oyuncuyu getiren scoutu görüş olarak kaydeder; oyuncu Scouting › Player Database'in "Scouted players only" listesine girer. Kuralar
    /// dünya seed'i + kulüp + günden (MoraleModel.Salt): aynı gün aynı rapor.
    /// </summary>
    public static class ScoutReport
    {
        /// <summary>Raporun bir satırı: oyuncu, onu getiren scout, bilgi düzeyi (2 good / 3 tam).</summary>
        public sealed class Item { public int PlayerId, ScoutId, Level; }

        /// <summary>Haftaların sayıldığı sabit pazartesi (rapor haftası = bu günden beri geçen hafta sayısı, ScoutReportDays / 7'ye bölünür).</summary>
        private static readonly DateTime Epoch = new DateTime(2001, 1, 1);

        /// <summary>Rapor günü mü: pazartesi ve hafta sayısı rapor aralığına (ScoutReportDays / 7 hafta; en az 1) tam bölünüyor. ScoutReportDays ≤ 0 → rapor yok.</summary>
        public static bool Due(DateTime today)
        {
            int days = GameConfig.Current.ScoutReportDays; if (days <= 0 || today.DayOfWeek != DayOfWeek.Monday) return false;
            int every = Math.Max(1, (int)Math.Round(days / 7.0));
            long week = (long)Math.Floor((today.Date - Epoch).TotalDays / 7.0);
            return week % every == 0;
        }

        /// <summary>Oyuncunun TAM gelme olasılığı (0–1): ScoutReportFullPct / 100; kalanı GOOD.</summary>
        public static double FullChance => Math.Max(0, Math.Min(1, GameConfig.Current.ScoutReportFullPct / 100.0));

        /// <summary>Oyuncunun dilimi: nitelik yıldızının aştığı ScoutReportBands eşiği sayısı (0 = en düşük dilim).</summary>
        public static int BandOf(Player p)
        {
            var b = GameConfig.Current.ScoutReportBands; int band = 0; double st = p.BaseStars;
            if (b != null) foreach (var x in b) if (st >= x - 1e-9) band++;
            return band;
        }

        /// <summary>Raporu kurar (düzeyleri yazmaz — GameSession yazar): scoutlar iyiden kötüye; her seçim sıradaki dilimden (dilimler dönüşümlü, başlangıç dilimi rapordan rapora kayar — toplamlar
        /// eşit ya da bir fark), hedef düzeyin altında bilinen adaylar arasından eşit olasılıkla. Dilimde aday kalmadıysa öbür dilimlere bakılır; hiçbirinde yoksa seçim düşer.</summary>
        public static List<Item> Build(World world, Club club, long salt, int round)
        {
            var res = new List<Item>(); if (world == null || club == null) return res;
            var c = GameConfig.Current;
            var scouts = world.StaffOf(club).Where(s => s.Role == StaffRole.Scout && ScoutJobs.IsGeneral(club, s.Id)).OrderByDescending(s => s.Quality).ThenBy(s => s.Id).ToList();   // yalnız genel taramadaki scoutlar (ScoutJobs)
            if (scouts.Count == 0) return res;
            int nb = (c.ScoutReportBands?.Length ?? 0) + 1;
            var pool = new List<(Player p, int lv)>[nb]; for (int i = 0; i < nb; i++) pool[i] = new List<(Player, int)>();
            foreach (var p in world.Players)   // id sırası (deterministik)
            {
                if (p.ClubId.HasValue)
                {
                    if (p.ClubId.Value == club.Id) continue;
                    var oc = world.GetClub(p.ClubId.Value); if (oc != null && oc.YouthPlayerIds.Contains(p.Id)) continue;   // U21 kadroları raporlanmaz
                    if (world.Leaving(p) != null) continue;
                }
                if (p.BaseStars < c.ScoutReportMinStars - 1e-9) continue;   // zayıf oyuncu raporlanmaz (karar: 2★ altı)
                int lv = Knowledge.LevelIndex(world, club, p); if (lv >= 3) continue;   // tam bilinen gelmez (good bilinen yalnız tam hedefine adaydır)
                pool[Math.Min(nb - 1, BandOf(p))].Add((p, lv));
            }
            long k = 0; long Next() => MoraleModel.Salt(salt, ++k);
            int pick = Math.Abs(round) % nb;   // başlangıç dilimi rapordan rapora kayar
            foreach (var s in scouts)
            {
                int n = Math.Max(0, MoraleModel.Pick(c.ScoutReportPerScout, Next())); double full = FullChance;
                for (int i = 0; i < n; i++, pick++)
                {
                    int target = MoraleModel.Unit(Next()) < full ? 3 : 2; long draw = Next();
                    for (int t = 0; t < nb; t++)
                    {
                        var list = pool[(nb - 1 - pick % nb + nb - t) % nb];   // üst dilimden başlayarak dönüşümlü; boşsa bir alt dilim
                        int cnt = 0; foreach (var x in list) if (x.lv < target) cnt++;
                        if (cnt == 0) continue;
                        int want = (int)Math.Min(cnt - 1, Math.Floor(MoraleModel.Unit(draw) * cnt)), at = -1;
                        for (int j = 0; j < list.Count; j++) if (list[j].lv < target && want-- == 0) { at = j; break; }
                        if (at < 0) continue;
                        res.Add(new Item { PlayerId = list[at].p.Id, ScoutId = s.Id, Level = target });
                        list.RemoveAt(at);
                        break;
                    }
                }
            }
            return res;
        }
    }
}
