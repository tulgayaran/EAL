using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncunun nitelikleri (47 değer: FM'in görünür nitelikleri — Technical 14, Mental 14, Physical 8, Goalkeeping 11; kaynak FM27 verisi, tasarım §3.10).
    /// EKRAN ÖLÇEĞİ FM'in 1–20'si; iç saklama 1–99 ki gelişim ve gerileme ince adımlarla işlesin (FM de içeride 1–100 tutar). EKRANDA <see cref="Fm"/> = tavan(değer / 5).
    /// FM'in ham değeri (1–100) iç ölçeğe <see cref="FromFmRaw"/> ile çevrilir: ekrandaki sayı FM'dekiyle aynı çıkar.
    /// 47 niteliğin hepsi her oyuncuda doludur (saha oyuncusunun kaleci nitelikleri FM'deki düşük sayılardır).
    /// </summary>
    public sealed class Attributes
    {
        public const int Count = 47;
        public const int FmMax = 20;
        private readonly int[] _v = new int[Count];

        public int this[Attr a]
        {
            get => _v[(int)a];
            set { _v[(int)a] = Clamp(value); unchecked { _version++; } }
        }

        /// <summary>OYUNCU SÜRÜMÜ: bir oyuncunun OVR'ını ya da değerini değiştirebilecek her yazmada artar — nitelik yazımı (yukarıdaki atama) ve Player.Position / OvrAdjust / Value ataması
        /// (<see cref="Touch"/>). OVR sırasına bağlı önbellekler bununla doğrulanır (Knowledge'ın bant A sırası): sürüm aynıysa hiçbir oyuncunun OVR'ı ve değeri değişmemiştir, dünyanın
        /// taranması gerekmez. Sayaç işlem genelindedir (bütün dünyalar için tek), kayda girmez ve oyun durumunun parçası değildir; taşması zararsızdır.</summary>
        public static int Version => System.Threading.Volatile.Read(ref _version);
        private static int _version;
        /// <summary>Sürümü artırır (bkz. <see cref="Version"/>).</summary>
        public static void Touch() { unchecked { _version++; } }

        /// <summary>Ekran değeri, FM ölçeği 1–20.</summary>
        public int Fm(Attr a) => ToFm(_v[(int)a]);

        /// <summary>1–99 → 1–20: tavan(v/5); 96–99→20, 91–95→19, 86–90→18, 81–85→17, 76–80→16, 71–75→15 … 6–10→2, 1–5→1.</summary>
        public static int ToFm(int v) => Math.Max(1, Math.Min(FmMax, (v + 4) / 5));

        public static int Clamp(int v) => v < 0 ? 0 : (v > 99 ? 99 : v);

        /// <summary>Niteliklerin özeti (47 değerin karması): iki özet eşitse nitelikler aynıdır — OVR önbelleği bununla doğrulanır (Sim.AiClubs.OvrCache).</summary>
        public long Signature() { unchecked { long h = 1469598103934665603L; for (int i = 0; i < Count; i++) h = (h ^ _v[i]) * 1099511628211L; return h; } }

        /// <summary>Bütün nitelikleri d iç puan kaydırılmış kopya (1–99'a kırpılır). Maç motorunun kalite kontrastı kullanır (Sim.Matches.MatchSim.QualityAttrs; GameConfig.MatchQualityContrast) —
        /// oyuncunun kendi nitelikleri değişmez.</summary>
        public Attributes Shifted(int d)
        {
            var r = new Attributes();
            for (int i = 0; i < Count; i++) r._v[i] = Math.Max(1, Math.Min(99, _v[i] + d));
            return r;
        }

        /// <summary>FM'in ham değeri (1–100) → iç ölçek (1–99). FM ekranda en az 1, (ham + 2) / 5 gösterir (tam bölme); iç değer = ham − 2 seçilince
        /// <see cref="ToFm"/> aynı sayıyı verir (ham 73 → 71 → 15; ham 72 → 70 → 14). 0 ya da boş = nitelik yok (0).</summary>
        public static int FromFmRaw(int raw) => raw <= 0 ? 0 : Math.Max(1, Math.Min(99, raw - 2));

        public Attributes Clone()
        {
            var c = new Attributes();
            Array.Copy(_v, c._v, Count);
            return c;
        }

        /// <summary>Gelişim/gerileme için: bir niteliği delta kadar değiştir (sınırlar korunur).</summary>
        public void Add(Attr a, int delta) => this[a] = _v[(int)a] + delta;

        public int[] ToArray() => (int[])_v.Clone();

        public static Attributes FromArray(int[] values)
        {
            var a = new Attributes();
            int n = Math.Min(Count, values.Length);
            for (int i = 0; i < n; i++) a._v[i] = Clamp(values[i]);
            return a;
        }
    }
}
