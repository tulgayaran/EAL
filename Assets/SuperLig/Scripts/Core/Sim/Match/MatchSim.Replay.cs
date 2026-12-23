using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    /// <summary>Canlı ekran için bir adımın görüntüsü: oyuncu yerleri (metre; sahada olmayan −1), top ve topu tutan.</summary>
    public sealed class SimFrame
    {
        public double T; public float[] X, Y; public float BallX, BallY, BallZ; public int Holder = -1, Receiver = -1; public bool Kick, Dead;
        public byte[] Role;   // ayıklama: oyuncunun bu adımdaki savunma rolü (0 şekil · 1 ilk presçi · 2 ikinci presçi · 3 pas okuyucu · 4 markajcı · 5 alıcı · 6 kaleci baskısı · 7 kanattaki topa çıkan bek · 8 örtücü stoper · 9 toparlanma koşusu · 10 geçildiği sürücüyü peşinden kovalayan)
        public float[] TX, TY;   // maç kaydı: oyuncunun bu adımdaki hedef noktası (motor çerçevesi)
        public byte[] Flags;     // maç kaydı: bit0 sprint · bit1 topla sürüyor (Carrying) · bit2 topa / rakibe koşuyor (Chase) · bit3 hızlanma (Burst) · bit4 geçilmiş (Beaten)
        public byte BallState;   // 0 oyuncuda · 1 uçuşta · 2 boşta · 3 ölü
        public bool Lofted, IsShot, IsCross;
        public ShotMeasurement Impact;
        /// <summary>Zaman geçirmenin fazlası: bu kare duran topun / kalecinin elinde tutmanın zaman geçirmeyle uzayan kısmında — ekran bu kareleri hızlı sarar (MatchPage; GameConfig.MatchWasteScreenSpeed): süre motorda yanar, izleyen beklemez.</summary>
        public bool Waste;
        /// <summary>Sahipsiz top bu adımda alındıysa alındığı andaki yeri (yuvarlanmanın vardığı nokta); alınmadıysa NaN. Bu karede BallX / BallY topu alanın önündeki yerdir — ekran (MatchScene) topu, oyuncu değene kadar
        /// bu noktaya doğru kendi yolunda çizer: iki kare arası düz çizilen top, oyuncu daha yanına gelmeden onun önüne doğru kıpırdıyordu (duran topta göze batar).</summary>
        public float FreeX = float.NaN, FreeY = float.NaN;
        public int DuelA = -1, DuelB = -1, Intercept = -1, Kicker = -1;   // bu adımda ikili mücadele (hücumcu, savunmacı) / pas kesen oyuncu / topa vuran (pas, orta, şut, uzaklaştırma) — ekranda vurgulanır   // Dead: top ölü (duran top bekleniyor / sevinç)   // Kick: bu adımda topa vuruldu (pas, orta, şut, uzaklaştırma)
    }

    /// <summary>Maç kaydı: topu tutanın bir kararı — saniye, oyuncu, seçilen tür (0 pas · 1 taşıma · 2 şut · 3 bekleme · 4 orta · 5 ara pas), hedef oyuncu, seçilenin faydası, seçeneklerin özeti.</summary>
    public sealed class SimDecision { public double T; public int Player, Kind, Target = -1; public double U; public string Options = ""; }

    public sealed partial class MatchSim
    {
        public IEnumerable<LivePlayer> Live(int team) => _t[team].All.Select(p => new LivePlayer { PlayerId = p.P.Id, Slot = p.Slot, OnPitch = p.OnPitch, Gk = p.Gk, Used = p.Rec.OnSecond >= 0, Row = p.Row, Energy = p.Energy, Rec = p.Rec, Mood = p.MoodState });
        /// <summary>
        /// Skor satırının altına yazılan olaylar (LATEST SCORES), zaman sırasıyla ve <paramref name="reveal"/> saniyesine kadar (o maçı izleyen menajerin ekranında olmuş olanlar):
        /// gol · penaltıdan gol (maç kaydındaki MatchGoal.Penalty ile aynı kural) · kaçan penaltı (kurtarılan, direkten dönen ya da dışarı giden — vuran oyuncu) · kırmızı kart (ikinci sarıdan da) ·
        /// sakatlanıp çıkan. Sakatlanıp çıkan = sakatlık ANINDA sahadan
        /// çıkan oyuncu: orta / ağır sakat (devam edemez — yerine oyuncu girsin girmesin) ve hafif sakatlıkta yerine kimse giremeden çıkan. Hafif sakatlıkta oyuncu değişikliğiyle
        /// çıkan YAZILMAZ — ne yapay zekânın o anda yaptığı değişiklik ne de oynamayı sürdüren oyuncunun sonradan oyundan alınması (o bir sakatlık çıkışı değil, oyuncu değişikliğidir).
        /// </summary>
        public List<ScoreItem> ScoreItems(double reveal = double.MaxValue)
        {
            var items = new List<ScoreItem>();
            foreach (var ev in _r.Events)
            {
                if (ev.Second > reveal) break;
                if (ev.Measurement != null && ev.Measurement.Arrival > reveal) continue;
                if ((ev.Type == MatchEventType.OwnGoal || ev.Type == MatchEventType.NonShotGoal) && ev.At > reveal) continue;   // olaylar zaman sırasıyla eklenir
                if (ev.IsGoal) items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ev.Type == MatchEventType.OwnGoal ? ScoreItemKind.OwnGoal : ev.Chance == ChanceType.Penalty ? ScoreItemKind.PenaltyGoal : ScoreItemKind.Goal });
                else if (ev.Type == MatchEventType.Chance && ev.Chance == ChanceType.Penalty && ev.Outcome != ShotOutcome.Goal && ev.PlayerId >= 0) items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ScoreItemKind.PenaltyMissed });
                else if (ev.Type == MatchEventType.RedCard && ev.PlayerId >= 0) items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ScoreItemKind.RedCard });
                else if (ev.Type == MatchEventType.Injury && ev.PlayerId >= 0 && (ev.Team == 0 || ev.Team == 1))
                {
                    PlayerMatch rec = null; foreach (var p in _t[ev.Team].All) if (p.P.Id == ev.PlayerId) { rec = p.Rec; break; }
                    if (rec == null || rec.Red || rec.OffSecond != ev.Second) continue;   // o anda çıkmadı: oynamayı sürdürdü (sonradan oyundan alınsa da yazılmaz)
                    bool light = rec.Injury == null || rec.Injury.Value <= InjurySeverity.Light, subbed = false;   // çıktığı sakatlığın derecesi (oyuncu çıktıktan sonra yeniden sakatlanamaz: kayıttaki son derece odur)
                    if (light) foreach (var x in _r.Events) if (x.Type == MatchEventType.Substitution && x.Second == ev.Second && x.Team == ev.Team && x.OtherId == ev.PlayerId) { subbed = true; break; }
                    if (light && subbed) continue;   // hafif sakat, yerine oyuncu girdi: oyuncu değişikliği
                    items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ScoreItemKind.InjuredOff });
                }
            }
            return items;
        }

        /// <summary>Kadro durumu GÖSTERİM saatine göre: motor ekranın önünde koşar (sonraki haylaytı bulmak için dakikalarca ilerleyebilir); sahada olan / çıkan / giren t anına göre verilir ki ekran 75. dakikada "off 79'" göstermesin.</summary>
        public IEnumerable<LivePlayer> LiveAt(int team, double t) => _t[team].All.Select(p =>
        {
            bool used = p.Rec.OnSecond >= 0 && p.Rec.OnSecond <= t;
            bool on = used && (p.Rec.OffSecond < 0 || p.Rec.OffSecond > t);
            return new LivePlayer { PlayerId = p.P.Id, Slot = p.Slot, OnPitch = on, Gk = p.Gk, Used = used, Row = p.Row, Energy = EnergyAt(p, t), Rec = p.Rec, Mood = MoodAt(p, t) };
        });

        /// <summary>Kırmızı kart gören oyuncunun faul yaptığı yer atıldıktan sonra bu kadar sorulabilir (sn; yalnız görüntü).</summary>
        public const double SentOffShow = 2.0;

        /// <summary>Yalnız görüntü: kırmızı kart gören oyuncu atıldığı adımda sahadan düşer, karelerde yeri yoktur — ekran son yarım saniyelik koşusunu faul yaptığı bu yere kadar çizer, kırmızı kartla kenara yürümesini
        /// buradan başlatır (yoksa oyuncu müdahaleye varamadan donar, kart metrelerce uzaktan verilmiş görünür). i: karedeki sıra (FrameIds), t: kare saati. Karelere yazılmaz: kayıt ve sağlama aynı kalır.</summary>
        public bool SentOffSpot(int i, double t, out float x, out float y)
        {
            x = y = -1f;
            if (i < 0 || i >= _all.Count) return false;
            var p = _all[i];
            if (p.OnPitch || !p.Rec.Red || t < p.Rec.OffTime - 1e-6 || t >= p.Rec.OffTime + SentOffShow) return false;
            x = (float)p.X; y = (float)p.Y; return true;
        }

        /// <summary>Canlı ekran: açıkken her adımın yerleri saklanır (yalnızca izlenen maçta).</summary>
        public bool KeepFrames { get; set; }
        public List<SimFrame> Frames { get; } = new List<SimFrame>();
        /// <summary>Maç kaydı (KeepFrames açıkken): topu tutanın her kararı.</summary>
        public List<SimDecision> Decisions { get; } = new List<SimDecision>();
        /// <summary>Canlı istatistik (KeepFrames açıkken): pas denemeleri (ok=false, vuruş anı) ve tamamlanan paslar (ok=true, varış anı) — ekran saatine kadar sayılır (motor 25 sn önde koşar).</summary>
        public List<(float t, byte team, bool ok)> PassLog { get; } = new List<(float, byte, bool)>();
        public IReadOnlyList<int> FrameIds => _all.Select(p => p.P.Id).ToList();
        /// <summary>t anından sonraki ilk karenin dizini (yoksa Frames.Count).</summary>
        public int FrameIndexAfter(double t)
        {
            int lo = 0, hi = Frames.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (Frames[mid].T <= t) lo = mid + 1; else hi = mid; }
            return lo;
        }
        /// <summary>t anındaki ve bir sonraki kare (ara değerleme için); yoksa null.</summary>
        public SimFrame FrameAt(double t, out SimFrame next)
        {
            next = null; if (Frames.Count == 0) return null;
            int lo = 0, hi = Frames.Count - 1;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (Frames[mid].T <= t) lo = mid; else hi = mid - 1; }
            if (lo + 1 < Frames.Count) next = Frames[lo + 1];
            return Frames[lo];
        }

        private int _duelA = -1, _duelB = -1, _intercept = -1;   // bu adımın karesine yazılacak mücadele / kesme

        private void Record()
        {
            // ROL ETİKETİ HER ADIMDA SIFIRLANIR (karar): DbgRole yalnız kayıt bilgisi değildir — yerleşme kuralları da okur (şekildeki oyuncu mu, markajcı mı, topa çıkan bek mi…). Sıfırlama eskiden yalnız kare
            // yazılırken yapılıyordu: kare tutulmayan maçta (gün sonu tekrarı, arka plan ligleri, INSTANT RESULT) etiket önceki adımlardan kalıyor, aynı girdi ve aynı seed ile BAŞKA bir maç oynanıyordu
            // (izlenen maç 1-4, kayda geçen 2-2). Kare tutulsun tutulmasın motorun durumu aynıdır.
            if (!KeepFrames) { for (int i = 0; i < _all.Count; i++) _all[i].DbgRole = 0; return; }
            if (_tm >= _energyLogAt) { _energyLogAt = _tm + 5.0; foreach (var p in _all) LogEnergy(p); }   // enerji günlüğü: 5 sn'de bir (ekran gösterim saatine göre okur)
            var f = new SimFrame { T = _tm, X = new float[_all.Count], Y = new float[_all.Count], BallX = (float)_b.X, BallY = (float)_b.Y, BallZ = (float)_b.Z, Holder = _b.Holder?.P.Id ?? -1, Receiver = _b.State == BallState.Flight ? (_b.Receiver?.P.Id ?? -1) : -1, Kick = _kick, Kicker = _kick ? (_b.Passer?.P.Id ?? -1) : -1, Dead = _b.State == BallState.Dead, Waste = _tm >= _wasteFrom && _tm < _wasteUntil && (_b.State == BallState.Dead || _b.Holder != null && _b.Holder.Gk), DuelA = _duelA, DuelB = _duelB, Intercept = _intercept };
            _kick = false; _duelA = _duelB = _intercept = -1;
            if (_b.State == BallState.Held && _b.Holder != null) { f.FreeX = _freeX; f.FreeY = _freeY; }
            _freeX = _freeY = float.NaN;
            f.Role = new byte[_all.Count]; f.TX = new float[_all.Count]; f.TY = new float[_all.Count]; f.Flags = new byte[_all.Count];
            f.BallState = (byte)(_b.State == BallState.Held ? 0 : _b.State == BallState.Flight ? 1 : _b.State == BallState.Loose ? 2 : 3); f.Lofted = _b.Lofted || _b.Chip; f.IsShot = _b.IsShot; f.IsCross = _b.IsCross;
            for (int i = 0; i < _all.Count; i++)
            {
                var p = _all[i]; f.X[i] = p.OnPitch ? (float)p.X : -1f; f.Y[i] = p.OnPitch ? (float)p.Y : -1f; f.Role[i] = p.DbgRole; p.DbgRole = 0;
                f.TX[i] = (float)p.TX; f.TY[i] = (float)p.TY;
                f.Flags[i] = (byte)((p.Sprint ? 1 : 0) | (p.Carrying && p == _b.Holder ? 2 : 0) | (p.Chase ? 4 : 0) | (_tm < p.BurstUntil ? 8 : 0) | (_tm < p.BeatenUntil ? 16 : 0));
            }
            f.Impact = _frameImpact; _frameImpact = null;
            Frames.Add(f);
        }
    }
}
