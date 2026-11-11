using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>Teknik ekip rolü: genel koç (takım antrenmanı, taktik, bireysel), kaleci koçu (kaleciler), kondisyon koçu (Physical alanı, toparlanma, sakatlık riski), scout (bilgi doğruluğu, görev sayısı),
    /// fizyoterapist (sakatlık süresi). Fizyo da "koç" sayılır (koç sınırına girer).</summary>
    public enum StaffRole { Coach = 0, GkCoach = 1, FitnessCoach = 2, Scout = 3, Physio = 4 }


    /// <summary>Personel nitelikleri (FM gibi 1–20; Staff.Attr dizisinin sırası). Koçlarda ilk 12 + Physiotherapy, scoutlarda Judging / Adaptability + Determination doludur, ötekiler 0.</summary>
    public enum StaffAttr
    {
        Attacking = 0, Defending = 1, Fitness = 2, Goalkeeping = 3, Mental = 4, Tactical = 5, Technical = 6, Youngsters = 7,
        ManManagement = 8, Motivating = 9, Discipline = 10, Determination = 11, JudgingAbility = 12, JudgingPotential = 13, Adaptability = 14, Physiotherapy = 15,
    }

    /// <summary>
    /// Teknik ekip üyesi ya da scout (Data/Staff.csv havuzu; Tasarım "Teknik ekip ve scout kadrosu"). Kalite (Quality, 1–200; FM'in CA'sı gibi) rolün ana niteliklerinin ortalaması × 10'dur —
    /// ekranda yıldız (Quality / 40, yarım yıldız adımı), draft listeleri bu değere göre dilimlenir. Maaş yıllık (€); sözleşme sezon yılıyla (ContractUntil, Haziran). Kulübü ClubId
    /// (null = serbest). Draft başında her insan menajer kendi listesinden en çok StaffCoachMax koç (üç tür karışık) ve StaffScoutMax scout seçer; yıllık maaşlar seçildikçe transfer
    /// bütçesinden (sınır) düşer, sonra her ay sonu Staff Wages gideri olarak kasadan ödenir (Sim.Finance). Etkiler Sim.StaffEffects'tedir.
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
        /// <summary>Yıllık maaş (€).</summary>
        public long Wage { get; set; }
        public int? ClubId { get; set; }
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
            StaffAttr.Attacking => "Attacking", StaffAttr.Defending => "Defending", StaffAttr.Fitness => "Fitness", StaffAttr.Goalkeeping => "Goalkeeping", StaffAttr.Mental => "Mental",
            StaffAttr.Tactical => "Tactical", StaffAttr.Technical => "Technical", StaffAttr.Youngsters => "Working with Youngsters", StaffAttr.ManManagement => "Man Management",
            StaffAttr.Motivating => "Motivating", StaffAttr.Discipline => "Discipline", StaffAttr.Determination => "Determination", StaffAttr.JudgingAbility => "Judging Player Ability",
            StaffAttr.JudgingPotential => "Judging Player Potential", StaffAttr.Physiotherapy => "Physiotherapy", _ => "Adaptability",
        };
        /// <summary>Rolün ekranda gösterilen nitelikleri (sırayla): koçlar (fizyo dâhil) 12 koçluk niteliği + Physiotherapy, scoutlar 3 scout niteliği + Determination.</summary>
        public static StaffAttr[] ShownAttrs(StaffRole r) => r == StaffRole.Scout
            ? new[] { StaffAttr.JudgingAbility, StaffAttr.JudgingPotential, StaffAttr.Adaptability, StaffAttr.Determination }
            : new[] { StaffAttr.Attacking, StaffAttr.Defending, StaffAttr.Fitness, StaffAttr.Goalkeeping, StaffAttr.Physiotherapy, StaffAttr.Mental, StaffAttr.Tactical, StaffAttr.Technical, StaffAttr.Youngsters, StaffAttr.ManManagement, StaffAttr.Motivating, StaffAttr.Discipline, StaffAttr.Determination };
        /// <summary>Rolün ana nitelikleri (kalite bunların ortalamasıdır; ekranda vurgulu).</summary>
        public static StaffAttr[] KeyAttrs(StaffRole r) => r switch
        {
            StaffRole.Coach => new[] { StaffAttr.Attacking, StaffAttr.Defending, StaffAttr.Tactical, StaffAttr.Technical, StaffAttr.Mental },
            StaffRole.GkCoach => new[] { StaffAttr.Goalkeeping, StaffAttr.Technical, StaffAttr.Mental },
            StaffRole.FitnessCoach => new[] { StaffAttr.Fitness, StaffAttr.Mental, StaffAttr.Tactical },
            StaffRole.Physio => new[] { StaffAttr.Physiotherapy, StaffAttr.Fitness, StaffAttr.Mental },
            _ => new[] { StaffAttr.JudgingAbility, StaffAttr.JudgingPotential },
        };
    }
}
