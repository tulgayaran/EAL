using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Sahadaki bir yer (Tactics sahası): kod (FM gibi: STC, WR, MCL, DMC, DR, GK…), satır (0 = forvet … 4 = defans, 5 = kaleci), sütun (0–4; 3'lük satırlar 1–3),
    /// bu yere uygun mevkiler (tercih sırasıyla) ve renk grubu.
    /// </summary>
    public sealed class PitchSlot
    {
        public string Code; public int Row; public int Col; public Position[] Prefs; public PositionGroup Group; public string Title;
        public bool IsGk => Row == 5;
    }

    /// <summary>
    /// Kadro seçimi ve diziliş. Saha 6 satırdır (ileriden geriye): forvet STL·STC·STR · hücum orta saha WL·AMCL·AMC·AMCR·WR (kanatlar WL/WR) · orta saha ML·MCL·MC·MCR·MR ·
    /// defansif orta saha WBL·DML·DMC·DMR·WBR · defans DL·DCL·DC·DCR·DR · kaleci GK — 24 yer, 11'i dolu (GK + 10). Diziliş = dolu yerlerin kümesi; hazır dizilişler (4-2-3-1, 4-4-2…)
    /// yalnızca başlangıç, menajer oyuncuyu boş bir yere taşıyınca diziliş o olur. Yedekler S1…S12 (S10–S12 yalnız Avrupa maçında — BenchFor), gerisi kadro dışı ("-").
    /// Slots: playerId → yer kodu ya da "S1"…"S12". AutoPick: her yere tercih sırasına göre oynayabilen en yüksek OVR'lı oyuncu.
    /// BOŞ YER (karar; Vacant): ilk 11'den çıkarılan oyuncunun yeri dizilişten silinmez — oyuncusuz, boş bir yer olarak dizilişin parçası kalır (Drop; sahadan boş yedek yerine taşıma; kulüpten ayrılan ya da
    /// sakatlanan oyuncu). Dizilişin ŞEKLİ dolu yerler + boş yerlerdir (ShapeCodes): diziliş adı, hazır diziliş sırası ve maske buna bakar — bir oyuncu eksikken diziliş "özel şekil" sayılmaz. Boş yere oyuncu
    /// konunca yer dolar; sahadaki bir oyuncu boş yere geçerse kendi yeri boş kalır (şekil değişmez). Dolu + boş yer 11'i aşmaz: yedekten ya da kadro dışından oyuncu şeklin dışındaki boş bir yere girince en yakın
    /// boş yer düşer. İlk 11 sayısı (StarterCount) yalnız oyuncuları sayar — boş yeri olan kadro eksiktir (Problems).
    /// </summary>
    public sealed class Lineup
    {
        /// <summary>Yedek yuvası sayısı (en çok): S1…S12. Maç kadrosuna yarışmanın sınırı kadarı girer (BenchFor): Premier Lig, FA Cup, Championship, hazırlık 9; Şampiyonlar Ligi ve Avrupa Ligi 12 (UEFA: maç kağıdında 23 oyuncu).</summary>
        public const int BenchSize = 12;
        /// <summary>Yurt içi maçlarda yazılan yedek sayısı (Premier Lig ve FA Cup kuralı: 9).</summary>
        public const int BenchDomestic = 9;
        /// <summary>Yarışmanın maç kağıdındaki yedek sınırı: UEFA 12, diğerleri 9.</summary>
        public static int BenchFor(CompetitionKind c) => c == CompetitionKind.ChampionsLeague || c == CompetitionKind.EuropaLeague ? BenchSize : BenchDomestic;
        /// <summary>Maç kadrosu: ilk 11 aynen, yedeklerden yalnız S1…S(BenchFor) — yurt içi maçta S10–S12 kadroya girmez.</summary>
        public Lineup ForCompetition(CompetitionKind c)
        {
            int lim = BenchFor(c); var lu = new Lineup();
            foreach (var kv in Slots) { if (IsBenchCode(kv.Value) && int.TryParse(kv.Value.Substring(1), out int n) && n > lim) continue; lu.Slots[kv.Key] = kv.Value; }
            lu.Vacant.AddRange(Vacant);
            return lu;
        }
        public const int Rows = 6, Cols = 5;

        public static readonly PitchSlot[] Pitch =
        {
            // Satır 0 — forvet
            new PitchSlot { Code = "STL",  Row = 0, Col = 1, Group = PositionGroup.Forward,  Title = "Striker (left)",  Prefs = new[] { Position.ST, Position.CF, Position.LW, Position.CAM } },
            new PitchSlot { Code = "STC",  Row = 0, Col = 2, Group = PositionGroup.Forward,  Title = "Striker",         Prefs = new[] { Position.ST, Position.CF, Position.CAM } },
            new PitchSlot { Code = "STR",  Row = 0, Col = 3, Group = PositionGroup.Forward,  Title = "Striker (right)", Prefs = new[] { Position.ST, Position.CF, Position.RW, Position.CAM } },
            // Satır 1 — hücum orta saha
            new PitchSlot { Code = "WL",   Row = 1, Col = 0, Group = PositionGroup.Midfielder, Title = "Winger (left)",       Prefs = new[] { Position.LW, Position.LM, Position.CAM, Position.ST } },
            new PitchSlot { Code = "AMCL", Row = 1, Col = 1, Group = PositionGroup.Midfielder, Title = "Attacking mid (left)",  Prefs = new[] { Position.CAM, Position.CM, Position.CF, Position.LW } },
            new PitchSlot { Code = "AMC",  Row = 1, Col = 2, Group = PositionGroup.Midfielder, Title = "Attacking mid",         Prefs = new[] { Position.CAM, Position.CM, Position.CF } },
            new PitchSlot { Code = "AMCR", Row = 1, Col = 3, Group = PositionGroup.Midfielder, Title = "Attacking mid (right)", Prefs = new[] { Position.CAM, Position.CM, Position.CF, Position.RW } },
            new PitchSlot { Code = "WR",   Row = 1, Col = 4, Group = PositionGroup.Midfielder, Title = "Winger (right)",       Prefs = new[] { Position.RW, Position.RM, Position.CAM, Position.ST } },
            // Satır 2 — orta saha
            new PitchSlot { Code = "ML",   Row = 2, Col = 0, Group = PositionGroup.Midfielder, Title = "Wide mid (left)",   Prefs = new[] { Position.LM, Position.LW, Position.LB, Position.CM } },
            new PitchSlot { Code = "MCL",  Row = 2, Col = 1, Group = PositionGroup.Midfielder, Title = "Central mid (left)", Prefs = new[] { Position.CM, Position.CDM, Position.CAM } },
            new PitchSlot { Code = "MC",   Row = 2, Col = 2, Group = PositionGroup.Midfielder, Title = "Central mid",        Prefs = new[] { Position.CM, Position.CDM, Position.CAM } },
            new PitchSlot { Code = "MCR",  Row = 2, Col = 3, Group = PositionGroup.Midfielder, Title = "Central mid (right)", Prefs = new[] { Position.CM, Position.CDM, Position.CAM } },
            new PitchSlot { Code = "MR",   Row = 2, Col = 4, Group = PositionGroup.Midfielder, Title = "Wide mid (right)",  Prefs = new[] { Position.RM, Position.RW, Position.RB, Position.CM } },
            // Satır 3 — defansif orta saha / kanat bek
            new PitchSlot { Code = "WBL",  Row = 3, Col = 0, Group = PositionGroup.Defender,   Title = "Wing-back (left)",    Prefs = new[] { Position.LB, Position.LM, Position.LW } },
            new PitchSlot { Code = "DML",  Row = 3, Col = 1, Group = PositionGroup.Midfielder, Title = "Defensive mid (left)",  Prefs = new[] { Position.CDM, Position.CM, Position.CB } },
            new PitchSlot { Code = "DMC",  Row = 3, Col = 2, Group = PositionGroup.Midfielder, Title = "Defensive mid",         Prefs = new[] { Position.CDM, Position.CM, Position.CB } },
            new PitchSlot { Code = "DMR",  Row = 3, Col = 3, Group = PositionGroup.Midfielder, Title = "Defensive mid (right)", Prefs = new[] { Position.CDM, Position.CM, Position.CB } },
            new PitchSlot { Code = "WBR",  Row = 3, Col = 4, Group = PositionGroup.Defender,   Title = "Wing-back (right)",   Prefs = new[] { Position.RB, Position.RM, Position.RW } },
            // Satır 4 — defans
            new PitchSlot { Code = "DL",   Row = 4, Col = 0, Group = PositionGroup.Defender, Title = "Full-back (left)",     Prefs = new[] { Position.LB, Position.LM, Position.CB } },
            new PitchSlot { Code = "DCL",  Row = 4, Col = 1, Group = PositionGroup.Defender, Title = "Centre-back (left)",   Prefs = new[] { Position.CB, Position.LB, Position.CDM } },
            new PitchSlot { Code = "DC",   Row = 4, Col = 2, Group = PositionGroup.Defender, Title = "Centre-back",          Prefs = new[] { Position.CB, Position.CDM } },
            new PitchSlot { Code = "DCR",  Row = 4, Col = 3, Group = PositionGroup.Defender, Title = "Centre-back (right)",  Prefs = new[] { Position.CB, Position.RB, Position.CDM } },
            new PitchSlot { Code = "DR",   Row = 4, Col = 4, Group = PositionGroup.Defender, Title = "Full-back (right)",    Prefs = new[] { Position.RB, Position.RM, Position.CB } },
            // Satır 5 — kaleci
            new PitchSlot { Code = "GK",   Row = 5, Col = 2, Group = PositionGroup.Goalkeeper, Title = "Goalkeeper", Prefs = new[] { Position.GK } },
        };

        /// <summary>Hazır dizilişler (ad → 11 yer kodu; GK her zaman). Menajer sonra oyuncuyu boş yere taşıyarak dizilişi bozabilir.</summary>
        public static readonly (string name, string[] slots)[] Formations =
        {
            ("4-2-3-1", new[] { "GK", "DR", "DCR", "DCL", "DL", "MCR", "MCL", "WR", "AMC", "WL", "STC" }),
            ("4-4-2",   new[] { "GK", "DR", "DCR", "DCL", "DL", "MR", "MCR", "MCL", "ML", "STL", "STR" }),
            ("4-3-3",   new[] { "GK", "DR", "DCR", "DCL", "DL", "DMC", "MCR", "MCL", "WR", "WL", "STC" }),
            ("4-1-4-1", new[] { "GK", "DR", "DCR", "DCL", "DL", "DMC", "MR", "MCR", "MCL", "ML", "STC" }),
            ("4-4-1-1", new[] { "GK", "DR", "DCR", "DCL", "DL", "MR", "MCR", "MCL", "ML", "AMC", "STC" }),
            ("3-5-2",   new[] { "GK", "DCR", "DC", "DCL", "WBR", "WBL", "DMC", "MCR", "MCL", "STL", "STR" }),
            ("3-4-3",   new[] { "GK", "DCR", "DC", "DCL", "MR", "MCR", "MCL", "ML", "STL", "STC", "STR" }),
            ("5-3-2",   new[] { "GK", "WBR", "DCR", "DC", "DCL", "WBL", "MCR", "MC", "MCL", "STL", "STR" }),
            ("4-3-1-2", new[] { "GK", "DR", "DCR", "DCL", "DL", "MCR", "MC", "MCL", "AMC", "STL", "STR" }),
        };
        public const string DefaultFormation = "4-2-3-1";

        public static PitchSlot Slot(string code) => Pitch.FirstOrDefault(s => s.Code == code);
        /// <summary>Mevkinin sahadaki hattı (renk için): ana mevkiyi ilk tercih sayan ilk yerin grubu — kanatlar RW/LW → WR/WL orta saha hattı, ST → forvet; yeri olmayan (CF) mevki grubuna düşer.
        /// Yedek rozeti ve kartı böylece ilk 11'deki yerin rengiyle aynı olur (Position.Group kadro dengesi içindir, RW/LW'yi forvet sayar).</summary>
        public static PositionGroup NaturalGroup(Position p) => Pitch.FirstOrDefault(s => s.Prefs.Length > 0 && s.Prefs[0] == p)?.Group ?? p.Group();
        /// <summary>Eski kod → yeni kod (kayıt uyumu): kanatlar AML/AMR → WL/WR.</summary>
        public static string Migrate(string code) => code == "AML" ? "WL" : code == "AMR" ? "WR" : code;
        public static bool IsPitchCode(string code) => Slot(code) != null;
        public static bool IsBenchCode(string code) => code != null && code.Length >= 2 && code[0] == 'S' && char.IsDigit(code[1]);
        /// <summary>Sıralama: sahadaki yerler ileriden geriye (satır), soldan sağa; sonra S1…S12; sonra kadro dışı.</summary>
        public static int Order(string code)
        {
            var s = Slot(code);
            if (s != null) return (5 - s.Row) * 10 + s.Col;   // kaleci 0, defans 10–14, … forvet 50–53 (kadro sayfası GK'den başlar)
            if (IsBenchCode(code) && int.TryParse(code.Substring(1), out int n)) return 100 + n;
            return 999;
        }

        /// <summary>playerId → yer kodu ("GK", "DCR", "AMC"… / "S1"…"S12"). Listede olmayanlar kadro dışı ("-").</summary>
        public Dictionary<int, string> Slots { get; } = new Dictionary<int, string>();

        public string SlotOf(int playerId) => Slots.TryGetValue(playerId, out var s) ? s : "-";
        public bool IsStarter(int playerId) => Slots.TryGetValue(playerId, out var s) && IsPitchCode(s);
        public int? PlayerAt(string code) { foreach (var kv in Slots) if (kv.Value == code) return kv.Key; return null; }
        public IEnumerable<string> OccupiedCodes => Slots.Values.Where(IsPitchCode);
        /// <summary>Dizilişin oyuncusuz (boş) yerleri — saha kodları; dolu bir yer burada olmaz, dolu + boş yer 11'i aşmaz (Vacate / TrimVacant korur). Kayda girer (SaveGame v111).</summary>
        public List<string> Vacant { get; } = new List<string>();
        /// <summary>Dizilişin şekli: dolu yerler + boş yerler.</summary>
        public IEnumerable<string> ShapeCodes => Vacant.Count == 0 ? OccupiedCodes : OccupiedCodes.Concat(Vacant).Distinct();
        /// <summary>Şekildeki yer sayısı (dolu + boş).</summary>
        public int ShapeCount => ShapeCodes.Count();
        /// <summary>Yer dizilişin boş yeri mi.</summary>
        public bool IsVacant(string code) => code != null && Vacant.Contains(code);
        /// <summary>Yer boşalır ama dizilişte kalır: doluysa, zaten boşsa ya da şekil 11 yeri bulduysa eklenmez.</summary>
        private void Vacate(string code)
        {
            if (!IsPitchCode(code) || Vacant.Contains(code) || PlayerAt(code).HasValue) return;
            if (StarterCount + Vacant.Count < 11) Vacant.Add(code);
        }
        /// <summary>Dolu yerleri boş yer listesinden düşürür; dolu + boş yer 11'i aşıyorsa near yerine en yakın (aynı hat önce, sonra sütun) boş yerler düşer.</summary>
        private void TrimVacant(string near)
        {
            Vacant.RemoveAll(v => !IsPitchCode(v) || PlayerAt(v).HasValue);
            var n = Slot(near);
            while (Vacant.Count > 0 && StarterCount + Vacant.Count > 11)
            {
                string drop = Vacant[0]; int best = int.MaxValue;
                foreach (var v in Vacant) { var sv = Slot(v); int d = n == null ? Order(v) : Math.Abs(sv.Row - n.Row) * 10 + Math.Abs(sv.Col - n.Col); if (d < best) { best = d; drop = v; } }
                Vacant.Remove(drop);
            }
        }
        /// <summary>Kadronun tamamını verilen hale getirir (UNDO — GameSession LineupOp.Restore): oyuncuların yerleri ve boş yerler.</summary>
        public void SetAll(IDictionary<int, string> slots, IEnumerable<string> vacant)
        {
            Slots.Clear(); foreach (var kv in slots) Slots[kv.Key] = kv.Value;
            Vacant.Clear(); if (vacant != null) foreach (var v in vacant) if (IsPitchCode(v) && !Vacant.Contains(v) && !PlayerAt(v).HasValue) Vacant.Add(v);
            TrimVacant(null);
        }
        public int StarterCount => Slots.Values.Count(IsPitchCode);
        public int BenchCount => Slots.Values.Count(IsBenchCode);
        /// <summary>Dolu yerlerin dizilişi "4-2-3-1" biçiminde (defans-DM-orta-AM-forvet; boş satırlar atlanır) — hazır dizilişlerden biriyse adı.</summary>
        /// <summary>Hazır dizilişin sırası (Formations): dizilişin yerleri (dolu + boş — ShapeCodes) birebir o dizilişin yerleriyse; değilse −1 (özel şekil — satır sayıları bir hazır dizilişin adını verse bile). Taktik aşinalığı bununla okunur.</summary>
        public int PresetIndex
        {
            get
            {
                var occ = new HashSet<string>(ShapeCodes);
                for (int i = 0; i < Formations.Length; i++) { var sl = Formations[i].slots; if (occ.Count == sl.Length && sl.All(x => occ.Contains(x))) return i; }
                return -1;
            }
        }

        /// <summary>Yer kodlarının bit maskesi (bit = Lineup.Pitch sırası; 24 yer) — bir şeklin kimliği: kulübün kayıtlı özel dizilişleri ve motorun diziliş takibi bununla karşılaştırır.</summary>
        public static int MaskOf(IEnumerable<string> codes)
        {
            int m = 0; if (codes == null) return 0;
            foreach (var c in codes) for (int i = 0; i < Pitch.Length; i++) if (Pitch[i].Code == c) { m |= 1 << i; break; }
            return m;
        }
        /// <summary>Dizilişin yerlerinin maskesi (MaskOf; dolu + boş yerler).</summary>
        public int PitchMask => MaskOf(ShapeCodes);

        public string FormationName
        {
            get
            {
                var occ = new HashSet<string>(ShapeCodes);
                foreach (var (name, slots) in Formations) if (occ.Count == slots.Length && slots.All(x => occ.Contains(x))) return name;
                int[] byRow = new int[6]; foreach (var c in occ) byRow[Slot(c).Row]++;
                var parts = new List<string>(); for (int r = 4; r >= 0; r--) if (byRow[r] > 0) parts.Add(byRow[r].ToString());
                return parts.Count == 0 ? "—" : string.Join("-", parts);
            }
        }

        // ---- Otomatik seçim ----
        /// <summary>Quick Pick / AUTO PICK: verilen dizilişin (yoksa varsayılan) 11 yerine, oynayabilen (sakat ve cezalı olmayan) oyuncular arasından YERDEKİ YILDIZ TOPLAMINI en büyük yapan dağılım
        /// (Rating.BestXi — Squad Planner'ın Best XI'i ile aynı çözücü: 11 yer × kadro atama problemi, Macar algoritması; yerleri sırayla doldurmaz), yerdeki OVR'a kondisyon cezasıyla
        /// (75'in altında her puan −0,4: yorgun oyuncu geriye düşer); sonra 9 yedek OVR'a göre (en az 1 kaleci). minCondition > 0: kondisyonu bunun altındakiler ilk 11'e girmez (yapay zekâ rotasyonu) —
        /// kalan havuz 14 oyuncu ve 2 kaleciden azsa eşik uygulanmaz; dinlenenler yedeğe yazılır. noiseSigma > 0: yapay zekâ menajerin ALGI SAPMASI — her oyuncunun her yerdeki OVR'ına
        /// noiseSeed'den türeyen deterministik Gauss gürültüsü (σ OVR) eklenir; en iyi kadro yerine "menajerin gördüğü" en iyi kadro seçilir (AiTactics: maç başına %80–95 isabet → σ 1–4 OVR).</summary>
        /// <param name="comp">Maçın yarışması: verilirse insan kulübünde yalnız o yarışmaya UYGUN (kayıtlı ya da yaşı gereği muaf; Registration.Eligible) oyuncular havuza girer; null → kayıt aranmaz.</param>
        /// <param name="customSlots">Verilirse hazır diziliş yerine bu 11 yer doldurulur (kulübün kayıtlı özel dizilişi — TacticFamiliarity.Customs).</param>
        /// <param name="oppClubId">Rakip kulüp (0 = bilinmiyor): kiralık oyuncu şartları gereği oynayamıyorsa (kupa maçı, kendi kulübüne karşı — World.LoanBar) havuza girmez.</param>
        public static Lineup AutoPick(World world, Club club, string formation = null, int minCondition = 0, int noiseSeed = 0, double noiseSigma = 0, CompetitionKind? comp = null, string[] customSlots = null, int oppClubId = 0, Func<Player, double> rotationCost = null)
        {
            var slots = customSlots ?? FormationSlots(formation);
            var lineup = new Lineup();
            var all = world.PlayersOf(club).Where(p => p.AvailableFor(comp) && (comp == null || Registration.Eligible(world, club, p, comp.Value)) && world.LoanBar(p, comp, oppClubId) == null).ToList();   // ceza yalnız o yarışmanın grubunda (Suspension)
            var pool = all;
            if (minCondition > 0) { var fresh = all.Where(p => p.Condition >= minCondition).ToList(); if (fresh.Count >= 14 && fresh.Count(p => p.IsGoalkeeper) >= 2) pool = fresh; }
            // yapay zekâ kulübünde oynayabilen A takımı oyuncusu maç kadrosunu (11 + BenchSize yedek) dolduramıyorsa ya da kaleci 2'den azsa U21'in oynayabilenleri de havuza girer — sakatlık / ceza
            // krizinde forvete kaleci yazılmaz, altyapıdan çağrılır; yedek yerleri boş kalmaz (çözücü en iyiyi seçer: U21 oyuncusu ancak boşluğu doldurur — yerdeki OVR'ı yorgun A takımı oyuncusundan
            // yüksekse ilk 11'e de girer). Dinlenme süzgecinden SONRA eklenir: U21 hep dinçtir (oynamaz), süzgeçten önce eklenince dinç havuzu U21'le doluyor ve yorgun A takımı yerine 9 U21 ilk 11'e
            // yazılıyordu. İnsan kulübünde yok (U21 → A takımı menajerin kararı: sağ tık menüsünde Promote to First Team).
            if (!club.IsHuman && (pool.Count < 11 + BenchSize || pool.Count(p => p.IsGoalkeeper) < 2))
            {
                var youth = world.YouthOf(club).Where(p => p.AvailableFor(comp)).ToList();
                if (youth.Count > 0) { bool same = ReferenceEquals(pool, all); all.AddRange(youth); if (!same) pool = pool.Concat(youth).ToList(); }
            }
            double OvrAt(Player p, PitchSlot s) => Rating.PositionFit.BestAtSlot(p, s).ovr - ConditionPenalty * Math.Max(0, ConditionFull - p.Condition) - (rotationCost?.Invoke(p) ?? 0) + (noiseSigma > 0 ? noiseSigma * Noise(noiseSeed, p.Id, s.Code) : 0);
            string fname = DefaultFormation; foreach (var (name, fs) in Formations) if (ReferenceEquals(fs, slots)) fname = name;
            var r = Rating.BestXi.Solve(pool, fname, OvrAt, false, customSlots);
            var used = new HashSet<int>();
            foreach (var pk in r.Picks) if (pk.Player != null) { lineup.Slots[pk.Player.Id] = pk.Slot; used.Add(pk.Player.Id); }
            foreach (var pk in r.Picks) if (pk.Player == null) lineup.Vacate(pk.Slot);   // doldurulamayan yer dizilişte boş kalır
            if (GameConfig.Current.AutoPickFootSide) FootSides(lineup, world);
            FillBench(lineup, all, used);
            return lineup;
        }

        /// <summary>STOPER TARAFI (karar; GameConfig.AutoPickFootSide): DCL ve DCR'nin ikisi de doluysa ve yer değiştirmeleri ters tarafta oynayan stoperi azaltıyorsa ikisi yer değiştirir — ölçü ters
        /// taraftaki stoperin eksik zayıf ayak yıldızıdır (motorun hatalı pas payıyla aynı: MatchSim.Pass, MatchFootSideRushed); yerdeki güçlerin toplamı düşecekse değişmez. Ortadaki DC'ye dokunulmaz.</summary>
        private static void FootSides(Lineup lu, World world)
        {
            int? l = null, r = null; foreach (var kv in lu.Slots) { if (kv.Value == "DCL") l = kv.Key; else if (kv.Value == "DCR") r = kv.Key; }
            var pl = l == null ? null : world.GetPlayer(l.Value); var pr = r == null ? null : world.GetPlayer(r.Value); if (pl == null || pr == null) return;
            int Cost(Player p, bool left) => (p.PreferredFoot == Foot.Left) == left ? 0 : Math.Max(0, 5 - p.WeakFoot);
            if (Cost(pl, false) + Cost(pr, true) >= Cost(pl, true) + Cost(pr, false)) return;
            var sl = Slot("DCL"); var sr = Slot("DCR");
            if (Rating.PositionFit.BestAtSlot(pl, sr).ovr + Rating.PositionFit.BestAtSlot(pr, sl).ovr < Rating.PositionFit.BestAtSlot(pl, sl).ovr + Rating.PositionFit.BestAtSlot(pr, sr).ovr) return;
            lu.Slots[l.Value] = "DCR"; lu.Slots[r.Value] = "DCL";
        }

        /// <summary>VEKİL KADROSU (GameSession.MatchInputs, vekil maçı): menajerin kayıtlı kadrosu ve ŞEKLİ korunur (hazır diziliş olmasa da — oyuncuyu taşıyarak kurduğu yerler aynen); ilk 11'de yalnız
        /// oynayamayan (sakat, cezalı, o yarışmaya kayıtsız) ve yorgun (kondisyonu minCondition'ın altında) oyuncunun yerine o YERDE en güçlü dinç oyuncu yazılır (kaleye kaleci, sahaya saha oyuncusu; yerdeki güç
        /// kondisyon cezasıyla — FitScore). Dinlenme eşiği yapay zekâ rotasyonuyla aynı güvenceyle: dinç havuz 14 oyuncu ve 2 kaleciden azsa eşik uygulanmaz (yalnız oynayamayanlar değişir). Yere dinç aday yoksa
        /// yorgun sahibi kalır. Yedekler: menajerin sırası (uygun olanlar), boş yerler en güçlülerle (en az bir kaleci). Kayıtlı kadro 11 değilse ya da bir yer doldurulamıyorsa aynı dizilişle AutoPick.
        /// Yeni bir kadro döner — kulübün kayıtlı kadrosuna yazılmaz. Deterministik (eşitlikte oyuncu kimliği).</summary>
        public static Lineup Caretaker(World world, Club club, Lineup src, int minCondition, CompetitionKind? comp, int oppClubId = 0)
        {
            if (src == null) return AutoPick(world, club, null, minCondition, comp: comp, oppClubId: oppClubId);
            var pool = world.PlayersOf(club).Where(p => p.AvailableFor(comp) && (comp == null || Registration.Eligible(world, club, p, comp.Value)) && world.LoanBar(p, comp, oppClubId) == null).ToList();
            if (minCondition > 0) { var fresh = pool.Where(p => p.Condition >= minCondition).ToList(); if (fresh.Count < 14 || fresh.Count(p => p.IsGoalkeeper) < 2) minCondition = 0; }
            var byId = new Dictionary<int, Player>(); foreach (var p in pool) byId[p.Id] = p;
            var lu = new Lineup(); var used = new HashSet<int>();
            var open = new List<(string code, Player old)>();
            foreach (var kv in src.Slots.Where(kv => IsPitchCode(kv.Value)).OrderBy(kv => Order(kv.Value)).ThenBy(kv => kv.Key))
            {
                byId.TryGetValue(kv.Key, out var p);
                if (p != null && Slot(kv.Value).IsGk != p.IsGoalkeeper) p = null;   // kalede saha oyuncusu / sahada kaleci: yer boş sayılır
                if (p != null && p.Condition >= minCondition) { lu.Slots[p.Id] = kv.Value; used.Add(p.Id); }
                else open.Add((kv.Value, p));
            }
            foreach (var v in src.Vacant) if (!open.Any(o => o.code == v) && !lu.PlayerAt(v).HasValue) open.Add((v, null));   // menajerin boş bıraktığı yer: o yerde en güçlü dinç oyuncuyla dolar (şekil korunur)
            if (lu.StarterCount + open.Count != 11) return AutoPick(world, club, src.FormationName, minCondition, comp: comp, oppClubId: oppClubId);
            foreach (var (code, old) in open)
            {
                var slot = Slot(code);
                var pick = pool.Where(p => !used.Contains(p.Id) && p.IsGoalkeeper == slot.IsGk && p.Condition >= minCondition).OrderByDescending(p => FitScore(p, slot)).ThenBy(p => p.Id).FirstOrDefault()
                           ?? (old != null && !used.Contains(old.Id) ? old : null)
                           ?? pool.Where(p => !used.Contains(p.Id) && p.IsGoalkeeper == slot.IsGk).OrderByDescending(p => FitScore(p, slot)).ThenBy(p => p.Id).FirstOrDefault();
                if (pick == null) return AutoPick(world, club, src.FormationName, minCondition, comp: comp, oppClubId: oppClubId);
                lu.Slots[pick.Id] = code; used.Add(pick.Id);
            }
            int n = 0;
            foreach (var kv in src.Slots.Where(kv => IsBenchCode(kv.Value)).OrderBy(kv => Order(kv.Value)).ThenBy(kv => kv.Key))
            {
                if (n >= BenchSize || used.Contains(kv.Key) || !byId.ContainsKey(kv.Key)) continue;
                lu.Slots[kv.Key] = "S" + (++n); used.Add(kv.Key);
            }
            FillBench(lu, pool, used);
            return lu;
        }

        /// <summary>Kondisyon cezası: 75'in altında her kondisyon puanı için yerdeki OVR'dan 0,4 (kondisyon 55 → −8 OVR ≈ bir yıldız).</summary>
        public const double ConditionPenalty = 0.4; public const int ConditionFull = 75;

        /// <summary>Deterministik Gauss gürültüsü (ortalama 0, σ 1): seed + oyuncu + yer karmasından (Box–Muller). Aynı maçta her dizilişte aynı algı (diziliş seçimi gürültüden değil, kadrodan).</summary>
        public static double Noise(int seed, int playerId, string slot)
        {
            uint h = (uint)seed * 2654435761u ^ (uint)(playerId * 40503 + 17);
            foreach (char c in slot ?? "") h = (h ^ c) * 16777619u;
            uint h1 = h ^ (h >> 15); h1 *= 2246822519u; h1 ^= h1 >> 13; h1 *= 3266489917u; h1 ^= h1 >> 16;
            uint h2 = h1 * 0x9E3779B1u + 0x7F4A7C15u; h2 ^= h2 >> 15; h2 *= 0x2C1B3C6Du; h2 ^= h2 >> 12;
            double u1 = (h1 % 1000003 + 1) / 1000004.0, u2 = (h2 % 1000003) / 1000003.0;
            return Math.Sqrt(-2.0 * DMath.Log(u1)) * DMath.Cos(2.0 * Math.PI * u2);
        }

        /// <summary>Dizilişi değiştirir — İLK 11 DEĞİŞMEZ (karar: kadro tektir): sahadaki oyuncular yeni yerlere en uygun biçimde dağılır (Refit), yedekler olduğu gibi kalır; kadrodan oyuncu girmez,
        /// sahadan oyuncu çıkmaz. Sahada 11'den az oyuncu varsa kalan yerler dizilişte boş kalır.</summary>
        public void SetFormation(World world, string formation) => SetFormation(world, FormationSlots(formation));
        /// <summary>Verilen 11 yere (hazır diziliş ya da kulübün kayıtlı özel dizilişi) geçiş; ilk 11 ve yedekler aynı kalır.</summary>
        public void SetFormation(World world, string[] slots) => Place(world, PitchPlayers(this), BenchOrder(this), slots, null);

        /// <summary>KADRO TEKTİR (karar; tasarım §11.7): bu taktik kendi şeklini korur, ilk 11'i ve yedekleri src'den alır — burada daha önce yeri olan oyuncu yerine, yeni gelenler en uygun boş yere (Refit).
        /// Taktik yuvası değişirken ayrılınan yuvanın kadrosu kurulu öteki yuvalara böyle taşınır (GameSession.TacticMove).</summary>
        public void TakeSquad(World world, Lineup src)
        {
            if (src == null || ReferenceEquals(src, this)) return;
            var own = new Dictionary<int, string>(Slots);
            Place(world, PitchPlayers(src), BenchOrder(src), ShapeCodes.ToList(), id => own.TryGetValue(id, out var c) ? c : null);
        }

        /// <summary>Kadronun kopyası (yeni taktik yuvası aynı ilk 11 ve yedeklerle kurulur).</summary>
        public Lineup Copy()
        {
            var lu = new Lineup();
            foreach (var kv in Slots.OrderBy(kv => Order(kv.Value)).ThenBy(kv => kv.Key)) lu.Slots[kv.Key] = kv.Value;
            foreach (var v in Vacant.OrderBy(Order)) lu.Vacant.Add(v);
            return lu;
        }

        private static List<KeyValuePair<int, string>> PitchPlayers(Lineup lu) => lu.Slots.Where(kv => IsPitchCode(kv.Value)).OrderBy(kv => kv.Key).ToList();
        private static List<int> BenchOrder(Lineup lu) => lu.Slots.Where(kv => IsBenchCode(kv.Value)).OrderBy(kv => Order(kv.Value)).ThenBy(kv => kv.Key).Select(kv => kv.Key).ToList();

        /// <summary>Kadroyu yeniden yazar: verilen saha oyuncuları verilen şekle oturur (Refit), yedekler verilen sırayla; şeklin oyuncusuz kalan yerleri boş yer olur. Sözlük hep aynı sırayla dolar (yer sırası).</summary>
        private void Place(World world, List<KeyValuePair<int, string>> starters, List<int> bench, IEnumerable<string> shape, Func<int, string> own)
        {
            var codes = shape.Where(IsPitchCode).Distinct().OrderBy(Order).ToList();
            var next = Refit(world, starters, codes, own);
            Slots.Clear(); Vacant.Clear();
            foreach (var kv in next.OrderBy(kv => Order(kv.Value)).ThenBy(kv => kv.Key)) Slots[kv.Key] = kv.Value;
            int n = 0;
            foreach (int id in bench) if (!Slots.ContainsKey(id) && n < BenchSize) Slots[id] = "S" + (++n);
            foreach (var code in codes) Vacate(code);   // oyuncusuz kalan yer dizilişte boş kalır (şekil korunur)
        }

        /// <summary>İLK 11 DEĞİŞMEDEN YERLEŞTİRME (karar: taktik ya da diziliş değişince oyuncu değişmez, en uygun yere kayar — Tactics sayfası ve maç ekranı aynı hesabı kullanır): verilen oyuncular
        /// (kimlik → şimdiki yer) verilen şeklin yerlerine dağıtılır; oyuncu eklenmez, çıkarılmaz. Sıra: (1) şimdi kalede olan kalede kalır; (2) own verilmişse (hedef taktiğin eski yerleşimi) orada yeri olan
        /// oyuncu o yere; (3) kalanlar kalan saha yerlerine YERDEKİ GÜÇ TOPLAMI en büyük olacak biçimde (PositionFit.BestAtSlot; tam çözüm — yer alt kümeleri üzerinde dinamik programlama; toplam eşitse şimdiki
        /// yerinde kalan çok olan); kaleye saha oyuncusu konmaz; (4) yeri kalmayan oyuncu şeklin boş yerine, o da yoksa şeklin dışındaki en uygun boş saha yerine. Tamsayı hesap; girdiler kimlik ve yer sırasına
        /// dizilir — sözlük sırasına bağlı değildir, her bilgisayarda aynı sonuç (kilit-adım).</summary>
        public static Dictionary<int, string> Refit(World world, IEnumerable<KeyValuePair<int, string>> players, IEnumerable<string> shape, Func<int, string> own = null)
        {
            var ps = players.GroupBy(kv => kv.Key).Select(g => g.First()).OrderBy(kv => kv.Key).ToList();
            var codes = shape.Where(IsPitchCode).Distinct().OrderBy(Order).ToList();
            var res = new Dictionary<int, string>(); var used = new HashSet<string>();
            if (codes.Contains("GK")) foreach (var kv in ps) if (kv.Value == "GK") { res[kv.Key] = "GK"; used.Add("GK"); break; }   // (1) kaleci
            if (own != null)                                                                                                          // (2) hedef taktikteki kendi yeri
                foreach (var kv in ps) { if (res.ContainsKey(kv.Key)) continue; string c = own(kv.Key); if (c != null && codes.Contains(c) && used.Add(c)) res[kv.Key] = c; }
            var rest = ps.Where(kv => !res.ContainsKey(kv.Key)).ToList();
            var free = codes.Where(c => c != "GK" && !used.Contains(c)).ToList();
            int n = rest.Count, m = free.Count, cols = Math.Max(n, m);
            int Fit(int id, PitchSlot sl) { var p = world?.GetPlayer(id); return p == null || sl == null ? 0 : Rating.PositionFit.BestAtSlot(p, sl).ovr; }
            if (n > 0 && m > 0 && cols <= 16)
            {   // (3) tam çözüm: best[maske] = ilk popcount(maske) oyuncunun maskedeki yerlere en iyi dağılımı; oyuncu yerden çoksa fazlası boş sütuna düşer (puan 0)
                var sc = new int[n, cols];
                for (int i = 0; i < n; i++) for (int j = 0; j < m; j++) sc[i, j] = (Fit(rest[i].Key, Slot(free[j])) + 100) * 32 + (rest[i].Value == free[j] ? 1 : 0);
                int full = 1 << cols; var best = new int[full]; var pick = new int[full]; var cnt = new int[full];
                for (int k = 1; k < full; k++) { best[k] = int.MinValue; cnt[k] = cnt[k >> 1] + (k & 1); }
                for (int mask = 0; mask < full; mask++)
                {
                    if (best[mask] == int.MinValue) continue;
                    int i = cnt[mask]; if (i >= n) continue;
                    for (int j = 0; j < cols; j++)
                    {
                        int bit = 1 << j; if ((mask & bit) != 0) continue;
                        int v = best[mask] + sc[i, j];
                        if (v > best[mask | bit]) { best[mask | bit] = v; pick[mask | bit] = j; }
                    }
                }
                int end = -1;
                for (int mask = 0; mask < full; mask++) if (cnt[mask] == n && best[mask] != int.MinValue && (end < 0 || best[mask] > best[end])) end = mask;
                for (int i = n - 1, mask = end; i >= 0 && mask > 0; i--) { int j = pick[mask]; if (j < m) { res[rest[i].Key] = free[j]; used.Add(free[j]); } mask &= ~(1 << j); }
            }
            foreach (var kv in ps)
            {   // (4) yeri kalmayan: şeklin boş yeri, yoksa şeklin dışındaki en uygun boş saha yeri (kale hariç)
                if (res.ContainsKey(kv.Key)) continue;
                var cand = codes.Where(c => c != "GK" && !used.Contains(c)).Select(Slot).ToList();
                if (cand.Count == 0) cand = Pitch.Where(sl => !sl.IsGk && !used.Contains(sl.Code)).ToList();
                var pickSlot = cand.OrderByDescending(sl => Fit(kv.Key, sl)).ThenBy(sl => Order(sl.Code)).FirstOrDefault();
                if (pickSlot == null) continue;
                res[kv.Key] = pickSlot.Code; used.Add(pickSlot.Code);
            }
            return res;
        }

        public static string[] FormationSlots(string formation)
        {
            foreach (var (name, slots) in Formations) if (string.Equals(name, formation ?? DefaultFormation, StringComparison.OrdinalIgnoreCase)) return slots;
            return Formations[0].slots;
        }

        /// <summary>strict: yalnızca yerin tercih mevkilerinden birini oynayabilen; değilse kaleci/saha ayrımıyla en yüksek OVR (mevki dışı).</summary>
        /// <summary>Otomatik seçimde yerdeki güç, kondisyonla düzeltilmiş: %75'in altındaki her puan 0,4 OVR götürür (kondisyonu %50 olan 85'lik oyuncu 75'lik dinç oyuncunun gerisine düşer) — yapay zekâ ve Quick Pick yorgun oyuncuyla maça çıkmaz.</summary>
        private static double FitScore(Player p, PitchSlot slot) => Rating.PositionFit.BestAtSlot(p, slot).ovr - 0.4 * Math.Max(0, 75 - p.Condition);

        private static void Fill(Lineup lineup, string[] slots, List<Player> pool, HashSet<int> used, bool strict)
        {
            foreach (var code in slots)
            {
                if (lineup.PlayerAt(code).HasValue) continue;
                var slot = Slot(code); if (slot == null) continue;
                Player pick = null;
                foreach (var pos in slot.Prefs)
                {
                    pick = pool.Where(p => !used.Contains(p.Id) && p.CanPlay(pos)).OrderByDescending(p => FitScore(p, slot)).ThenByDescending(p => p.OvrAt(pos)).FirstOrDefault();   // yerdeki güç (WBL/WBR: kanat bek puanı)
                    if (pick != null) break;
                }
                if (pick == null && !strict) pick = pool.Where(p => !used.Contains(p.Id) && slot.IsGk == p.IsGoalkeeper).OrderByDescending(p => FitScore(p, slot)).FirstOrDefault();   // mevkisi tutan yoksa yerde (aşinalık cezasıyla) en güçlü
                if (pick == null) continue;
                used.Add(pick.Id); lineup.Slots[pick.Id] = code;
            }
        }

        private static void FillBench(Lineup lineup, List<Player> pool, HashSet<int> used)
        {
            int n = lineup.BenchCount;
            if (n >= BenchSize) return;
            if (!lineup.Slots.Where(kv => IsBenchCode(kv.Value)).Any(kv => pool.FirstOrDefault(p => p.Id == kv.Key)?.IsGoalkeeper == true))
            {
                var gk = pool.Where(p => !used.Contains(p.Id) && p.IsGoalkeeper).OrderByDescending(p => p.Ovr).FirstOrDefault();
                if (gk != null) { lineup.Slots[gk.Id] = "S" + (++n); used.Add(gk.Id); }
            }
            foreach (var p in pool.Where(p => !used.Contains(p.Id)).OrderByDescending(p => p.Ovr))
            {
                if (n >= BenchSize) break;
                lineup.Slots[p.Id] = "S" + (++n); used.Add(p.Id);
            }
        }

        // ---- Menajer hamleleri (Tactics sayfası) ----
        /// <summary>İki oyuncunun yerini değiştirir (saha ↔ saha, saha ↔ yedek, yedek ↔ kadro dışı…). Biri kadro dışıysa diğeri kadro dışı kalır.</summary>
        public void Swap(int a, int b)
        {
            if (a == b) return;
            string sa = SlotOf(a), sb = SlotOf(b);
            if (sb == "-") Slots.Remove(a); else Slots[a] = sb;
            if (sa == "-") Slots.Remove(b); else Slots[b] = sa;
        }

        /// <summary>Oyuncuyu bir yere taşır: yer doluysa yer değiştirir; boşsa oyuncu oraya geçer — dizilişin boş yerine (Vacant) geçen saha oyuncusunun eski yeri boş kalır, şeklin dışındaki yere geçenin eski yeri
        /// dizilişten çıkar (diziliş değişir).
        /// Boş yere taşımada ilk 11 sınırı: sahada 11 oyuncu varken yedek/kadro dışı oyuncu boş yere GİDEMEZ (önce birini çıkarmalı).</summary>
        public string MoveTo(int playerId, string code)
        {
            if (!IsPitchCode(code) && !IsBenchCode(code)) return "unknown slot";
            var occupant = PlayerAt(code);
            if (occupant.HasValue) { Swap(playerId, occupant.Value); return null; }
            if (IsPitchCode(code) && !IsStarter(playerId) && StarterCount >= 11) return "The starting XI is full — move a starter out first";
            if (IsBenchCode(code) && !IsBenchCode(SlotOf(playerId)) && BenchCount >= BenchSize && !IsStarter(playerId)) return "The bench is full";
            string old = SlotOf(playerId); bool toVacant = Vacant.Contains(code);
            Slots[playerId] = code;
            if (IsPitchCode(code))
            {
                Vacant.Remove(code);
                if (IsPitchCode(old)) { if (toVacant) Vacate(old); }   // sahadan dizilişin boş yerine: kendi yeri boş kalır (şekil değişmez); şeklin dışındaki boş yere: eski yeri dizilişten çıkar (diziliş değişir)
                else TrimVacant(code);                                    // yedekten / kadro dışından girdi: dolu + boş yer 11'i aşarsa en yakın boş yer düşer
            }
            else if (IsPitchCode(old)) Vacate(old);                       // sahadan boş yedek yerine: sahadaki yeri boş kalır
            return null;
        }

        /// <summary>Oyuncuyu kadro dışına alır. Sahadaysa yeri dizilişte BOŞ YER olarak kalır (Vacant) — diziliş değişmez.</summary>
        public void Drop(int playerId)
        {
            if (!Slots.TryGetValue(playerId, out var code)) return;
            Slots.Remove(playerId);
            Vacate(code);
        }

        /// <summary>Yedek numaralarını 1'den yeniden sıralar (boşluk kalmasın).</summary>
        public void RenumberBench()
        {
            var bench = Slots.Where(kv => IsBenchCode(kv.Value)).OrderBy(kv => Order(kv.Value)).Select(kv => kv.Key).ToList();
            for (int i = 0; i < bench.Count; i++) Slots[bench[i]] = "S" + (i + 1);
        }

        /// <summary>Kadro uyarıları: 11 eksik/fazla, kalede kaleci yok, sahada birden çok kaleci, yer mevkisine uymayan oyuncu sayısı; club ve comp verilirse o yarışmaya kayıtsız oyuncu (Registration).</summary>
        public List<string> Problems(World world) => Problems(world, null, null);
        /// <summary>match verilirse: o maçta enjeksiyonla oynayabilen sakat oyuncu sorun sayılmaz (Injuries.InjectionFor).</summary>
        public List<string> Problems(World world, Club club, CompetitionKind? comp, Match match = null)
        {
            var list = new List<string>();
            int n = StarterCount;
            if (n < 11) list.Add($"Only {n} of 11 starters picked");
            var gkId = PlayerAt("GK");
            if (!gkId.HasValue) list.Add("No goalkeeper");
            else if (world.GetPlayer(gkId.Value)?.IsGoalkeeper != true) list.Add("The goalkeeper slot holds an outfield player");
            // Mevki dışı oyuncu bir sorun DEĞİLDİR: yerdeki gücü aşinalık cezasıyla düşer ve yıldız olarak görünür (Rating.PositionFit); yalnızca kaleci/saha karışıklığı uyarılır
            foreach (var kv in Slots)
            {
                var slot = Slot(kv.Value); if (slot == null || slot.IsGk) continue;
                var p = world.GetPlayer(kv.Key); if (p == null) continue;
                if (p.IsGoalkeeper) list.Add($"{p.Name} is a goalkeeper playing at {kv.Value}");
            }
            foreach (var kv in Slots)
            {
                bool bench = IsBenchCode(kv.Value); if (!IsPitchCode(kv.Value) && !bench) continue;   // yedeklerdeki sakat / cezalı da sorundur: maç kadrosuna giremez
                var p = world.GetPlayer(kv.Key); if (p == null) continue;
                if (p.Injured) { if (match == null || !Injuries.InjectionFor(world, p, match)) list.Add($"{p.Name} is injured{(bench ? " (bench)" : "")}"); }   // enjeksiyon hakkı olan sakat o maçta oynayabilir
                else if (!p.AvailableFor(comp)) { int b = comp.HasValue ? p.BanFor(comp.Value) : p.Bans.Max(); list.Add($"{p.Name} is suspended ({b} match{(b > 1 ? "es" : "")}{(bench ? ", bench" : "")})"); }   // ceza o yarışmanın grubunda (Suspension)
                else if (club != null && comp != null && !Registration.Eligible(world, club, p, comp.Value)) list.Add($"{p.Name} is not registered for the {EuroCompetition.KindName(comp.Value)}{(bench ? " (bench)" : "")}");
                else
                {   // kiralık şartları: kupa maçında / kendi kulübüne karşı oynayamaz
                    string bar = world.LoanBar(p, comp, match == null || club == null ? 0 : match.HomeClubId == club.Id ? match.AwayClubId : match.HomeClubId);
                    if (bar != null) list.Add(bar == "cup" ? $"{p.Name} cannot play in cup matches — loan agreement{(bench ? " (bench)" : "")}" : $"{p.Name} cannot play against his own club — loan agreement{(bench ? " (bench)" : "")}");
                }
            }
            return list;
        }
    }
}
