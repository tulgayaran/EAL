using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>Teknik ekip rolü: genel koç (takım antrenmanı, taktik, bireysel), kaleci koçu (kaleciler), kondisyon koçu (Physical alanı, toparlanma, sakatlık riski), scout (bilgi doğruluğu, görev sayısı),
    /// fizyoterapist (sakatlık süresi). Fizyo da "koç" sayılır (koç sınırına girer).</summary>
    public enum StaffRole { Coach = 0, GkCoach = 1, FitnessCoach = 2, Scout = 3, Physio = 4 }


    /// <summary>Personel nitelikleri (FM27'nin nitelikleri, 1–20; Staff.Attr dizisinin sırası). Herkeste 16'sı da doludur (veriden). Possession FM27'nin koçluk alanıdır (Possession antrenmanı);
    /// Discipline FM27'nin Authority'si, ManManagement People Management'ıdır.</summary>
    public enum StaffAttr
    {
        Attacking = 0, Defending = 1, Fitness = 2, Goalkeeping = 3, Possession = 4, Tactical = 5, Technical = 6, Youngsters = 7,
        ManManagement = 8, Motivating = 9, Discipline = 10, Determination = 11, JudgingAbility = 12, JudgingPotential = 13, Adaptability = 14, Physiotherapy = 15,
    }

    /// <summary>
    /// Teknik ekip üyesi ya da scout — FM27'nin gerçek personeli (FM27_Personel.dat; Tasarım "Teknik ekip ve scout kadrosu"). Kalite (Quality, 10–200) rolün işine göre hesaplanır
    /// (<see cref="QualityOf"/>): genel koçta beş koçluk alanının en iyi ikisinin ortalaması × 10, kaleci koçunda Goalkeeping × 10, kondisyon koçunda Fitness × 10, fizyoda Physiotherapy × 10,
    /// scoutta iki Judging'in ortalaması × 10 — ekranda yıldız (Quality / 40, yarım yıldız adımı), draft listeleri bu değere göre dilimlenir. Maaş FM27'deki maaşıdır (yıllık €); sözleşme
    /// sezon yılıyla (ContractUntil, Haziran). Kulübü ClubId (null = havuzda); ClubName verideki kulübünün adıdır (listelerde yazar). Dünya kurulurken herkes kulübüne bağlanır
    /// (Sim.StaffPool.Attach); draft'ın son adımında her insan menajer kendi listesinden en çok StaffCoachMax koç (dört tür karışık) ve StaffScoutMax scout seçer — yıllık maaşlar toplamı
    /// personel bütçesine (Club.StaffBudget) sığar ve her ay sonu Staff Wages gideri olarak kasadan ödenir (Sim.Finance). Etkiler Sim.StaffEffects'tedir (her kulüpte aynı formül).
    /// </summary>
    public sealed class Staff
    {
        public const int AttrCount = 16;
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Nation { get; set; } = "";
        public int Age { get; set; }
        public StaffRole Role { get; set; }
        public int Quality { get; set; }
        public int[] Attr { get; set; } = new int[AttrCount];
        /// <summary>Yıllık maaş (€) — küsuratsız: dünya kurulurken adıma YUKARI yuvarlanır (<see cref="RoundWage"/>).</summary>
        public long Wage { get; set; }
        /// <summary>Personel maaşının yuvarlanması (karar): GameConfig.StaffWageHighFrom'un altında StaffWageStep'in (€1K), üstünde StaffWageStepHigh'ın (€0,1M) katına YUKARI. 0 ve altı 0.</summary>
        public static long RoundWage(long v)
        {
            if (v <= 0) return 0;
            var c = GameConfig.Current; long step = Math.Max(1, v >= c.StaffWageHighFrom ? c.StaffWageStepHigh : c.StaffWageStep);
            return (v + step - 1) / step * step;
        }
        public int? ClubId { get; set; }
        /// <summary>Verideki (FM27) kulübünün adı: listelerde ve Staff sayfasında yazar; kişi kulüp değiştirince değişmez. Boş = bilinmiyor.</summary>
        public string ClubName { get; set; } = "";
        /// <summary>Verideki kulübünün ülkesi ve lig anahtarı — yalnız dünya kurulurken kulübe bağlamak için (Sim.StaffPool.Attach); kayda yazılmaz.</summary>
        public string SourceCountry = "", SourceLeagueKey = "";
        /// <summary>Sözleşme bitişi (sezon yılı, Haziran); 0 = sözleşme yok (serbest).</summary>
        public int ContractUntil { get; set; }

        public int this[StaffAttr a] => Attr[(int)a];
        public bool IsCoach => Role != StaffRole.Scout;
        /// <summary>Yıldız (0,5–5, yarım adım): kalite / 40.</summary>
        public double Stars => Math.Max(0.5, Math.Min(5, Math.Round(Quality / 40.0 * 2) / 2));

        public static string RoleLabel(StaffRole r) => r switch { StaffRole.Coach => "Coach", StaffRole.GkCoach => "Goalkeeping Coach", StaffRole.FitnessCoach => "Fitness Coach", StaffRole.Physio => "Physiotherapist", _ => "Scout" };
        public static string RoleShort(StaffRole r) => r switch { StaffRole.Coach => "COACH", StaffRole.GkCoach => "GK COACH", StaffRole.FitnessCoach => "FITNESS", StaffRole.Physio => "PHYSIO", _ => "SCOUT" };
        /// <summary>Koç rolleri (koç sınırına girenler): genel, kaleci, kondisyon, fizyo.</summary>
        public static readonly StaffRole[] CoachRoles = { StaffRole.Coach, StaffRole.GkCoach, StaffRole.FitnessCoach, StaffRole.Physio };
        public static readonly StaffRole[] AllRoles = { StaffRole.Coach, StaffRole.GkCoach, StaffRole.FitnessCoach, StaffRole.Physio, StaffRole.Scout };
        public static string AttrLabel(StaffAttr a) => a switch
        {
            StaffAttr.Attacking => "Attacking", StaffAttr.Defending => "Defending", StaffAttr.Fitness => "Fitness", StaffAttr.Goalkeeping => "Goalkeeping", StaffAttr.Possession => "Possession",
            StaffAttr.Tactical => "Tactical", StaffAttr.Technical => "Technical", StaffAttr.Youngsters => "Working with Youngsters", StaffAttr.ManManagement => "Man Management",
            StaffAttr.Motivating => "Motivating", StaffAttr.Discipline => "Discipline", StaffAttr.Determination => "Determination", StaffAttr.JudgingAbility => "Judging Player Ability",
            StaffAttr.JudgingPotential => "Judging Player Potential", StaffAttr.Physiotherapy => "Physiotherapy", _ => "Adaptability",
        };
        /// <summary>Rolün ekranda gösterilen nitelikleri (sırayla): koçlar (fizyo dâhil) 12 koçluk niteliği + Physiotherapy, scoutlar 3 scout niteliği + Determination.</summary>
        public static StaffAttr[] ShownAttrs(StaffRole r) => r == StaffRole.Scout
            ? new[] { StaffAttr.JudgingAbility, StaffAttr.JudgingPotential, StaffAttr.Adaptability, StaffAttr.Determination }
            : new[] { StaffAttr.Attacking, StaffAttr.Defending, StaffAttr.Possession, StaffAttr.Tactical, StaffAttr.Technical, StaffAttr.Fitness, StaffAttr.Goalkeeping, StaffAttr.Physiotherapy, StaffAttr.Youngsters, StaffAttr.ManManagement, StaffAttr.Motivating, StaffAttr.Discipline, StaffAttr.Determination };
        /// <summary>Genel koçun beş koçluk alanı (kalite en iyi ikisinin ortalamasıdır).</summary>
        public static readonly StaffAttr[] CoachAreas = { StaffAttr.Attacking, StaffAttr.Defending, StaffAttr.Possession, StaffAttr.Tactical, StaffAttr.Technical };
        /// <summary>Kalitede sayılan alan sayısı (genel koç): beş alanın en iyi kaçı.</summary>
        public const int CoachBestAreas = 2;
        /// <summary>Rolün ana nitelikleri (kalite bunlardan çıkar; ekranda vurgulu): genel koçta beş koçluk alanı, uzman rollerde tek nitelik, scoutta iki Judging.</summary>
        public static StaffAttr[] KeyAttrs(StaffRole r) => r switch
        {
            StaffRole.Coach => CoachAreas,
            StaffRole.GkCoach => new[] { StaffAttr.Goalkeeping },
            StaffRole.FitnessCoach => new[] { StaffAttr.Fitness },
            StaffRole.Physio => new[] { StaffAttr.Physiotherapy },
            _ => new[] { StaffAttr.JudgingAbility, StaffAttr.JudgingPotential },
        };

        /// <summary>KALİTE (karar; tasarım §7.0): rolün işine göre — genel koçta beş koçluk alanının en iyi <see cref="CoachBestAreas"/> tanesinin ortalaması × 10 (gerçek koçlar uzmandır: beş alanın
        /// ortalaması en iyi koçu da 4★'ın altında bırakır); öteki rollerde ana niteliklerin ortalaması × 10. Sonuç 10–200.</summary>
        public static int QualityOf(StaffRole role, int[] attr)
        {
            if (attr == null) return 10;
            double avg;
            if (role == StaffRole.Coach) avg = CoachAreas.Select(a => attr[(int)a]).OrderByDescending(v => v).Take(CoachBestAreas).Average();
            else avg = KeyAttrs(role).Average(a => (double)attr[(int)a]);
            return Math.Max(10, Math.Min(200, (int)Math.Round(avg * 10, MidpointRounding.AwayFromZero)));
        }
    }
}
