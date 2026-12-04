using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// YAPAY ZEKÂ KADROLARI — maç oynayan yapay zekâ kulüplerinin (lig, Championship, Avrupa kupaları) kadroları (bkz. tasarım "Kuruluş draft'ı › Kapanış" ve "Yapay zekâ kadroları"):
    /// 1) İKAME: insanların bu kulüplerin A takımından aldığı her oyuncunun yerine (alt takımdan alınanın yerine konmaz — DraftTransfer.FromYouth), aynı mevkiden ve nitelik profili ona EN BENZER oyuncu konur
    ///    (42 niteliğin FM ölçeğinde ağırlıklı RMS uzaklığı — mevkinin OVR ağırlığındaki nitelikler daha ağır; OVR ve yaş farkı ek ceza; OVR ±3, yaş ±6 tercih).
    /// 2) TAKVİYE (taban): A takımı tabanın (GameConfig.AiSquadMin 25; draft kapanışında WorldSettings.TargetSquadSize) ya da kaleci sayısı AiSquadMinGk'nin (3) altında kalan kulübe, eksik mevki
    ///    şablonuna göre (3 GK · 4 CB · 2 RB · 2 LB · 2 CDM · 3 CM · 2 CAM · 4 kanat · 3 forvet) kulübün YEDEK seviyesine uygun (kadroda 12.–22. sıradaki oyuncuların ortalama OVR'ı ±3) oyuncu alınır.
    /// HAVUZ (karar: maç oynayan kulüp oyuncu havuzu değildir): oyuncular yalnız HİÇBİR YARIŞMADA OYNAMAYAN kulüplerden alınır (donor: insan, lig, Championship, Avrupa kupası ve FA Cup kulübü değil),
    /// kadrosu GameConfig.AiSquadDonorKeep'ten (16) kalabalık olanlardan. Serbest oyuncular havuza girmez (insanlara kalır). Para akışı yoktur.
    /// Draft kapanışında Run (ikame + takviye, bütün maç oynayan yapay zekâ kulüpleri); sezon içinde GameSession.AiSquadsDaily her gün aynı iki adımı işler (sezon içi satışın ikamesi, tabanın altına düşen kadro).
    /// İnsan kulüpleri doldurulmaz (kadrolarını kendileri kurar). Seed ile deterministik.
    /// </summary>
    public static class SquadFiller
    {
        public sealed class Summary
        {
            public int Replacements, Reinforcements, ReplacementsMissing, ReinforcementsMissing;
            /// <summary>Kalecisiz kalan arka plan ligi kulüplerine gelen kaleci sayısı (KeeperFloor).</summary>
            public int Keepers;
            /// <summary>Koltuk → (giden, gelen) çiftleri — inbox haberi için.</summary>
            public Dictionary<int, List<(Player gone, Player rep, Club club)>> BySeat = new Dictionary<int, List<(Player, Player, Club)>>();
        }

        /// <summary>Kadro şablonu (25): mevki sınıfı → hedef sayı. Kanat = RM/LM/RW/LW; forvet = ST (veride CF ana mevki olarak yok, alternatif olarak sayılır).</summary>
        private static readonly (string slot, Position[] positions, int target)[] Template =
        {
            ("GK", new[] { Position.GK }, 3),
            ("CB", new[] { Position.CB }, 4),
            ("RB", new[] { Position.RB }, 2),
            ("LB", new[] { Position.LB }, 2),
            ("CDM", new[] { Position.CDM }, 2),
            ("CM", new[] { Position.CM }, 3),
            ("CAM", new[] { Position.CAM }, 2),
            ("W", new[] { Position.RM, Position.LM, Position.RW, Position.LW }, 4),
            ("F", new[] { Position.ST, Position.CF }, 3),   // sıralama: ST önce (CF yalnızca alternatif)
        };

        /// <summary>Kadro şablonunun mevki sınıfları (yapay zekâ kulüplerinin pazarı — Sim.AiClubs — ihtiyacı bu sınıflarla ölçer).</summary>
        internal static (string slot, Position[] positions, int target)[] Slots => Template;

        /// <summary>DRAFT KAPANIŞI: ikame + takviye. fillClubIds: doldurulan kulüpler (maç oynayan yapay zekâ kulüpleri — lig, Championship, Avrupa kupalarının gerçek alanları);
        /// protectedClubIds: oyuncu alınmayan kulüpler (EuroDraw.Entrants — yarışmalarda oynayacak bütün kulüpler).</summary>
        public static Summary Run(World world, DraftState d, HashSet<int> protectedClubIds, HashSet<int> fillClubIds)
        {
            var sum = new Summary();
            var rng = new Random(unchecked(world.Settings.Seed * 13 + 77));
            var taken = new HashSet<int>(d.Transfers.Select(t => t.PlayerId));
            var cfg = GameConfig.Current;
            Func<Club, bool> donor = c => Donor(c, protectedClubIds);
            bool Fill(Club c) => c != null && !c.IsHuman && fillClubIds.Contains(c.Id);

            // ---- 1) İkameler ----
            GameLog.Sub("İkameler (maç oynayan yapay zekâ kulübünden alınan oyuncunun yerine en benzer profil; yarışmasız kulüplerden)");
            foreach (var t in d.Transfers)
            {
                var from = t.FromClubId.HasValue ? world.GetClub(t.FromClubId.Value) : null;
                if (!Fill(from)) continue;
                if (t.FromYouth) continue;   // alt takımdan (U21 kadrosundan) alınan oyuncunun yerine ikame aranmaz: ikame A takımı içindir
                var gone = world.GetPlayer(t.PlayerId);
                var rep = FindSimilar(world, gone, taken, rng, donor, out double dist);
                if (rep == null) { t.ReplacementId = NoReplacement; sum.ReplacementsMissing++; GameLog.Line($"{from.Name}: {gone.Name} ({gone.Position} {gone.Ovr}, {gone.Age}) için ikame bulunamadı"); continue; }
                var repFrom = world.GetClub(rep.ClubId.Value);
                Move(world, rep, from, number: false); taken.Add(rep.Id); t.ReplacementId = rep.Id; sum.Replacements++;
                if (!sum.BySeat.TryGetValue(t.Seat, out var list)) sum.BySeat[t.Seat] = list = new List<(Player, Player, Club)>();
                list.Add((gone, rep, from));
                GameLog.Line($"{from.Name}: {gone.Name} ({gone.Position} {gone.Ovr}, {gone.Age}) → yerine {rep.Name} ({rep.Position} {rep.Ovr}, {rep.Age}, {repFrom.Name}); benzerlik uzaklığı {dist:0.00}");
            }

            // ---- 2) Takviye ----
            int target = world.Settings.TargetSquadSize;
            GameLog.Sub($"Takviye (maç oynayan yapay zekâ kulüpleri {target}'e ve {cfg.AiSquadMinGk} kaleciye tamamlanır; yedek seviyesinde, eksik mevkilere)");
            foreach (var club in world.Clubs.Where(Fill).OrderBy(c => c.InSuperLig ? 0 : 1).ThenBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Id))
            {
                int before = club.PlayerIds.Count;
                var added = FillToFloor(world, club, target, cfg.AiSquadMinGk, taken, rng, donor, number: false, out string missing);
                sum.Reinforcements += added.Count;
                if (missing != null) { sum.ReinforcementsMissing++; GameLog.Line($"{club.Name}: {missing}"); }
                if (added.Count > 0) GameLog.Line($"{club.Name}: {before} → {club.PlayerIds.Count}; " + string.Join(", ", added.Select(p => $"{p.Name} ({p.Position} {p.Ovr}, {p.Age})")));
            }
            // ---- 3) Kaleci tabanı (arka plan ligleri) ----
            var kfMissing = new List<string>();
            var keepers = KeeperFloor(world, taken, rng, donor, number: false, kfMissing);
            if (keepers.Count + kfMissing.Count > 0) GameLog.Sub("Kaleci tabanı (arka plan liglerinde kalecisiz kalan kulüpler)");
            foreach (var (kc, kp) in keepers) GameLog.Line($"{kc.Name}: {kp.Name} ({kp.Position} {kp.Ovr}, {kp.Age})");
            foreach (var l in kfMissing) GameLog.Line(l);
            sum.Keepers = keepers.Count;
            GameLog.Line($"Toplam: ikame {sum.Replacements} (bulunamayan {sum.ReplacementsMissing}), takviye {sum.Reinforcements} (bulunamayan {sum.ReinforcementsMissing}), kaleci tabanı {sum.Keepers}");
            return sum;
        }

        /// <summary>KALECİ TABANI (karar: kalecisiz takım olmaz): arka plan liglerinin kulüplerinden A takımında ve U21'inde toplam GameConfig.LeagueClubMinKeepers'tan az kalecisi olana yedek seviyesinde
        /// kaleci gelir (FillToFloor; oyuncu veren kulüplerden, kaleci korumasıyla — Pool). İnsanların tek kalecisini aldığı kulüp içindir. Draft kapanışında (Run) ve sezon içinde her gün
        /// (GameSession.AiSquadsDaily). Ligler anahtar, kulüpler numara sırasıyla. Dönüş: gelen kaleciler; missingLog: aday bulunamayan kulüpler.</summary>
        public static List<(Club club, Player keeper)> KeeperFloor(World world, HashSet<int> taken, Random rng, Func<Club, bool> donor, bool number, List<string> missingLog = null)
        {
            var res = new List<(Club, Player)>(); int min = GameConfig.Current.LeagueClubMinKeepers; if (min <= 0) return res;
            foreach (var lg in world.Leagues)
                foreach (int id in lg.ClubIds)
                {
                    var club = world.GetClub(id); if (club == null || club.IsHuman) continue;
                    int have = LeagueBuilder.Keepers(world, club); if (have >= min) continue;
                    int inFirst = world.PlayersOf(club).Count(p => p.IsGoalkeeper);
                    var added = FillToFloor(world, club, 0, inFirst + (min - have), taken, rng, donor, number, out string missing);
                    foreach (var p in added) res.Add((club, p));
                    if (missing != null) missingLog?.Add($"{club.Name}: {missing}");
                }
            return res;
        }

        /// <summary>İkame arandı, bulunamadı (DraftTransfer.ReplacementId / TransferDeal.ReplacementId): yeniden aranmaz.</summary>
        public const int NoReplacement = -1;

        /// <summary>Oyuncu veren kulüp mü: korunanlardan (maç oynayan kulüpler) değil, insan değil ve kadrosu GameConfig.AiSquadDonorKeep'ten kalabalık.</summary>
        public static bool Donor(Club c, HashSet<int> protectedClubIds)
            => c != null && !c.IsHuman && (protectedClubIds == null || !protectedClubIds.Contains(c.Id)) && c.PlayerIds.Count > GameConfig.Current.AiSquadDonorKeep;

        /// <summary>Oyuncuyu yeni kulübüne taşır (ikame / takviye): eski kulübünün kadro kağıtlarından düşer, liste ve öneri işaretleri sıfırlanır, katılım günü bugün. number: forma numarası verilir
        /// (yalnız numaralı kulüpte — lig; draft kapanışında numaralar sonradan topluca dağıtılır).</summary>
        public static void Move(World world, Player p, Club to, bool number)
        {
            var old = p.ClubId.HasValue ? world.GetClub(p.ClubId.Value) : null;
            if (old != null) foreach (var t in old.Tactics) if (t?.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }
            world.MovePlayer(p, to); p.JoinedOn = world.Calendar.Today;
            p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
            if (number && to.InSuperLig) Sim.SquadNumbers.AssignOne(world, to, p);
        }

        /// <summary>Kulübü TABANA tamamlar: A takımı floor'un ya da kaleci sayısı minGk'nin altındayken en çok eksik mevki sınıfına (kaleci eksiği kalan yerlere sığmıyorsa önce kaleciye) yedek seviyesinde
        /// oyuncu alır. Dönüş: alınanlar; missing: aday bulunamadıysa açıklaması (yoksa null).</summary>
        public static List<Player> FillToFloor(World world, Club club, int floor, int minGk, HashSet<int> taken, Random rng, Func<Club, bool> donor, bool number, out string missing)
        {
            var added = new List<Player>(); missing = null;
            for (int guard = 0; guard < 60; guard++)
            {
                var squad = world.PlayersOf(club).ToList();
                int needGk = Math.Max(0, minGk - squad.Count(p => p.IsGoalkeeper));
                if (squad.Count >= floor && needGk == 0) break;
                double level = DepthLevel(squad);
                var slot = needGk > 0 && squad.Count + needGk >= floor ? Template[0] : MostNeededSlot(squad);
                var pick = FindReinforcement(world, ByNeed(squad, slot.positions), level, taken, rng, donor);
                if (pick == null) { missing = $"{slot.slot} için takviye bulunamadı (seviye {level:0})"; break; }
                Move(world, pick, club, number); taken.Add(pick.Id); added.Add(pick);
            }
            return added;
        }

        /// <summary>Oyuncu veren kulüplerin (serbest hariç) alınmamış oyuncuları. KALECİ KORUMASI (karar): A takımında GameConfig.AiSquadDonorKeepGk'den çok kalecisi olmayan kulübün A takımı kalecisi
        /// havuza girmez — veren kulüp kalecisiz kalmaz (kulüpler arka plan liglerinde maç oynar). Sayım çağrı anındaki kadrodan: alınan kaleci hemen taşındığı için sonraki aramada düşmüştür.</summary>
        private static IEnumerable<Player> Pool(World world, HashSet<int> taken, Func<Club, bool> donor)
        {
            int keepGk = GameConfig.Current.AiSquadDonorKeepGk;
            var firstTeam = new Dictionary<int, (HashSet<int> ids, int keepers)>();
            bool KeeperFree(Player p, Club c)
            {
                if (keepGk <= 0 || !p.IsGoalkeeper) return true;
                if (!firstTeam.TryGetValue(c.Id, out var ft)) { var ids = new HashSet<int>(c.PlayerIds); int n = 0; foreach (var q in world.PlayersOf(c)) if (q.IsGoalkeeper) n++; firstTeam[c.Id] = ft = (ids, n); }
                return !ft.ids.Contains(p.Id) || ft.keepers > keepGk;   // alt takımın kalecisi serbesttir
            }
            foreach (var p in world.Players)
            {
                if (!p.ClubId.HasValue || taken.Contains(p.Id)) continue;
                var c = world.GetClub(p.ClubId.Value);
                if (c.PoolOnly) continue;   // havuz kulübü oyuncu vermez: oyuncuları yalnız pazarda işlem görür (tasarım §2.1)
                if (donor(c) && KeeperFree(p, c)) yield return p;
            }
        }

        /// <summary>Giden oyuncuya en benzer aday. ÖNCE MEVKİ (karar): ana mevkisi ya da alternatif mevkisi gidenin mevkisi olan adaylar — OVR ±3 ve yaş ±6 içinde, yoksa ±6 / ±10, yoksa sınırsız
        /// (önce ana mevki, sonra alternatif); o mevkide hiç aday yoksa aynı sınıftan (savunma / orta saha / hücum) aynı gevşetmeyle. Havuz daraldığında (yalnız yarışmasız kulüpler) orta sahanın
        /// yerine kanat oyuncusu gelmez. Aday içinde seçim: profil uzaklığı + 0,6 × OVR farkı + 0,15 × yaş farkı.</summary>
        public static Player FindSimilar(World world, Player gone, HashSet<int> taken, Random rng, Func<Club, bool> donor, out double bestDist)
        {
            bestDist = double.MaxValue;
            var pool = Pool(world, taken, donor).Where(p => p.IsGoalkeeper == gone.IsGoalkeeper).ToList();
            var tols = new[] { (3, 6), (6, 10), (99, 99) };
            var byPos = new Func<Player, bool>[] { p => p.Position == gone.Position, p => p.AltPositions.Contains(gone.Position) };
            var byGroup = new Func<Player, bool>[] { p => p.Position.Group() == gone.Position.Group() };
            foreach (var tiers in new[] { byPos, byGroup })
                foreach (var (ovrTol, ageTol) in tols)
                {
                    var cands = pool.Where(p => Math.Abs(p.Ovr - gone.Ovr) <= ovrTol && Math.Abs(p.Age - gone.Age) <= ageTol).ToList();
                    foreach (var tier in tiers)
                    {
                        Player best = null; double bestScore = double.MaxValue;
                        foreach (var p in cands.Where(tier))
                        {
                            double dist = Distance(gone, p, gone.Position);
                            double score = dist + 0.6 * Math.Abs(p.Ovr - gone.Ovr) + 0.15 * Math.Abs(p.Age - gone.Age) + rng.NextDouble() * 0.01;
                            if (score < bestScore) { bestScore = score; best = p; bestDist = dist; }
                        }
                        if (best != null) return best;
                    }
                }
            return null;
        }

        /// <summary>
        /// Nitelik profili uzaklığı (FM ölçeği 1–20, ağırlıklı RMS): mevkinin OVR ağırlığındaki nitelikler daha ağır (w = 1 + ağırlık/2 → ağırlık 20 olan nitelik 11 kat),
        /// diğer görünür nitelikler 1 ağırlıkla (kalecide kaleci + mental + fizik; saha oyuncusunda kaleci nitelikleri dışında hepsi). 0 = aynı profil; 1 ≈ her nitelikte ~1 puan fark.
        /// </summary>
        public static double Distance(Player a, Player b, Position pos)
        {
            double s = 0, wsum = 0;
            foreach (var at in RelevantAttrs(pos.IsGoalkeeper()))
            {
                double w = 1 + RatingCalculator.WeightOf(pos, at) / 2.0;
                double dv = a.Attributes.Fm(at) - b.Attributes.Fm(at);
                s += w * dv * dv; wsum += w;
            }
            return wsum > 0 ? Math.Sqrt(s / wsum) : 0;
        }

        private static IEnumerable<Attr> RelevantAttrs(bool gk)
        {
            foreach (var (name, attrs) in AttrInfo.Groups)
            {
                if (gk && name == "Technical") continue;
                if (!gk && name == "Goalkeeping") continue;
                foreach (var a in attrs) yield return a;
            }
        }

        /// <summary>Yedek seviyesi: OVR'a göre sıralı kadroda 12.–22. oyuncuların ortalaması (kadro küçükse eldekilerin ortalaması − 2).</summary>
        public static double DepthLevel(List<Player> squad)
        {
            if (squad.Count == 0) return 65;
            var sorted = squad.OrderByDescending(p => p.Ovr).ToList();
            var depth = sorted.Skip(11).Take(11).ToList();
            return depth.Count >= 3 ? depth.Average(p => p.Ovr) : sorted.Average(p => p.Ovr) - 2;
        }

        private static (string slot, Position[] positions, int target) MostNeededSlot(List<Player> squad)
        {
            var best = Template[0]; int bestDeficit = int.MinValue;
            foreach (var t in Template)
            {
                int have = squad.Count(p => t.positions.Contains(p.Position));
                int deficit = t.target - have;
                if (deficit > bestDeficit) { bestDeficit = deficit; best = t; }
            }
            return best;
        }

        /// <summary>Sınıftaki mevkiler, en az kapsanandan (ana mevki 2, alternatif 1 puan) başlayarak; eşitlikte şablon sırası.</summary>
        private static Position[] ByNeed(List<Player> squad, Position[] positions)
            => positions.Select((pos, i) => (pos, i, n: squad.Count(p => p.Position == pos) * 2 + squad.Count(p => p.Position != pos && p.AltPositions.Contains(pos))))
                        .OrderBy(x => x.n).ThenBy(x => x.i).Select(x => x.pos).ToArray();

        /// <summary>Takviye adayı: sınıfın mevkileri ihtiyaç sırasıyla denenir — ana mevkisi o olan (yoksa alternatif mevkisi), OVR yedek seviyesine en yakın (önce ±3, sonra ±6, sonra herkes), 20–32 yaş tercih.</summary>
        private static Player FindReinforcement(World world, Position[] positions, double level, HashSet<int> taken, Random rng, Func<Club, bool> donor)
        {
            foreach (var pos in positions)
            {
                var pool = Pool(world, taken, donor).Where(p => p.Position == pos || p.AltPositions.Contains(pos)).ToList();
                foreach (int tol in new[] { 3, 6, 99 })
                {
                    Player best = null; double bestScore = double.MaxValue;
                    foreach (var p in pool.Where(p => Math.Abs(p.Ovr - level) <= tol))
                    {
                        double score = Math.Abs(p.Ovr - level) + (p.Position == pos ? 0 : 1.5) + 0.2 * Math.Max(0, Math.Abs(p.Age - 26) - 6) + rng.NextDouble() * 0.5;
                        if (score < bestScore) { bestScore = score; best = p; }
                    }
                    if (best != null) return best;
                }
            }
            return null;
        }
    }
}
