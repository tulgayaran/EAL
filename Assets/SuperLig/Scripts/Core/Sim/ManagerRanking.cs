using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// MENAJER BAŞARI SIRALAMASI (Home › MANAGER RANKING): insan menajerlerin bu sezonki başarı puanı. Kayıtta TUTULMAZ — her seferinde dünyanın o anki durumundan
    /// (lig tablosu, kupa turları) hesaplanır; bu yüzden her maçtan sonra kendiliğinden güncellenir, ağda her makinede aynı çıkar ve eski kayıt açılınca da görünür.
    /// Kalemler (puanların hepsi GameConfig.Success*):
    /// • LİG SIRASI — Premier League'de O ANKİ sıra: 1. 100 · 2. 60 · 3. 45 · 4. 30 · 5. 20 · 6. 10; son üç sıra (küme düşme hattı) −100. Sıra değişince puan da değişir,
    ///   sezon sonunda kesinleşir. Kulüp ilk lig maçını oynayana kadar 0 (maç oynanmadan tablo ada göre dizilir — sıra anlamsız).
    /// • FARK — menajerler arası lig puanı farkı: her menajer, ligde kendisinden az puanı olan her insan menajerle arasındaki puan farkı kadar alır
    ///   (5 menajerde birinci dört farkın toplamını, ikinci üç farkın toplamını … sonuncu 0).
    /// • AVRUPA — Şampiyonlar Ligi / Avrupa Ligi'nde ulaşılan en ileri tur: çeyrek final · yarı final · final (ikincilik puanı) · şampiyonluk. Tura çıkıldığı an yazılır
    ///   (eşleşme kurulunca); puanlar toplanmaz — yarı finale çıkan çeyrek puanını bırakıp yarı final puanını alır.
    /// • KUPA — FA Cup'ta ve Carabao Cup'ta aynı kural (iki kupanın puanı toplanır); Community Shield'ı kazanan SuccessCommunityShield alır (maç oynanınca).
    /// Oyunda olmayan yarışmaların puanları (Conference League, Super Cup, Club World Cup) GameConfig'de hazır durur; yarışma eklenince buraya bağlanır.
    /// SEZON SONU: takvimdeki SeasonEnd günü (lig, Avrupa ve kupa finalleri bittikten sonra) sezonun kesinleşen puanı kulübe işlenir (Club.SuccessSeasons — kayda girer; CloseSeason).
    /// GRAFİK (Home › MANAGER RANKING ›): History — her menajerin sezon sezon BİRİKİMLİ toplamı ve her sezonun kendi puanı; süren sezon o anki canlı puanıyla son nokta olur.
    /// PUAN TABLOSU (aynı pencerenin sol altı): LeagueTable (lig sırası → puan) ve CupTable (kupa → şampiyon / ikinci / yarı final / çeyrek final puanı) — hangi başarının kaç puan olduğu.
    /// </summary>
    public static class ManagerRanking
    {
        /// <summary>Kupada ulaşılan en ileri tur. Puan dizisindeki yer: Winner [0] · Final [1] (ikincilik) · SemiFinal [2] · QuarterFinal [3].</summary>
        public enum Finish { None = 0, QuarterFinal = 1, SemiFinal = 2, Final = 3, Winner = 4 }

        public sealed class Row
        {
            public int Rank, Seat, ClubId;
            public string Manager, Club;
            /// <summary>Lig durumu: sıra (0 = Premier League'de değil), oynadığı maç, lig puanı; Relegation = küme düşme hattında.</summary>
            public int LeaguePos, LeaguePlayed, LeaguePts; public bool Relegation;
            /// <summary>Avrupa kupası (yoksa null) ve orada / FA Cup'ta / Carabao Cup'ta ulaşılan tur; Community Shield'ı kazandı mı.</summary>
            public EuroCompetition Euro; public Finish EuroFinish, CupFinish, LeagueCupFinish; public bool ShieldWon;
            /// <summary>Başarı puanı kalemleri: lig sırası (küme düşme dâhil) · menajerler arası fark · Avrupa · yurt içi kupalar (FA Cup + Carabao Cup + Community Shield).</summary>
            public int League, Gap, Europe, Cup;
            public int Total => League + Gap + Europe + Cup;
        }

        private sealed class St { public int ClubId; public string Name; public int P, GF, GA, Pts, Rank; public int GD => GF - GA; }

        /// <summary>Dizideki tur puanı (dizi kısa ya da boşsa 0).</summary>
        public static int PointsOf(int[] table, Finish f)
        {
            int i = f == Finish.Winner ? 0 : f == Finish.Final ? 1 : f == Finish.SemiFinal ? 2 : f == Finish.QuarterFinal ? 3 : -1;
            return table != null && i >= 0 && i < table.Length ? table[i] : 0;
        }

        /// <summary>Lig sırasının puanı: ilk sıralar GameConfig.SuccessLeague, son SuccessRelegationSpots sıra SuccessRelegation, arası 0.</summary>
        public static int LeaguePoints(int pos, int clubs, GameConfig c = null)
        {
            c ??= GameConfig.Current;
            if (pos <= 0) return 0;
            if (c.SuccessLeague != null && pos <= c.SuccessLeague.Length) return c.SuccessLeague[pos - 1];
            return pos > clubs - c.SuccessRelegationSpots ? c.SuccessRelegation : 0;
        }

        public static Finish EuroFinishOf(EuroCompetition e, int clubId)
        {
            if (e == null || !e.Has(clubId)) return Finish.None;
            if (e.WinnerId == clubId) return Finish.Winner;
            var best = Finish.None;
            foreach (var r in e.Rounds)
            {
                if (!r.Ties.Any(t => t.HighId == clubId || t.LowId == clubId)) continue;
                var f = r.Stage == EuroStage.QuarterFinals ? Finish.QuarterFinal : r.Stage == EuroStage.SemiFinals ? Finish.SemiFinal : r.Stage == EuroStage.Final ? Finish.Final : Finish.None;
                if (f > best) best = f;
            }
            return best;
        }

        public static Finish CupFinishOf(DomesticCup cup, int clubId)
        {
            if (cup == null || !cup.Has(clubId)) return Finish.None;
            if (cup.WinnerId == clubId) return Finish.Winner;
            var best = Finish.None;
            foreach (var r in cup.Rounds)
            {
                if (!r.Ties.Any(t => t.HighId == clubId || t.LowId == clubId)) continue;
                var f = r.Stage == CupStage.QuarterFinals ? Finish.QuarterFinal : r.Stage == CupStage.SemiFinals ? Finish.SemiFinal : r.Stage == CupStage.Final ? Finish.Final : Finish.None;
                if (f > best) best = f;
            }
            return best;
        }

        public static Finish LeagueCupFinishOf(LeagueCup cup, int clubId)
        {
            if (cup == null || !cup.Has(clubId)) return Finish.None;
            if (cup.WinnerId == clubId) return Finish.Winner;
            var best = Finish.None;
            foreach (var r in cup.Rounds)
            {
                if (!r.Ties.Any(t => t.HighId == clubId || t.LowId == clubId)) continue;
                var f = r.Stage == LeagueCupStage.QuarterFinals ? Finish.QuarterFinal : r.Stage == LeagueCupStage.SemiFinals ? Finish.SemiFinal : r.Stage == LeagueCupStage.Final ? Finish.Final : Finish.None;
                if (f > best) best = f;
            }
            return best;
        }

        /// <summary>Puan tablosunun kupa satırı: ad, puanlar [şampiyon, ikinci, yarı final, çeyrek final] (tek maçlık kupada yalnız şampiyon; 0 = puan yok) ve yarışma oyunda var mı
        /// (Active = false: puanı ayarda hazır, yarışma oyuna eklenip Compute'a bağlanınca true yapılır — ekranda soluk gösterilir).</summary>
        public sealed class CupPoints { public string Name; public int[] Points; public bool Active; }

        /// <summary>Puan tablosunun kupa satırları, ekrandaki sırayla: Champions League · Europa League · FA Cup · Carabao Cup · Community Shield (puanlar GameConfig.Success*).</summary>
        public static List<CupPoints> CupTable(GameConfig c = null)
        {
            c ??= GameConfig.Current;
            int[] Four(int[] t) { var r = new int[4]; for (int i = 0; i < r.Length; i++) r[i] = t != null && i < t.Length ? t[i] : 0; return r; }
            return new List<CupPoints>
            {
                new CupPoints { Name = EuroCompetition.KindName(CompetitionKind.ChampionsLeague), Points = Four(c.SuccessChampionsLeague), Active = true },
                new CupPoints { Name = EuroCompetition.KindName(CompetitionKind.EuropaLeague), Points = Four(c.SuccessEuropaLeague), Active = true },
                new CupPoints { Name = "FA Cup", Points = Four(c.SuccessFaCup), Active = true },
                new CupPoints { Name = LeagueCup.DefaultName, Points = Four(c.SuccessLeagueCup), Active = true },
                new CupPoints { Name = CommunityShield.DefaultName, Points = new[] { c.SuccessCommunityShield, 0, 0, 0 }, Active = true },
            };
        }

        /// <summary>Puan tablosunun lig satırı: (sıra etiketi, puan) — puan alan ilk sıralar tek tek ("1" … "6"), sonra küme düşme hattı ("18–20"; lig clubs takımlı).</summary>
        public static List<(string Label, int Points)> LeagueTable(int clubs, GameConfig c = null)
        {
            c ??= GameConfig.Current; var list = new List<(string Label, int Points)>();
            for (int i = 0; c.SuccessLeague != null && i < c.SuccessLeague.Length; i++) list.Add(((i + 1).ToString(GameConfig.Culture), c.SuccessLeague[i]));
            int spots = Math.Max(0, Math.Min(c.SuccessRelegationSpots, clubs));
            if (spots > 0) list.Add((spots == 1 ? clubs.ToString(GameConfig.Culture) : $"{(clubs - spots + 1).ToString(GameConfig.Culture)}–{clubs.ToString(GameConfig.Culture)}", c.SuccessRelegation));
            return list;
        }

        /// <summary>Sezon sonu (takvimdeki SeasonEnd günü; GameSession gün ilerleyişi): her insan kulübünün bu sezonki başarı puanı kulübe işlenir (Club.SuccessSeasons).
        /// Sezon başına bir kez yazar (ikinci çağrı dokunmaz); kulübün atladığı sezon varsa 0 ile doldurulur. Dönen liste yazılan satırlardır (günlük için).</summary>
        public static List<Row> CloseSeason(World w)
        {
            int season = Math.Max(1, w.Calendar.Season); var done = new List<Row>();
            foreach (var r in Compute(w))
            {
                var club = w.GetClub(r.ClubId); if (club == null || club.SuccessSeasons.Count >= season) continue;
                while (club.SuccessSeasons.Count < season - 1) club.SuccessSeasons.Add(0);
                club.SuccessSeasons.Add(r.Total); done.Add(r);
            }
            return done;
        }

        /// <summary>Grafik serisi: Seasons[i] = (i + 1). sezonun kendi puanı, Totals[i] = o sezonun sonundaki birikimli toplam (iki liste aynı boyda); Live = son nokta süren sezonun canlı puanıyla (henüz kesinleşmedi).</summary>
        public sealed class Series { public int Seat, ClubId; public string Manager, Club; public List<int> Seasons = new List<int>(), Totals = new List<int>(); public bool Live; public int Last => Totals.Count == 0 ? 0 : Totals[Totals.Count - 1]; }

        /// <summary>Her insan menajerin sezon sezon birikimli başarı puanı (son toplamı büyük olan önce): biten sezonlar kulüpten (Club.SuccessSeasons), süren sezon canlı hesapla eklenir.</summary>
        public static List<Series> History(World w)
        {
            int season = Math.Max(1, w.Calendar.Season); var list = new List<Series>();
            foreach (var r in Compute(w))
            {
                var club = w.GetClub(r.ClubId); if (club == null) continue;
                var s = new Series { Seat = r.Seat, ClubId = r.ClubId, Manager = r.Manager, Club = r.Club }; int sum = 0;
                foreach (int p in club.SuccessSeasons) { sum += p; s.Seasons.Add(p); s.Totals.Add(sum); }
                if (club.SuccessSeasons.Count < season) { while (s.Totals.Count < season - 1) { s.Seasons.Add(0); s.Totals.Add(sum); } s.Seasons.Add(r.Total); s.Totals.Add(sum + r.Total); s.Live = true; }
                list.Add(s);
            }
            return list.OrderByDescending(s => s.Last).ThenBy(s => s.Seat).ToList();
        }

        /// <summary>Sıralama: toplam puana göre (eşitlikte ligde üstte olan, sonra koltuk). Bütün insan kulüpleri girer (menajeri o an bağlı olmasa da).</summary>
        public static List<Row> Compute(World w)
        {
            var c = GameConfig.Current;
            // Premier League tablosu — ekrandaki tabloyla aynı sıralama (puan, averaj, atılan gol, ad): menajer orada kaçıncıysa burada da odur
            var st = w.SuperLigClubs.Where(x => x != null).ToDictionary(x => x.Id, x => new St { ClubId = x.Id, Name = x.Name });
            foreach (var m in w.Fixture.Matches)
            {
                if (!m.Played || !st.TryGetValue(m.HomeClubId, out var h) || !st.TryGetValue(m.AwayClubId, out var a)) continue;
                h.P++; a.P++; h.GF += m.HomeGoals; h.GA += m.AwayGoals; a.GF += m.AwayGoals; a.GA += m.HomeGoals;
                if (m.HomeGoals > m.AwayGoals) h.Pts += 3; else if (m.HomeGoals < m.AwayGoals) a.Pts += 3; else { h.Pts++; a.Pts++; }
            }
            var order = st.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF).ThenBy(r => r.Name).ToList();
            for (int i = 0; i < order.Count; i++) order[i].Rank = i + 1;

            var rows = new List<Row>();
            foreach (var club in w.Clubs.Where(x => x.IsHuman).OrderBy(x => x.Seat))
            {
                var r = new Row { Seat = club.Seat, ClubId = club.Id, Manager = club.ManagerName ?? "", Club = club.Name };
                if (st.TryGetValue(club.Id, out var s))
                {
                    r.LeaguePos = s.Rank; r.LeaguePlayed = s.P; r.LeaguePts = s.Pts;
                    if (s.P > 0) { r.League = LeaguePoints(s.Rank, order.Count, c); r.Relegation = s.Rank > order.Count - c.SuccessRelegationSpots; }
                }
                r.Euro = w.EuroCompetitions.FirstOrDefault(e => e.Has(club.Id));
                r.EuroFinish = EuroFinishOf(r.Euro, club.Id);
                r.Europe = r.Euro == null ? 0 : PointsOf(r.Euro.Kind == CompetitionKind.ChampionsLeague ? c.SuccessChampionsLeague : c.SuccessEuropaLeague, r.EuroFinish);
                r.CupFinish = CupFinishOf(w.FaCup, club.Id);
                r.LeagueCupFinish = LeagueCupFinishOf(w.LeagueCup, club.Id);
                r.ShieldWon = w.CommunityShield != null && w.CommunityShield.WinnerId == club.Id;
                r.Cup = PointsOf(c.SuccessFaCup, r.CupFinish) + PointsOf(c.SuccessLeagueCup, r.LeagueCupFinish) + (r.ShieldWon ? c.SuccessCommunityShield : 0);
                rows.Add(r);
            }
            // Menajerler arası fark: ligde (Premier League) kendisinden az puanı olan her menajerle arasındaki lig puanı farkı
            foreach (var r in rows)
            {
                if (r.LeaguePos <= 0) continue;
                int gap = 0;
                foreach (var o in rows) if (o != r && o.LeaguePos > 0 && o.LeaguePts < r.LeaguePts) gap += r.LeaguePts - o.LeaguePts;
                r.Gap = gap * c.SuccessGapPerPoint;
            }
            rows = rows.OrderByDescending(r => r.Total).ThenBy(r => r.LeaguePos <= 0 ? int.MaxValue : r.LeaguePos).ThenBy(r => r.Seat).ToList();
            for (int i = 0; i < rows.Count; i++) rows[i].Rank = i + 1;
            return rows;
        }
    }
}
