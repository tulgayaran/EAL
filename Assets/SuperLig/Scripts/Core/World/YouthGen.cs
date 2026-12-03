using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Save;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// ÜRETİLMİŞ GENÇLER (karar; tasarım §8 "Üretilmiş gençler"). U18 listesi (World.Academy) 2029 girişiyle biter; sonraki yılların kuşağı KALIPTAN üretilir:
    /// • <see cref="Capture"/> — listenin her kuşağı U21'e girerken gençlerin o günkü hâlinin kopyası kalıp olarak saklanır (World.TemplatesOf; kayıtta taşınır).
    /// • <see cref="Generate"/> — listede o yılın kuşağı yoksa kalıp kuşaklarından biri sırayla seçilir (<see cref="TemplateYearFor"/>: 2030 ← 2027, 2031 ← 2028, 2032 ← 2029,
    ///   2033 ← 2027 …) ve her kalıptan bir genç üretilir: aynı kulüp, mevki, yaş, uyruk; YENİ numara ve ad (aynı uyruktaki oyuncuların ad ve soyadlarından — <see cref="NamePool"/>);
    ///   nitelikler GenAttrNoise kadar oynar; potansiyeller kuşağın içinde yer değiştirir — genç kalıbından en çok GenPotShiftMax (8 puan = 1★) sapar, kuşağın potansiyel dağılımı
    ///   kalıbınkiyle aynı kalır. Üretilen kuşak, listenin kuşağı gibi GameSession.YouthIntake'ten geçer
    ///   (insan kulüplerine eşit dağıtım, yapay zekâ kulüplerine kendi gençleri, U21 büyümez).
    /// Kuralar dünya seed'ine ve yıla bağlıdır; kaynaklar numara sırasıyla gezilir (her bilgisayarda aynı kuşak).
    /// </summary>
    public static class YouthGen
    {
        /// <summary>U21'e giren kuşağın kalıbını saklar (gelişim kaydı kalıba alınmaz).</summary>
        public static void Capture(World world, IEnumerable<Player> cohort, int year)
        {
            foreach (var p in cohort)
            {
                var t = SaveGame.Clone(p);
                t.DevLog.Clear();
                world.AddTemplate(t, year);
            }
        }

        /// <summary>Verilen yılın kuşağının üretileceği kalıp yılı: kalıp kuşakları, son kalıbın ertesi yılından başlayarak sırayla döner. Kalıp yoksa −1.</summary>
        public static int TemplateYearFor(World world, int year)
        {
            var keys = world.TemplateYears.ToList();
            if (keys.Count == 0) return -1;
            int first = keys[keys.Count - 1] + 1;
            return keys[((year - first) % keys.Count + keys.Count) % keys.Count];
        }

        /// <summary>O yılın kuşağını kalıptan üretir (sınıf özeti). Gençler dünyaya EKLENMEZ — çağıran yerleştirir; yerleşmeyen gencin numarası boşa çıkar. Kalıp yoksa boş liste.</summary>
        public static List<Player> Generate(World world, int year, int seed)
        {
            var res = new List<Player>();
            int ty = TemplateYearFor(world, year);
            if (ty < 0) return res;
            var c = GameConfig.Current;
            var rng = new Random(unchecked(seed * 53 + year * 211 + 7));
            var names = new NamePool(world, Math.Max(1, c.GenNameMinPool));
            int nextId = world.NextPlayerId(), noise = Math.Max(0, c.GenAttrNoise), shiftMax = Math.Max(0, c.GenPotShiftMax), potCap = RatingCalculator.OvrFromCa(200);
            var tpl = world.TemplatesOf(ty);
            var tEff = new int[tpl.Count]; var key = new double[tpl.Count];   // kalıbın potansiyeli (OVR'ın altında olamaz) ve sıralama ölçüsü
            for (int k = 0; k < tpl.Count; k++)
            {
                var t = tpl[k]; var p = SaveGame.Clone(t);
                p.Id = nextId++;
                p.Name = names.Next(t.Name, t.Nation, t.ClubId.HasValue ? world.GetClub(t.ClubId.Value)?.Country : null, rng);
                if (noise > 0)
                    for (int i = 0; i < Attributes.Count; i++)
                    {
                        var a = (Attr)i; int v = p.Attributes[a];
                        if (v > 0) p.Attributes[a] = Math.Max(1, Math.Min(99, v + rng.Next(-noise, noise + 1)));
                    }
                int tOvr = t.Ovr, ovr = p.Ovr;
                tEff[k] = Math.Max(tOvr, t.Potential ?? tOvr);
                key[k] = tEff[k] + (rng.NextDouble() + rng.NextDouble() - 1.0) * shiftMax;   // iki zarın toplamı gibi: çoğu genç yerinde kalır, uçlar seyrek
                // Değer: kalıbın değeri, OVR'ı oynadıysa formül oranıyla (yaz değerlemesindeki gibi)
                if (ovr != tOvr && p.Value > 0)
                {
                    double f0 = MarketValue.FormulaAt(tOvr, p.Age, p.Position), f1 = MarketValue.FormulaAt(ovr, p.Age, p.Position);
                    if (f0 > 0 && f1 > 0) p.Value = MarketValue.Round((long)Math.Round(p.Value * (f1 / f0)));
                }
                p.ValueOvr = ovr;
                p.PaLow = -1; p.PaHigh = -1;   // gösterilen potansiyel aralığı girişte atanır
                res.Add(p);
            }
            // Potansiyel: kalıp kuşağının potansiyelleri gençler arasında YER DEĞİŞTİRİR — gençler oynatılmış ölçüye göre sıralanır, kuşağın potansiyelleri küçükten büyüğe o sıraya verilir.
            // Kuşağın potansiyel dağılımı kalıbınkiyle aynı kalır (yıldız sayısı yıllar içinde şişmez); tek tek gençler kalıbından en çok GenPotShiftMax kadar sapar; OVR'ın altına inmez.
            var order = Enumerable.Range(0, tpl.Count).OrderBy(k => key[k]).ThenBy(k => k).ToArray();
            var sorted = tEff.OrderBy(v => v).ToArray();
            for (int r = 0; r < order.Length; r++)
            {
                int k = order[r], pot = Math.Max(tEff[k] - shiftMax, Math.Min(tEff[k] + shiftMax, sorted[r]));
                res[k].Potential = Math.Max(res[k].Ovr, Math.Min(potCap, pot));
            }
            GameLog.Line($"Üretilmiş gençler {year}: {ty} kuşağının kalıbından {res.Count} genç (numara {(res.Count > 0 ? res[0].Id : 0)}–{(res.Count > 0 ? res[res.Count - 1].Id : 0)}); " +
                         $"ad havuzu {names.NationCount} uyruk ({names.SmallNations} uyruğun havuzu {c.GenNameMinPool}'den küçük), kulübün ülkesinden ad alan {names.FromClub}, bütün dünyadan ad alan {names.FromWorld}, yinelenen ad {names.Repeated}");
            return res;
        }

        /// <summary>Ad havuzu: dünyanın oyuncularının, futbolu bırakanların ve kalıpların adlarından — uyruk başına ilk sözcükler (ad) ve kalanlar (soyad), görülme sıklığıyla.
        /// Tek sözcüklü adlar havuza girmez. Yeni ad = aynı uyruktan rastgele bir ad + rastgele bir soyad; var olan bir adla aynıysa yeniden çekilir.</summary>
        private sealed class NamePool
        {
            private sealed class Pool { public readonly List<string> First = new List<string>(), Last = new List<string>(); public int DistinctFirst, DistinctLast; }
            private readonly Dictionary<string, Pool> _by = new Dictionary<string, Pool>(StringComparer.Ordinal);
            private readonly Pool _all = new Pool();
            private readonly HashSet<string> _used = new HashSet<string>(StringComparer.Ordinal);
            private readonly int _min;
            private const int Tries = 12;
            public int FromClub, FromWorld, Repeated;
            public int NationCount => _by.Count;
            public int SmallNations => _by.Values.Count(p => !Enough(p));

            public NamePool(World world, int minPool)
            {
                _min = minPool;
                foreach (var p in world.Players) Add(p);
                foreach (var p in world.RetiredPlayers) Add(p);
                foreach (int y in world.TemplateYears) foreach (var p in world.TemplatesOf(y)) Add(p);
                foreach (var pool in _by.Values) Count(pool);
                Count(_all);
            }

            private void Add(Player p)
            {
                string name = (p.Name ?? "").Trim();
                if (name.Length == 0) return;
                _used.Add(name);
                int sp = name.IndexOf(' ');
                if (sp <= 0 || sp >= name.Length - 1) return;
                string first = name.Substring(0, sp), last = name.Substring(sp + 1).Trim();
                if (last.Length == 0) return;
                string nation = p.Nation ?? "";
                if (!_by.TryGetValue(nation, out var pool)) _by[nation] = pool = new Pool();
                pool.First.Add(first); pool.Last.Add(last);
                _all.First.Add(first); _all.Last.Add(last);
            }

            private static void Count(Pool p)
            {
                p.DistinctFirst = new HashSet<string>(p.First, StringComparer.Ordinal).Count;
                p.DistinctLast = new HashSet<string>(p.Last, StringComparer.Ordinal).Count;
            }

            private bool Enough(Pool p) => p != null && p.DistinctFirst >= _min && p.DistinctLast >= _min;

            public string Next(string templateName, string nation, string clubCountry, Random rng)
            {
                Pool pool = null;
                if (nation != null && _by.TryGetValue(nation, out var own) && Enough(own)) pool = own;
                else if (clubCountry != null && _by.TryGetValue(clubCountry, out var club) && Enough(club)) { pool = club; FromClub++; }
                else { pool = _all; FromWorld++; }
                if (pool.First.Count == 0 || pool.Last.Count == 0) return templateName;
                string name = null;
                for (int i = 0; i < Tries; i++)
                {
                    name = pool.First[rng.Next(pool.First.Count)] + " " + pool.Last[rng.Next(pool.Last.Count)];
                    if (_used.Add(name)) return name;
                }
                Repeated++;
                return name;
            }
        }
    }
}
