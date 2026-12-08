using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// OFFLINE DRAFT HAZIRLIĞI dosyası (.slprep; tasarım §7.10). Menajer oyun koduyla (GameCode) kurulan dünyada, tek başına, draft listesini ve kısa listesini hazırlar; liste bu
    /// bilgisayarda Belgeler\SuperLig\Prep\&lt;kod&gt;.slprep dosyasına yazılır ve çevrimiçi oyunda draft açılınca istemciden yüklenir. Dosya düz metindir:
    ///   SuperLig draft prep 1
    ///   code=482137-5-ALL-RBVN          oyun kodu
    ///   view=7K2M9QXA                   görünen bilginin izi (ViewOf): başka veri / ayar / sürümle hazırlanan liste tanınır
    ///   staff=12000000                  hazırlıkta seçilen personel bütçesi (transfer bütçesi toplamdan kalanıdır); −1: yok
    ///   wish=101,205,…                  draft istek listesi (oyuncu kimlikleri, ekleme sırasıyla)
    ///   shortlist=77,…                  kısa liste (kimlik sırasıyla)
    /// Hazırlıkta yalnız liste kurulur: Allows dışındaki komutlar (liste gönderme, açık artırma, imza, gün ilerletme, scout…) çalışmaz — imza gerçek değerleri açar.
    /// </summary>
    public sealed class PrepFile
    {
        public const string Extension = ".slprep", Folder = "Prep", Magic = "SuperLig draft prep";
        public const int FormatVersion = 1;
        /// <summary>Hazırlıkta çalışmayan komutun yanıtı (ekranda yazar).</summary>
        public const string Blocked = "Not available in draft prep";
        /// <summary>Görünen bilginin izi her kaç oyuncuda bir örnekler (kimlik sırasıyla).</summary>
        public const int ViewStep = 37;

        public string Code = "", View = "";
        public long Staff = -1;
        public readonly List<int> Wish = new List<int>();
        public readonly List<int> Shortlist = new List<int>();

        /// <summary>Dosya adı: oyun kodu + uzantı (kodun harfleri dosya adına uygundur: rakam, harf, tire).</summary>
        public static string FileName(string code)
        {
            var sb = new StringBuilder();
            foreach (char ch in code ?? "") if (char.IsLetterOrDigit(ch) || ch == '-') sb.Append(char.ToUpperInvariant(ch));
            return sb + Extension;
        }

        /// <summary>Hazırlık kipinde çalışan komutlar: kurulum (kimlik, bütçe, tamam), draft listesine ekleme / çıkarma, kısa liste, mesajı okundu sayma. Ötekiler Blocked ile reddedilir.</summary>
        public static bool Allows(Command cmd) =>
            cmd is SetupClubCommand || cmd is SetBudgetCommand || cmd is SetupDoneCommand || cmd is DraftToggleCommand || cmd is ShortlistCommand || cmd is InboxReadCommand;

        /// <summary>Koltuğun o andaki hazırlığı: istek listesi, kısa liste, personel bütçesi. View boş bırakılır (çağıran ViewOf ile doldurur — pahalı değil ama liste değiştikçe değişmez).</summary>
        public static PrepFile Capture(World world, int seat, string code)
        {
            var f = new PrepFile { Code = code ?? "" };
            var st = world?.Draft?.Seats[seat]; var club = world?.GetHumanClub(seat);
            if (st != null) f.Wish.AddRange(st.Wish);
            if (club != null) { f.Shortlist.AddRange(club.ShortlistIds.OrderBy(x => x)); f.Staff = club.StaffBudget; }
            return f;
        }

        public string ToText()
        {
            var inv = CultureInfo.InvariantCulture; var sb = new StringBuilder();
            sb.Append(Magic).Append(' ').Append(FormatVersion.ToString(inv)).Append('\n');
            sb.Append("code=").Append(Code).Append('\n');
            sb.Append("view=").Append(View).Append('\n');
            sb.Append("staff=").Append(Staff.ToString(inv)).Append('\n');
            sb.Append("wish=").Append(string.Join(",", Wish.Select(x => x.ToString(inv)))).Append('\n');
            sb.Append("shortlist=").Append(string.Join(",", Shortlist.Select(x => x.ToString(inv)))).Append('\n');
            return sb.ToString();
        }

        /// <summary>Dosya metnini okur; başlığı tutmayan ya da kodu olmayan metinde null. Tanınmayan satır atlanır (sonraki sürümün eklediği alan dosyayı bozmaz); yinelenen kimlik bir kez alınır.</summary>
        public static PrepFile Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var lines = text.Replace("\r", "").Split('\n');
            if (lines.Length == 0 || !lines[0].StartsWith(Magic + " ", StringComparison.Ordinal)) return null;
            var inv = CultureInfo.InvariantCulture; var f = new PrepFile();
            void Ids(string s, List<int> into)
            {
                var seen = new HashSet<int>();
                foreach (var part in s.Split(',')) if (int.TryParse(part.Trim(), NumberStyles.None, inv, out int id) && seen.Add(id)) into.Add(id);
            }
            for (int i = 1; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('='); if (eq <= 0) continue;
                string key = lines[i].Substring(0, eq).Trim(), val = lines[i].Substring(eq + 1).Trim();
                switch (key)
                {
                    case "code": f.Code = val; break;
                    case "view": f.View = val; break;
                    case "staff": if (long.TryParse(val, NumberStyles.AllowLeadingSign, inv, out long st)) f.Staff = st; break;
                    case "wish": Ids(val, f.Wish); break;
                    case "shortlist": Ids(val, f.Shortlist); break;
                }
            }
            return f.Code.Length == 0 ? null : f;
        }

        /// <summary>GÖRÜNEN BİLGİNİN İZİ (8 harf): draft kapsamındaki oyuncu sayısı, bilinen oyuncular (sırasıyla) ve her ViewStep'inci oyuncunun menajere görünen bilgisi — derece, CA / PA / değer
        /// aralığı, maaş, bütün niteliklerin aralığı, çizgi sayısı. Aynı kod + aynı veri + aynı ayar + aynı sürüm → aynı iz; biri değişirse iz değişir. Draft açıkken hesaplanır (bilgi herkese aynı:
        /// koltuktan ve bütçeden bağımsız).</summary>
        public static string ViewOf(World world, int seat)
        {
            if (world == null) return "";
            var club = world.GetHumanClub(seat); var st = world.Draft?.Seats[seat];
            ulong h = 14695981039346656037UL;
            void Mix(long v) { unchecked { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (i * 8)); h *= 1099511628211UL; } } }
            var scope = world.Players.Where(p => world.InDraftScope(p) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman)).OrderBy(p => p.Id).ToList();
            Mix(scope.Count);
            if (st != null) foreach (int id in st.Offered) Mix(id);
            var attrs = (Attr[])Enum.GetValues(typeof(Attr));
            for (int i = 0; i < scope.Count; i += ViewStep)
            {
                var p = scope[i];
                Mix(p.Id); Mix(p.Wage);
                foreach (char ch in Knowledge.InfoLabel(world, club, p)) Mix(ch);
                var ca = Knowledge.CaRange(world, club, p); var pa = Knowledge.PaRange(world, club, p); var v = Knowledge.ValueRange(world, club, p);
                Mix((long)Math.Round(ca.low * 2)); Mix((long)Math.Round(ca.high * 2)); Mix((long)Math.Round(pa.low * 2)); Mix((long)Math.Round(pa.high * 2));
                Mix(v.low); Mix(v.high); Mix(Knowledge.HiddenCount(world, club, p));
                foreach (var a in attrs) { var r = Knowledge.AttrRange(world, club, p, a); Mix(r.low * 32 + r.high); }
            }
            const string alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
            var sb = new StringBuilder(8);
            unchecked { h ^= h >> 29; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 32; }
            for (int i = 0; i < 8; i++) sb.Append(alphabet[(int)((h >> (i * 5)) & 31)]);
            return sb.ToString();
        }
    }
}
