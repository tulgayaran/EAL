using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// EMEKLİLİK (karar; tasarım §2.9 "Emeklilik"; ayarlar GameConfig.Retire*). Dünya yaşlanmasın diye yaşlı oyuncular futbolu bırakır; ölçü FM27 verisinin yaş dağılımıdır (bir üst yaşta
    /// kalmayanların oranı: saha oyuncusunda 33 yaşında %24, 35'te %32, 37'de %40, 39'da %61; kalecide aynı düşüş yaklaşık üç yıl geç).
    /// • AÇIKLAMA (<see cref="Announce"/>): kulübü olan oyuncu sezon başında kurayla bırakacağını açıklar (Player.Retiring) — ilk sezonda dünya kurulurken (draft'tan önce: draft listelerinde
    ///   görünür), sonraki sezonlarda 1 Temmuz'da yaşlar arttıktan sonra. Açıklayan oyuncu o sezonu oynar, herkese rozetle görünür.
    /// • BIRAKMA (<see cref="Due"/>; GameSession.RetirePlayers): 30 Haziran'da açıklamış olanlar ve kurası çıkan kulüpsüz oyuncular bırakır (World.Retire).
    /// Kura yalnız dünya seed'ine, oyuncuya ve sezona bağlıdır: aynı kayıtta herkes aynı sonucu hesaplar.
    /// </summary>
    public static class Retirement
    {
        private const int SaltAnnounce = 9101, SaltFree = 9102;

        /// <summary>Emeklilik yaşı: kalecide RetireGkAgeShift yıl geç.</summary>
        public static int EffectiveAge(Player p) => p.Age - (p.IsGoalkeeper ? Math.Max(0, GameConfig.Current.RetireGkAgeShift) : 0);

        /// <summary>Tablonun olasılığı (0–1): yaş RetireFromAge'in altında 0, RetireCertainAge ve üstünde 1, arada RetirePct (dizi biterse son değer).</summary>
        public static double TableChance(int age)
        {
            var c = GameConfig.Current;
            if (age >= c.RetireCertainAge) return 1;
            if (age < c.RetireFromAge || c.RetirePct == null || c.RetirePct.Length == 0) return 0;
            return Math.Max(0, Math.Min(1, c.RetirePct[Math.Min(age - c.RetireFromAge, c.RetirePct.Length - 1)] / 100.0));
        }

        /// <summary>Kulübü olan oyuncunun sezon başında bırakacağını açıklama olasılığı.</summary>
        public static double AnnounceChance(Player p) => TableChance(EffectiveAge(p));

        /// <summary>Kulüpsüz oyuncunun 30 Haziran'da bırakma olasılığı: OVR'ı RetireFreeLowOvr'ın altındaysa kesin; değilse RetireFreeFromAge yaşından itibaren tablo + RetireFreeBonusPct puan.</summary>
        public static double FreeChance(Player p)
        {
            var c = GameConfig.Current; int age = EffectiveAge(p);
            if (p.Ovr < c.RetireFreeLowOvr) return 1;   // bir sezon kulüp bulamayan zayıf oyuncu (çoğu U21'den çıkarılmış genç): yaşına bakılmadan bırakır
            if (age < c.RetireFreeFromAge) return 0;
            return Math.Min(1, TableChance(age) + c.RetireFreeBonusPct / 100.0);
        }

        /// <summary>Sezon başı açıklamaları: kulübü olan (A takımı ya da U21) ve henüz açıklamamış her oyuncu için kura. <paramref name="seasonYear"/>: başlayan sezonun yılı (kuranın tuzu).
        /// Açıklayanları numara sırasıyla döner.</summary>
        public static List<Player> Announce(World w, int seasonYear)
        {
            var res = new List<Player>(); long seed = w.Settings.Seed;
            foreach (var p in w.Players)
            {
                if (!p.ClubId.HasValue || p.Retiring) continue;
                double ch = AnnounceChance(p); if (ch <= 0) continue;
                if (ch >= 1 || MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, seasonYear, SaltAnnounce)) < ch) { p.Retiring = true; res.Add(p); }
            }
            return res;
        }

        /// <summary>30 Haziran'da bırakacaklar: açıklamış olanlar (kulüpte ya da sezon içinde kulüpsüz kalmış) ve kurası çıkan kulüpsüzler. <paramref name="seasonYear"/>: biten sezonun
        /// bittiği yıl. Numara sırasıyla.</summary>
        public static List<Player> Due(World w, int seasonYear)
        {
            var res = new List<Player>(); long seed = w.Settings.Seed;
            foreach (var p in w.Players)
            {
                if (p.Retiring) { res.Add(p); continue; }
                if (p.ClubId.HasValue) continue;
                double ch = FreeChance(p);
                if (ch > 0 && (ch >= 1 || MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, seasonYear, SaltFree)) < ch)) res.Add(p);
            }
            return res;
        }
    }
}
