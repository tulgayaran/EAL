using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Sözleşmenin ek kalemleri (tasarım §9 "Sözleşme ekranı"). PRİMLER — oyuncunun kulübü öder, gerçekleştiğinde, kasadan: lig maçı başına (AppearanceFee: ilk 11'de ya da oyuna girince),
    /// lig golü / asisti başına (GoalBonus, AssistBonus), sezon sonu gününde kulübün yarışma başarısı (LeagueTitleBonus, TopFourBonus, FaCupBonus, EuropeanCupBonus).
    /// MADDELER — serbest kalma bedeli (ReleaseClause: bedeli karşılayan peşin bonservisli teklifi oyuncunun kulübü reddedemez), N lig maçından sonra maaş (WageAfterGames: Amount yeni yıllık maaş),
    /// yıllık maaş artışı (YearlyWageRise: her sezon sonunda %N), oyuncunun satış payı (SellOnPct: sonraki bonservisinin %N'i oyuncuya, satan kulüp öder).
    /// </summary>
    public enum ContractItemKind
    {
        AppearanceFee = 1, GoalBonus = 2, AssistBonus = 3, LeagueTitleBonus = 4, TopFourBonus = 5, FaCupBonus = 6, EuropeanCupBonus = 7,
        ReleaseClause = 10, WageAfterGames = 11, YearlyWageRise = 12, SellOnPct = 13,
    }

    /// <summary>Sözleşme kalemi: Amount = tutar (prim, serbest kalma bedeli, N maçtan sonraki yıllık maaş); N = lig maçı sayısı (WageAfterGames) ya da yüzde (YearlyWageRise, SellOnPct);
    /// Count = imzalanmış sözleşmede oyuncunun bu sözleşmeyle çıktığı lig maçı (WageAfterGames sayacı).</summary>
    public sealed class ContractItem
    {
        public ContractItemKind Kind { get; set; }
        public long Amount { get; set; }
        public int N { get; set; }
        public int Count { get; set; }
        public ContractItem Clone() => new ContractItem { Kind = Kind, Amount = Amount, N = N, Count = Count };
    }

    /// <summary>
    /// Sözleşme şartları — menajerin teklifi, oyuncunun menajerinin karşı teklifi ve imzalanan sözleşme aynı biçimdedir (TransferDeal.Offer / Counter / Agreed).
    /// Ana şartlar: yıllık maaş, süre (yıl), imza parası (SigningFee: imzada bir kez, transfer bütçesinden), menajer ücreti (AgentFee: imzada bir kez, transfer bütçesinden).
    /// Her türden en çok bir kalem bulunur.
    /// </summary>
    public sealed class ContractOffer
    {
        public long Wage { get; set; }
        public int Years { get; set; } = 3;
        public long SigningFee { get; set; }
        public long AgentFee { get; set; }
        public List<ContractItem> Items { get; set; } = new List<ContractItem>();

        public ContractItem Find(ContractItemKind kind) => Items.FirstOrDefault(i => i.Kind == kind);
        /// <summary>Transfer onaylanırken transfer bütçesinden ayrılan: imza parası + menajer ücreti (bonservis ayrıca; GameSession.ConfirmCost).</summary>
        public long OnSigning => SigningFee + AgentFee;
        /// <summary>Prim mi (Add Bonus listesi), madde mi (Add Clause listesi).</summary>
        public static bool IsBonus(ContractItemKind k) => (int)k < (int)ContractItemKind.ReleaseClause;

        public ContractOffer Clone() => new ContractOffer
        {
            Wage = Wage, Years = Years, SigningFee = SigningFee, AgentFee = AgentFee,
            Items = Items.Select(i => i.Clone()).ToList(),
        };
    }
}
