using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// EMEKLİLİK (karar; tasarım §2.9 "Emeklilik"; ayarlar GameConfig.Retire*). Dünya yaşlanmasın diye yaşlı oyuncular futbolu bırakır.
    /// • KURA (<see cref="Plan"/>): oyuncu RetireDrawAge (34) yaşına girdiği sezonun başında — 1 Temmuz'da yaşlar arttıktan sonra; dünya kurulurken o yaşta ve üstündeki herkes — SON SEZONUNUN
    ///   YAŞINI çeker (Player.RetireAge): saha oyuncusu RetireAgeOutfield (35–38), kaleci RetireAgeGk (37–40), eşit olasılıkla. Kura bir kezdir, değişmez.
    /// • AÇIKLAMA (<see cref="Announce"/>): yaşı RetireAge'e varan oyuncu sezon başında bırakacağını açıklar (Player.Retiring) ve o sezonu oynar; herkese rozetle görünür.
    ///   O güne kadar herkes — scout gerekmeden — "Thinking of retiring in N years" görür (<see cref="YearsLeft"/>).
    /// • BIRAKMA (<see cref="Due"/>; GameSession.RetirePlayers): 30 Haziran'da açıklamış olanlar bırakır (World.Retire). Kulüpsüz oyuncu da yalnız bu yaşla bırakır.
    /// Kura yalnız dünya seed'ine ve oyuncuya bağlıdır: aynı kayıtta herkes aynı sonucu hesaplar.
    /// </summary>
    public static class Retirement
    {
        private const int SaltDraw = 9103;

        /// <summary>Son sezonun yaşı aralığı [en az, en çok]: kalecide RetireAgeGk, ötekilerde RetireAgeOutfield.</summary>
        public static (int lo, int hi) Range(Player p)
        {
            var c = GameConfig.Current; var r = p.IsGoalkeeper ? c.RetireAgeGk : c.RetireAgeOutfield;
            int lo = r != null && r.Length > 0 ? r[0] : 99, hi = r != null && r.Length > 1 ? Math.Max(lo, r[1]) : lo;
            return (lo, hi);
        }

        /// <summary>Oyuncunun kurası: aralıktan eşit olasılıkla bir yaş (dünya seed'i + oyuncu).</summary>
        public static int DrawAge(World w, Player p)
        {
            var (lo, hi) = Range(p);
            double u = MoraleModel.Unit(MoraleModel.Salt(w.Settings.Seed, p.Id, SaltDraw));
            return lo + Math.Min(hi - lo, (int)(u * (hi - lo + 1)));
        }

        /// <summary>Kurası çekilmemiş, RetireDrawAge yaşında ve üstündeki her oyuncuya son sezonunun yaşını çeker. Dönen: çekilen kura sayısı.</summary>
        public static int Plan(World w)
        {
            int n = 0, from = GameConfig.Current.RetireDrawAge;
            foreach (var p in w.Players)
                if (p.RetireAge == 0 && p.Age >= from) { p.RetireAge = DrawAge(w, p); n++; }
            return n;
        }

        /// <summary>Bırakmaya kalan yıl (ekranda "Thinking of retiring in N years"): bırakacağını açıklamış oyuncuda 1 (bu sezonun sonu); kurası çekilmiş öteki oyuncuda son sezonuna kadarki
        /// sezon sayısı, en az 2 (açıklama ancak gelecek sezonun başında gelir); kurası yoksa 0.</summary>
        public static int YearsLeft(Player p)
        {
            if (p == null || p.Retired) return 0;
            if (p.Retiring) return 1;
            return p.RetireAge <= 0 ? 0 : Math.Max(2, p.RetireAge - p.Age + 1);
        }

        /// <summary>Sezon başı: önce kura (<see cref="Plan"/>), sonra yaşı son sezonuna varan ve henüz açıklamamış her oyuncu bırakacağını açıklar (kulüplü ya da kulüpsüz).
        /// Açıklayanları numara sırasıyla döner.</summary>
        public static List<Player> Announce(World w)
        {
            Plan(w);
            var res = new List<Player>();
            foreach (var p in w.Players)
                if (!p.Retiring && p.RetireAge > 0 && p.Age >= p.RetireAge) { p.Retiring = true; res.Add(p); }
            return res;
        }

        /// <summary>30 Haziran'da bırakacaklar: bırakacağını açıklamış olanlar (kulüpte ya da sezon içinde kulüpsüz kalmış). Numara sırasıyla.</summary>
        public static List<Player> Due(World w) => w.Players.Where(p => p.Retiring).ToList();
    }
}
