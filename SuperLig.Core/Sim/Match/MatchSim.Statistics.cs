using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        /// <summary>Ölçüm (stat): KORNER KAYNAĞI — top kale çizgisini geçtiği an sahipsizse Loose src (0 diğer, 1 kesilen orta, 2 hava düellosu, 4 / 5 varmayan pas, 6 bloktan sapan şut, 7 müdahale, 8–10 kurtarış / blok sekmesi,
        /// 11 kalecinin kornere çelmesi), uçuştaysa 14 (uzaklaştırma / pas), öteki 15. DbgCrossBlock: kesilen ortalar, ortacının kale çizgisine uzaklığına göre (0: < 6 m · 1: 6–12 · 2: 12–18 · 3: 18–25 · 4: 25+).</summary>
        public readonly long[] DbgCornerSrc = new long[16]; public readonly long[] DbgCrossBlock = new long[5];
        public readonly long[] DbgReq = new long[4];   // ölçüm (stat): 0 başlayan istek koşusu · 1 istek koşusundaki arkadaşa verilen pas · 2 başlayan ver-kaç koşusu · 3 ver-kaç koşusundaki arkadaşa verilen pas
        public readonly long[] DbgRestart = new long[8]; public readonly long[] DbgThrowSrc = new long[8];   // taç kaynağı (Loose src: 0 diğer, 1 kesme / orta bloğu, 2 hava düellosu, 4 alıcıya varmayan pas, 5 alıcısız uçuş (uzaklaştırma), 7 müdahale)   // duran top sayısı türe göre (Restart sırası: 1 başlama, 2 kale vuruşu, 3 korner, 4 taç, 5 serbest vuruş, 6 penaltı) — ölçüm (stat)

        /// <summary>Ölçüm sayaçları açık mı (konsol araçları: gol-dagilim, sezon). Kapalıyken motor paylaşılan sayaçlara hiç yazmaz — paralel gün sonunda iş parçacıkları aynı önbellek satırına yazıp birbirini yavaşlatıyordu.</summary>
        public static bool Diag;
        /// <summary>Son maçta topun oyunda olduğu süre (sn; ölü top dışı) — ölçüm için.</summary>
        public double InPlaySeconds => _r?.Possession.Active ?? 0;

        private void TrackPossession()
        {
            // Top oyundayken kontrolü olmayan şut, seken top ve uzaklaştırma tarafsızdır.
            int tick = (int)Math.Round(_tm / Dt);
            int gap = tick - _r.ControlTicks - 1;
            if (gap > 0) _r.AddControl(ControlSide.Dead, gap);
            ControlSide side = ControlSide.Neutral;
            if (_b.State == BallState.Dead) side = ControlSide.Dead;
            else if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.OnPitch)
                side = (ControlSide)_b.Holder.Team;
            else if (_b.State == BallState.Flight && _b.PassFlight && !_b.IsShot && _b.Passer != null)
                side = (ControlSide)_b.Passer.Team;
            _r.AddControl(side, 1);
        }
        public readonly long[] DbgPathThrough = new long[2];   // ayıklama: topu tutanın gövdesinden geçen yolun omuz noktasına çekildiği savunmacı-adım (takım başına)
        public static long[] DbgDist = new long[24];   // ayıklama: şut uzaklığı dilimleri (0–6 · 6–11 · 11–16,5 · 16,5–20 · 20–25 · 25+ m) × (şut, gol, satır 0 şut, satır 2+ şut)
        /// <summary>Ayıklama (Diag): oyuncu başına sayaçlar — 0 şut · 1 pasla (asistli) · 2 boş toptan / asistsiz · 3 5 m+ sürüşten sonra · 4 alalı &lt; 1 sn · 5 bire bir · 6 duran top (penaltı / serbest vuruş / korner) · 7 ceza sahasında top alışı · 8 top alışı · 9 çalım denemesi · 10 çalım başarılı · 11 altıpas · 12 kesme pasına / bırakmaya geliş · 13 fren uygulanan şut seçeneği (4+ şut) · 14 ortadan kafa.</summary>
        public static System.Collections.Concurrent.ConcurrentDictionary<int, long[]> DbgPlayer = new System.Collections.Concurrent.ConcurrentDictionary<int, long[]>();
        private static void DbgP(PS p, int k) { var a = DbgPlayer.GetOrAdd(p.P.Id, _ => new long[16]); System.Threading.Interlocked.Increment(ref a[k]); }
        /// <summary>Ayıklama (Diag): pas kesmenin kaynağı — 0 gövdeye çarpan · 1 uzanarak (1,6 m) · 2 son uzanış · 3 varışta ayağına · 4 varışta en yakın rakip · 5 uzanma denemesi · 6 pası okuyanın denemesi · 7 pası okuyanın kestiği.</summary>
        public static long[] DbgIcpt = new long[8];
        /// <summary>Ölçüm (Diag): uçuşta kesilen topun, kesildiği andaki yeri ile kesen savunmacının görünen yeri arasındaki uzaklık — [0] kesme sayısı, [1] uzaklık toplamı (cm), [2] 3 m'den uzak, [3] 5 m'den uzak.</summary>
        public static long[] DbgCut = new long[4];
        public static long[] DbgFoot = new long[14];   // ayıklama — ayak: [0–1] stoper kendi tarafında pas / tamamlanan · [2–3] ters tarafta · [4–7] kendi ayağıyla açık oyun ortası: deneme / arkadaşa ulaşan / kafa vuruşu / xG×1000 · [8–11] ters ayakla · [12–13] stoperin aceleci pası: kendi / ters tarafta
        public static long DbgDriftOn, DbgDriftAll; public static long[] DbgShot = new long[16]; public static long[] DbgShot2 = new long[12]; public static long[] DbgWing = new long[64]; public static long[] DbgMood = new long[9]; /* DbgMood: 30 sn'de bir örneklenen ruh hali durumu (dizin = durum + 3; sezon aracı) */ private double _lastShotTm = -1e9, _lastCrossTm = -1e9; public static double[] DbgOne = new double[14];   // ölçüm (gol-dagilim): bire bir dökümü ve ofsayt kontrolleri   // ayıklama: serbest hareketin uygulandığı oyuncu-adım sayısı / tüm saha oyuncu-adımları

        public (int passes, int ok) PassStats(int team) => (_t[team].Passes, _t[team].PassesOk);
        // Sadece yerel simülasyon ölçümü. Rapor, ağ paketi ve kayıt biçimleri sabit kalır.
        private readonly (double sum, int measured, int missing)[] _onTarget = new (double, int, int)[2];
        public (double sum, int measured, int missing) TargetStats(int team) => _onTarget[team];

        public (int crosses, int longBalls, int gkPasses, int gkLong) PlayStats(int team) => (_t[team].Crosses, _t[team].Stats.LongBalls, _t[team].GkPasses, _t[team].GkLong);

        // ---- Oynanan taktik seçeneklerinin izlenmesi (taktik aşinalığı) ----
        private static readonly Dictionary<string, int> SlotBit = BuildSlotBits();
        private static readonly int[] FormMasks = BuildFormMasks();
        private static Dictionary<string, int> BuildSlotBits() { var d = new Dictionary<string, int>(); for (int i = 0; i < Lineup.Pitch.Length; i++) d[Lineup.Pitch[i].Code] = i; return d; }
        private static int[] BuildFormMasks()
        {
            var bits = BuildSlotBits(); var a = new int[Lineup.Formations.Length];
            for (int i = 0; i < a.Length; i++) foreach (var c in Lineup.Formations[i].slots) if (bits.TryGetValue(c, out int b)) a[i] |= 1 << b;
            return a;
        }
        /// <summary>Sahadaki yerlerin maskesinden diziliş (hazır dizilişler, ardından kulübün kayıtlı özel dizilişleri — dizin Lineup.Formations.Length + kayıt sırası): on bir adam → yerleri birebir tutan diziliş; EKSİK ADAM (kırmızı kart, değişikliksiz sakatlık) → kalan yerler bir hazır dizilişin parçasıysa o
        /// diziliş (önce oynanmakta olan — bir adam eksilince takım dizilişini unutmaz; kaydırmayla başka bir şekle girilirse o şeklin parçası olduğu ilk diziliş). Hiçbirine uymuyorsa −1.</summary>
        private static int FormationOfMask(int mask, int count, int current, TacticFamiliarity fam)
        {
            int np = FormMasks.Length, total = np + (fam?.Customs.Count ?? 0);   // hazır dizilişler, ardından kulübün kayıtlı özel dizilişleri (yalnız insan kulübü — MatchTeamInput.Fam)
            int MaskAt(int i) => i < np ? FormMasks[i] : fam.Customs[i - np].Mask;
            if (count >= 11) { for (int i = 0; i < total; i++) if (MaskAt(i) == mask) return i; return -1; }
            if (current >= 0 && current < total && (mask & ~MaskAt(current)) == 0) return current;
            for (int i = 0; i < total; i++) if ((mask & ~MaskAt(i)) == 0) return i;
            return -1;
        }
        private static string FormationLabel(TS t) => t.FormIdx < 0 ? "(not a set formation)" : t.In.Fam != null ? t.In.Fam.OptionName(FamArea.Formation, t.FormIdx) : TacticFamiliarity.OptionLabel(FamArea.Formation, t.FormIdx);

        /// <summary>Her adım (ve maç başında, count = false): iki takımın sahadaki yerlerinden DİZİLİŞ bulunur (FormationOfMask — hazır dizilişlerden biri, Lineup.Formations sırası; elle kaydırmayla hazır
        /// dizilişlerin dışına çıkılmışsa −1). Diziliş değiştiyse insan kulübünün birleşik aşinalığı yeniden hesaplanır (RefreshFamiliarity). count: adımın süresi oynanan dizilişin,
        /// stilin ve mentalitenin hesabına yazılır (MatchReport.Usage — maç kazancı bu sürelerle paylaşılır; hazır diziliş dışındaki süre OtherFormSec). Zar çekmez.</summary>
        private void TrackTactics(bool count)
        {
            foreach (var t in _t)
            {
                int mask = 0, n = 0;
                foreach (var p in t.Pitch)
                {
                    if (count && (p.Gk || p.Row >= 3)) p.DefensiveSeconds += Dt;
                    if (p.Slot != null && SlotBit.TryGetValue(p.Slot, out int b)) { mask |= 1 << b; n++; }
                }
                if (n >= 11) { var sl = _r.Usage[t.Index].ShapeLog; if (sl.Count == 0 || sl[sl.Count - 1].mask != mask) sl.Add(((int)_tm, mask)); }   // şekil günlüğü (rakip raporu): on bir adamlı şekil değişince; zar çekmez, oyunu etkilemez
                if (mask != t.FormMask)
                {
                    int was = t.FormIdx; t.FormMask = mask; t.FormIdx = FormationOfMask(mask, n, was, t.In.Fam);
                    if (t.FormIdx != was || !count) RefreshFamiliarity(t, count ? "formation " + FormationLabel(t) : null);
                }
                if (!count) continue;
                var u = _r.Usage[t.Index]; var tac = t.In.Tactic;
                u.TotalSec += Dt;
                if (t.FormIdx >= 0 && t.FormIdx < u.FormSec.Length) u.FormSec[t.FormIdx] += Dt; else u.OtherFormSec += Dt;
                if (tac != null) { u.StyleSec[(int)tac.Style] += Dt; u.MentSec[(int)tac.Mentality] += Dt; }
            }
        }

        /// <summary>Ayıklama (Diag): şut anında savunmanın ceza sahası bölgesindeki oyuncu sayısına göre şut sayısı ve xG toplamı (takım başına, 0–10).</summary>
        public readonly long[,] DbgPacked = new long[2, 11]; public readonly double[,] DbgPackedXg = new double[2, 11];

        /// <summary>Takım başına kırılan pres sayısı (rakibin presini geçen pas — PressBeaten); ölçü ve maç kaydı için.</summary>
        public readonly int[] PressBreaks = new int[2];
        /// <summary>Tanı (Diag): takım başına kart olasılıklarının toplamı — 0 doğrudan kırmızı, 1 sarı (sarısız oyuncu), 2 ikinci sarı (sarı kartlı oyuncu); 3 pres faulü sayısı, 4 sarı kartlı oyuncunun faulü sayısı.</summary>
        public readonly double[,] DbgCard = new double[2, 5];

        private void StartChain(int team)
        {
            // Son dokunuş (sekme, blok) ile sahiplik farklıdır. Pas kesme, müdahale,
            // boşta top ve doğrudan kazanım aynı zincir geçişinde yalnız bir kez sayılır.
            if (_chain != null && _chain.Team != team && _b.State != BallState.Dead)
                PossessionChanged(_chain.Team);
            if (team == _spHoldTeam) _spHoldTeam = -1;   // duran topu savunan takım topu kazandı: ikinci dalga bitti
            EndChain(); _counterClosed = _brkOn = _brkLive = false;
            _chain = new MatchChain { Index = ++_chainNo, Team = team, StartSecond = (int)_tm, StartPhase = PhaseOf(team, _b.X) };
            _r.Chains.Add(_chain); _t[team].Stats.Chains++;
            Emit(MatchEventType.Possession, team, lane: LaneOf(team, _b.Y), phase: _chain.StartPhase);
        }
        private void EndChain() { if (_chain != null) _chain.EndSecond = (int)_tm; }

        // =====================================================================
        // Karar ve uygulama ölçümleri
        // =====================================================================
        /// <summary>Çözümleme kancası (konsol): topu tutanın her kararında seçenekler ve seçilen (tür, kime, havadan, fayda; alıcının takım bakışı x'i).</summary>
        public Action<int, double, double, List<(int kind, double u, double mx, double open, double recv)>, int> OnDecide;
        /// <summary>Ayıklama kancası (konsol koşumu): uçuş sonucu — havadan mı, uçuş uzaklığı, alıcının satırı (−1 yok), varışta alıcı–top ve en yakın rakip–top uzaklığı, sonuç (0 kontrol · 1 hava topu kazanıldı · 2 kaybedildi · 3 kesildi / rakip aldı · 4 boş top · 5 kafa şutu).</summary>
        public Action<bool, double, int, double, double, int, int, double, double, double, double> OnFlightEnd;
        /// <summary>İsteğe bağlı test gözlemi. Oyuncu, ölçüm anahtarı ve o aksiyonun değeri.</summary>
        public Action<int, string, double> OnSkillSample;
        /// <summary>Takım, geometri (duran toplarda taban), pozisyon, vuruş olasılığı, eski zaman engeli (daima false) ve temasla doğrulanan gol.</summary>
        public Action<int, double, double, double, bool, bool> OnShotEstimate;
        /// <summary>İsteğe bağlı analiz. Takım, pas kaynağı, ileri mesafe, uzunluk ve vuruş anı baskısı.</summary>
        public Action<int, string, double, double, double> OnPassAttempt;
        // İstenen alıcı/vuruş noktası, gerçekleşen hedef ve ilk temas ayrı örneklerdir.
        // Dinleyiciler isteğe bağlıdır, simülasyon kurası veya ağ raporu tüketmez.
        public Action<(int team, int passer, int receiver, bool line, bool rushed,
            double aimX, double aimY, double x, double y)> OnPassExecution;
        public Action<(int passer, int receiver, double probability, bool controlled)> OnFirstControl;
        public Action<int, bool> OnPossessionOrRestart;  // takım, taç kararı
        public Action<int, string, double> OnSweepDecision; // takım, eylem, en yakın rakibin varış süresi

        private void SamplePass(PS p, double x, double y, string kind)
        {
            OnPassAttempt?.Invoke(p.Team, kind, Gx(p.Team, x) - Gx(p.Team, p.X),
                Dist(p.X, p.Y, x, y), ClosingPressure(p));
        }
        /// <summary>Yürüyüş dahil sınır sonrası gerçek adım. Yerleşim sıçramaları ve temas düzeltmesi hariç.</summary>
        public Action<int, double, bool> OnPlayerTravel;
        /// <summary>Kalibrasyon için ceza alanı dışı, kaleci konumundan önceki taban ve eski ceza sütunu (artık sıfır). Geç ofsayt hariç.</summary>
        public Action<bool, double, double> OnShotContext;
        /// <summary>Analiz için isabetli şutun kale merkezinden yatay sapması, yüksekliği ve hızı.
        /// Yerleşim önceden üretilmediyse yükseklik ve hız -1. Son alan eski ölçümlerle uyum için daima false.</summary>
        public Action<double, double, double, bool> OnTargetTrajectory;
        private bool _thru;   // ayıklama: son uçuş yerden ara pas mı

        public readonly double[] DbgRun = new double[10];   // ayıklama (Diag): saha oyuncusu koşusu — metre (depar / koşu / yürüyüş), saniye, ham enerji (metre × hız katsayısı), çarpanlı koşu enerjisi, taban enerji, Stamina çarpanı toplamı, form çarpanı toplamı, adım sayısı
        public readonly int[] DbgCross = new int[10];
        /// <summary>Ayıklama (Diag), genişlik talimatı ölçümü — takım başına: 0 kısa pas (&lt; 12 m) · 1 orta (12–25) · 2 uzun (&gt; 25) · 3 kanat değişimi denemesi (yanal ≥ 25 m) · 4 tamamlanan kanat değişimi ·
        /// 5 top kaybından 5 sn içinde rakip yarı sahasında geri kazanma · 6 rakip yarı sahasındaki top kaybı (5'in paydası) · 7 rakip yarı sahasında pas kararı sayısı; DbgWd: 0 holder'a en yakın rakip (m, 7'nin toplamı) ·
        /// 1 rakip savunma bloğunun eni (son 4 saha oyuncusunun yanal yayılımı, m) · 2 o anda 10 m içindeki takım arkadaşı sayısı.</summary>
        public readonly long[,] DbgWidth = new long[2, 12]; public readonly double[,] DbgWd = new double[2, 4];
        /// <summary>Ayıklama (Diag), kontra — takım başına: 0 kendi yarı sahasında canlı top kazanma · 1 12 sn içinde son üçlüğe giriş · 2 15 sn içinde şut · 3 o şutların xG × 1000.</summary>
        public readonly long[,] DbgCounter = new long[2, 4]; private bool _cntOwnHalf;
        /// <summary>Tanı: son üçlüğe giriş koridoru (sol / orta / sağ, takım bakışı) — hücum odağı ölçümü.</summary>
        public readonly long[,] DbgLane = new long[2, 3];
        /// <summary>Tanı: ara pas denemesi (yerden / aşırtma) — pas alımı ölçümü.</summary>
        public readonly long[,] DbgThru = new long[2, 2];
        /// <summary>Ayıklama (Diag), tempo — takım başına: 0 top bırakma (pas / ara pas / orta / şut; kaleci ve duran top dışı) · 1 3 sn'den uzun tutuş · 2 tutuşta müdahaleyle kaybedilen top · 3 son üçlüğe giriş · 4 şut anında şutörle kale arasındaki (|y − 34| &lt; 20) rakip saha oyuncusu toplamı · 5 aceleye gelen pas · 6 rakip yarı sahasında bekleme kararı · 7 rakip yarı sahasında karar sayısı · 8 tamamlanan aceleye gelen pas; DbgTp: 0 tutuş süresi toplamı (sn) · 1 sahiplik başından son üçlüğe girişe geçen süre toplamı (sn) · 2 pas hızı toplamı (m/s) · 3 pas sayısı.</summary>
        public readonly long[,] DbgTempo = new long[2, 10]; public readonly double[,] DbgTp = new double[2, 4];
        /// <summary>Ayıklama (Diag), direktlik — takım başına: 0 kendi üçlüğünde (&lt; 35 m) canlı top kaybı · 1 orta üçlükte · 2 son üçlükte · 3 kendi üçlüğündeki kaybın 10 sn içinde yenen şut · 4 o şutların xG × 1000 · 5 son üçlüğe girişte topun gerisindeki rakip saha oyuncusu toplamı · 6 topu kazandıktan sonra ilk 8 sn'de son üçlüğe giriş · 7 havadan pasta hava düellosu · 8 kazanılan.</summary>
        public readonly long[,] DbgDir = new long[2, 14];
        /// <summary>Ayıklama (Diag), çalım — takım başına: 0 taşıma kararı · 1 sürülen metre toplamı (×10) · 2 çalım (yön kırma) denemesi · 3 kazanılan · 4 sürerken müdahaleyle kaybedilen top · 5 kazanılan faul · 6 kazanılan çalımdan 6 sn içinde şut · 7 o şutların xG × 1000.</summary>
        public readonly long[,] DbgDrib = new long[2, 8]; private double _dribWinAt = -1e9; private int _dribWinTeam = -1; private double _dirLostAt = -1e9; private int _dirLostTeam = -1;
        private void DiagRelease(PS h) { if (h.Gk || h.MustPass) return; double ht = _tm - h.ReceivedAt; DbgTempo[h.Team, 0]++; DbgTp[h.Team, 0] += ht; if (ht > 3.0) DbgTempo[h.Team, 1]++; }
        private void DiagEntry(int team, double tx) { DbgTempo[team, 3]++; DbgTp[team, 1] += _tm - _chain.StartSecond; int back = 0; foreach (var q in _t[1 - team].Pitch) if (!q.Gk && Gx(team, q.X) > tx) back++; DbgDir[team, 5] += back; if (_tm - _chain.StartSecond <= 8) DbgDir[team, 6]++; int own = 0; foreach (var q in _t[team].Pitch) if (!q.Gk && Gx(team, q.X) > 66) own++; DbgDir[team, 9] += own; }
        private void DiagShot(PS sh) { int back = 0; double sx = Gx(sh.Team, sh.X); foreach (var q in _t[1 - sh.Team].Pitch) { if (q.Gk) continue; if (Gx(sh.Team, q.X) > sx && Math.Abs(Gy(sh.Team, q.Y) - 34) < 20) back++; } DbgTempo[sh.Team, 4] += back; }
        // DbgWidth 8 rakip yarı sahasında orta koridora (|y − 34| &lt; 14) pas · 9 tamamlanan · 10 rakip yarı sahasında çalım denemesi · 11 başarılı   // ayıklama: ortaların varış sonucu (0 kontrol · 1 hava topu kazanıldı · 2 hava topu kaybedildi · 3 rakip aldı · 4 boş top; +5 yerden orta)
        private void FlightEnd(int code, double dr = -1, double dopp = -1) { if (_b.IsCross && code >= 0 && code < 5) DbgCross[code + (_b.Lofted ? 0 : 5)]++; if (OnFlightEnd != null && !_b.IsShot && !_b.IsCross) OnFlightEnd(_b.Lofted || _b.Chip, Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1), _b.Receiver?.Row ?? -1, dr, dopp, code, _b.Passer == null ? -1 : _b.Passer.Gk ? 1 : _b.Chip ? 2 : _thru ? 3 : 0, _b.Passer == null ? -1 : Gx(_b.Passer.Team, _b.FX0), Gx(_b.LastTeam, _b.FX1), Gy(_b.LastTeam, _b.FY1) - 34, Gy(_b.LastTeam, _b.FY0) - 34); }   // y'ler işaretli (orta çizgiden sapma): kanat değişimi ölçülebilsin

        private double _dbgLostAt = -1e9; private int _dbgLostTeam = -1; private bool _dbgSnap; private double _dbgSnapAt = -1e9; private int _dbgSnapTeam = -1; public readonly long[,] DbgCp = new long[2, 12]; private int _dbgFirstPass;
        /// <summary>Ayıklama: rakip yarı sahasında topu kazanan takımın İLK pası — uzunluk (8: < 15 m, 9: 15–25, 10: 25+) ve sonucu (11: tamamlandı; Gain'de).</summary>
        private void DbgFirstPass(PS h, double len)
        {
            if (_dbgFirstPass != 1 || _dbgLostTeam < 0 || h.Team == _dbgLostTeam) return;
            _dbgFirstPass = 2; DbgCp[_dbgLostTeam, len < 15 ? 8 : len <= 25 ? 9 : 10]++;
        }
        /// <summary>Ayıklama (Diag): pas uzunluğu sınıfı, kanat değişimi, rakip yarı sahasında sıkışıklık (en yakın rakip, 10 m içindeki arkadaş) ve rakip savunma bloğunun eni.</summary>
        private void DiagPass(PS h, PS m)
        {
            double d = Dist(h, m); int team = h.Team;
            DbgWidth[team, d < 12 ? 0 : d <= 25 ? 1 : 2]++;
            if (_b.Switch) DbgWidth[team, 3]++;
            _b.Central = Gx(team, m.X) > 52.5 && Math.Abs(m.Y - 34) < 14; if (_b.Central) DbgWidth[team, 8]++;
            if (Gx(team, h.X) <= 52.5) { double pr = Gx(team, m.X) - Gx(team, h.X); DbgDir[team, pr > 5 ? 10 : pr < -5 ? 12 : 11]++; DbgDir[team, 13]++; return; }
            DbgWidth[team, 7]++;
            double near = 99; int mates = 0; var ys = new List<double>();
            foreach (var q in _t[1 - team].Pitch) { if (q.Gk) continue; double dq = Dist(q, h); if (dq < near) near = dq; ys.Add(q.Y); }
            foreach (var q in _t[team].Pitch) if (q != h && !q.Gk && Dist(q, h) <= 10) mates++;
            DbgWd[team, 0] += near; DbgWd[team, 2] += mates;
            { double my = 0; int c = 0; foreach (var q in _t[team].Pitch) if (!q.Gk) { my += q.Y; c++; } my /= Math.Max(1, c); double v = 0; foreach (var q in _t[team].Pitch) if (!q.Gk) v += (q.Y - my) * (q.Y - my); DbgWd[team, 3] += Math.Sqrt(v / Math.Max(1, c)); }   // kendi saha oyuncularının yanal yayılımı (σ, m)
            // rakip savunma bloğunun eni: kendi kalesine en yakın 4 saha oyuncusunun yanal yayılımı
            var back = _t[1 - team].Pitch.Where(q => !q.Gk).OrderByDescending(q => Gx(team, q.X)).Take(4).Select(q => q.Y).ToList();
            if (back.Count >= 2) DbgWd[team, 1] += back.Max() - back.Min();
        }

        // Pozisyon almanın katkısı yalnızca sonuç veren savunma sekansında yazılır.
        // Aynı hücumdaki yan paslarla veya her simülasyon adımında puan birikmez.
        private void CreditProtection(PS defender, string action, double amount)
        {
            if (_chain == null || _chain.Team == defender.Team || defender.LastProtection == _chain.Index ||
                !defender.OnPitch || defender.Gk || _tm < defender.BeatenUntil) return;
            double credit = Math.Min(amount, 0.18 - defender.ProtectionPoints);
            if (credit < 0.001) return;
            defender.LastProtection = _chain.Index;
            defender.ProtectionPoints += credit;
            defender.Rec.Points += credit;
            OnSkillSample?.Invoke(defender.P.Id, action, credit);
        }

        // Geçilen oyuncunun arkasında başka bir oyuncu topu kurallara uygun kazanırsa.
        private void CreditCover(PS defender, PS holder)
        {
            if (Gx(defender.Team, holder.X) > 35 || _tm - holder.LastChallenge > 4) return;
            foreach (var beaten in defender.Own.Pitch)
            {
                if (beaten == defender || beaten.FollowOf != holder || _tm >= beaten.FollowUntil ||
                    Dist(beaten, holder) > 10) continue;
                CreditProtection(defender, "CoverWon", 0.05);
                return;
            }
        }

        // Geri pas anında en tehlikeli, ofsaytta olmayan merkez koşusunun önünde
        // fiilen duran tek savunmacıyı seç. Sadece bir oyuncuya puan yazılır.
        private void CreditClosedLane(PS holder, PS target)
        {
            int team = holder.Team;
            double x = Gx(team, holder.X);
            if (holder.Gk || x < L - 42 || Gx(team, target.X) > x - 3) return;
            double line = OffsideLine(team), best = 0;
            PS selected = null;
            foreach (var option in holder.Own.Pitch)
            {
                double depth = Gx(team, option.X), width = Math.Abs(option.Y - 34);
                if (option.Gk || depth < L - 25 || depth < x + 5 || depth > line || width > 16) continue;
                double dx = option.X - holder.X, dy = option.Y - holder.Y;
                double length2 = dx * dx + dy * dy;
                if (length2 > 30 * 30) continue;
                foreach (var d in _t[1 - team].Pitch)
                {
                    if (d.Gk || _tm < d.BeatenUntil || _tm < d.DownUntil) continue;
                    double fraction = ((d.X - holder.X) * dx + (d.Y - holder.Y) * dy) / length2;
                    if (fraction < 0.15 || fraction > 0.95) continue;
                    double gap = Dist(d.X, d.Y, holder.X + fraction * dx, holder.Y + fraction * dy);
                    if (gap > 1.5) continue;
                    double threat = depth - 0.5 * width - 3 * gap;
                    if (threat > best) { best = threat; selected = d; }
                }
            }
            if (selected != null) CreditProtection(selected, "ClosedLane", 0.025);
        }

        /// <summary>Ölçüm (Diag): tamamlanan pasın / arkadaşa ulaşan ortanın ayak sınıfı sayacı (DbgFoot) — etiket bu uçuşa aitse (aynı vuran, aynı çıkış anı).</summary>
        private void DbgFootOk() { if (_b.FootTagBy != _b.Passer || _b.FootTagAt != _b.FT0) return; if (_b.FootTag == 1) DbgFoot[1]++; else if (_b.FootTag == 2) DbgFoot[3]++; else if (_b.FootTag == 3) DbgFoot[5]++; else if (_b.FootTag == 4) DbgFoot[9]++; }

        // Aynı saniyede gol ve değişiklik olduğunda olay sırası korunur.
        private void RecordScoreForRatings(int scoringTeam)
        {
            foreach (var p in _all) if (p.OnPitch)
            {
                if (p.Team == scoringTeam) p.GoalsFor++;
                else p.GoalsAgainst++;
            }
        }

        private void RefreshResultPts()
        {
            double total = Math.Max(1.0, _r.TotalSeconds);
            foreach (var p in _all)
            {
                var r = p.Rec;
                if (!r.Played) continue;
                double until = r.OffSecond < 0 ? _tm : Math.Min(_tm, r.OffSecond);
                double seconds = Clamp(until - r.OnSecond, 0, total);
                int diff = p.GoalsFor - p.GoalsAgainst;
                double result = diff > 0 ? 0.15 + 0.03 * Math.Min(3, diff - 1)
                    : diff < 0 ? -0.15 - 0.05 * Math.Min(3, -diff - 1) : 0;
                double cleanSheet = p.GoalsAgainst == 0 ? 0.20 * Math.Min(seconds, p.DefensiveSeconds) : 0;
                // Kısa girişte sıradan olayların etkisi kademeli açılır.
                // Gol, asist veya kırmızı kartın ağırlığı son dakikada da korunur.
                double weight = r.Goals + r.Assists > 0 || r.Red ? 1 : 0.6 + 0.4 * Math.Min(1, seconds / 1800);
                r.ResultPts = ((result - 0.12) * seconds + cleanSheet) / total + r.Points * (weight - 1);
            }
        }

        private void Finish()
        {
            RefreshResultPts();
            for (int ti = 0; ti < 2; ti++) { _t[ti].Stats.Passes = _t[ti].Passes; _t[ti].Stats.PassesOk = _t[ti].PassesOk; }   // rapor: pas sayıları (anında sonuçta maç sonu ekranı)
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti];
                foreach (var p in t.All)
                {
                    var r = p.Rec; r.EnergyEnd = p.Energy;
                    if (p.OnPitch) r.OffSecond = -1;
                    if (r.OnSecond < 0) continue;
                    r.Points += r.ResultPts;
                    r.ResultPts = 0;
                }
            }
        }

        // =====================================================================
        // Taktik günlüğü ve maç olayları
        // =====================================================================
        /// <summary>Taktik kaydı satırı (MatchReport.TacticLog): kim = insan takımında "manager", değilse "AI" (otomatik oynatmada insan kulübü de); who verilirse o yazılır (insan takımında oyuncuların kendi okuması: "players").</summary>
        private void TacLog(int team, string kind, string text, string who = null)
        {
            int sec = _period == 4 ? (int)_tm : Math.Min((int)_tm, Math.Max(1, _r.TotalSeconds)); var (minute, added) = _r.MinuteOf(sec, _period == 4 ? _lastPlay : _period);
            _r.TacticLog.Add(new TacticLogEntry { At = _tm, Minute = added > 0 ? $"{minute}+{added}" : minute.ToString(), Team = team, Kind = kind, Who = who ?? (_t[team].In.Human ? "manager" : "AI"), Text = text });
        }
        private static string Fd(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        /// <summary>İki düğme setinin farkı (yalnız değişenler): "tempo 0.40→0.45, risk 0.40→0.50 …"; değişen yoksa "dials unchanged".</summary>
        private static string DialDiff(MatchRatings.Dials a, MatchRatings.Dials b)
        {
            var parts = new List<string>();
            void D(string name, double x, double y) { if (Math.Abs(x - y) >= 0.005) parts.Add($"{name} {Fd(x)}→{Fd(y)}"); }
            D("tempo", a.Tempo, b.Tempo); D("directness", a.Direct, b.Direct); D("width", a.Width, b.Width); D("press", a.Press, b.Press); D("risk", a.Risk, b.Risk); D("forward", a.Forward, b.Forward);
            D("line", a.Line, b.Line); D("dribble", a.Dribble, b.Dribble); D("tackle", a.Tackle, b.Tackle); D("time-wasting", a.TimeWaste, b.TimeWaste); D("counter", a.Counter, b.Counter); D("patience", a.Patience, b.Patience); D("reception", a.Reception, b.Reception); D("shoot", a.Shoot, b.Shoot); D("long-shot", a.LongShot, b.LongShot);
            D("cross-freq", a.CrossFreq, b.CrossFreq); D("marking", a.Mark, b.Mark); D("counter-press", a.CounterPress, b.CounterPress);
            D("focus-side", a.FocusSide, b.FocusSide); D("focus-wide", a.FocusWide, b.FocusWide);
            return parts.Count == 0 ? "dials unchanged" : string.Join(", ", parts);
        }

        private MatchEvent Emit(MatchEventType type, int team, Lane lane = Lane.Centre, MatchPhase phase = MatchPhase.BuildUp, int player = -1, int other = -1, bool success = false, ChanceType chance = ChanceType.BoxShot, double xg = 0, ShotOutcome outcome = ShotOutcome.Missed, string text = "", bool secret = false, DismissalKind dismissal = DismissalKind.Unknown)
        {
            // Son düdük penaltıyı veya havadaki şutu bekler. Tabela süresi gerçek olay saatini sınırlamaz.
            int sec = (int)_tm;
            // Gösterim dakikası (MatchReport.MinuteOf): süren dakika; bölümün başlangıcından geçen süre bölümün taban dakikasına eklenir (ilk yarının ek süresi atılır), tavanı aşan kısım ek süre.
            // Devre / ara düdüğü bittiği bölüme yazılır (bölüm düdükten sonra değişir); atışların olayları oyunun son bölümünün dakikasıyla.
            var (minute, added) = _r.MinuteOf(sec, _period == 4 ? _lastPlay : _period);
            var e = new MatchEvent { Second = sec, At = _tm, Minute = minute, Added = added, Type = type, Team = team, Lane = lane, Phase = phase, PlayerId = player, OtherId = other, Success = success, Chance = chance, Xg = xg, Outcome = outcome, Chain = _chain?.Index ?? 0, Text = text, HomeGoals = _r.HomeGoals, AwayGoals = _r.AwayGoals, Secret = secret, Dismissal = dismissal };
            _r.Events.Add(e);
            if (_chain != null && type != MatchEventType.KickOff && type != MatchEventType.HalfTime && type != MatchEventType.FullTime) _chain.Events.Add(e);
            return e;
        }

        private static Lane LaneOf(int team, double y) { double ty = Gy(team, y); return ty < 22 ? Lane.Left : ty > 46 ? Lane.Right : Lane.Centre; }
        private static MatchPhase PhaseOf(int team, double x) { double tx = Gx(team, x); return tx < 35 ? MatchPhase.BuildUp : tx < 70 ? MatchPhase.Progress : MatchPhase.Create; }
    }
}
