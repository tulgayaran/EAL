using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Yapay zekâ kulüplerinin gerçek renkleri: ana renk (forma / daire dolgusu) ve ikinci renk (bant ve yazı). Tablo kodun içindedir (StadiumData gibi; Unity, konsol ve ağ istemcisi aynı veriyi görür).
    /// Kapsam: İngiltere'nin dört ligi (lig, Championship, FA Cup havuzu), Avrupa'nın büyük ligleri ve Avrupa kupalarına katılan kulüpler. Anahtar kulüp adıdır (oyuncu dosyasındaki gibi).
    /// Tabloda olmayan kulüp: 16 çiftlik forma paletinden kulüp kimliğiyle deterministik bir çift (hepsi aynı mavi-beyaz olmasın). İnsan kulüplerine dokunmaz (kuruluşta seçtikleri renkler kalır).
    /// Dünya kurulurken bir kez (WorldBuilder) ve eski kayıtta bir kez (SaveGame) verilir; renkler kulüpte saklanır.
    /// </summary>
    public static class ClubColors
    {
        private static Dictionary<string, (string p, string s)> _table;
        private static Dictionary<string, (string p, string s)> Table
        {
            get
            {
                if (_table != null) return _table;
                var t = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
                foreach (var line in Raw.Split('\n'))
                {
                    var f = line.Trim('\r').Split('|'); if (f.Length != 3) continue;
                    t[f[0].Trim()] = (f[1].Trim(), f[2].Trim());
                }
                return _table = t;
            }
        }

        /// <summary>Tablodaki kulüp sayısı (test için).</summary>
        public static int Count => Table.Count;

        /// <summary>Kulübün gerçek renkleri (tabloda varsa).</summary>
        public static bool TryGet(string clubName, out string primary, out string secondary)
        {
            primary = null; secondary = null;
            if (clubName == null || !Table.TryGetValue(clubName, out var v)) return false;
            primary = v.p; secondary = v.s; return true;
        }

        /// <summary>Tabloda olmayan kulübün çifti: forma paletinden kulüp kimliğiyle (seed'den bağımsız — aynı kulüp her oyunda aynı renk).</summary>
        public static readonly (string p, string s)[] Palette =
        {
            ("#D7182A", "#FFFFFF"), ("#0033A0", "#FFFFFF"), ("#FFFFFF", "#000000"), ("#00843D", "#FFFFFF"), ("#FFE500", "#000000"), ("#000000", "#FFFFFF"),
            ("#F47920", "#000000"), ("#7A1E3C", "#FFFFFF"), ("#87CEEB", "#0A2240"), ("#5A2D81", "#FFFFFF"), ("#0A2240", "#FFE500"), ("#FFFFFF", "#D7182A"),
            ("#D7182A", "#000000"), ("#FFFFFF", "#0033A0"), ("#00843D", "#000000"), ("#FFE500", "#0033A0"),
        };
        public static (string p, string s) Generate(Club c)
        {
            uint h = (uint)(c.Id * 2654435761u + 0x9E37u); h ^= h >> 13; h *= 0x5BD1E995u; h ^= h >> 15;
            return Palette[h % (uint)Palette.Length];
        }

        /// <summary>Yapay zekâ kulüplerine renk verir: tablodan, yoksa paletten. Döner: (tablodan, üretilen).</summary>
        public static (int real, int generated) Assign(World w)
        {
            int real = 0, gen = 0;
            foreach (var c in w.Clubs)
            {
                if (c.IsHuman) continue;
                if (TryGet(c.Name, out var p, out var s)) { c.PrimaryColor = p; c.SecondaryColor = s; real++; }
                else { var g = Generate(c); c.PrimaryColor = g.p; c.SecondaryColor = g.s; gen++; }
            }
            return (real, gen);
        }

        // kulüp | ana renk (dolgu) | ikinci renk (bant, yazı)
        private const string Raw = @"AFC Bournemouth|#DA291C|#000000
Arsenal|#EF0107|#FFFFFF
Aston Villa|#670E36|#95BFE5
Brentford|#E30613|#FFFFFF
Brighton & Hove Albion|#0057B8|#FFFFFF
Burnley|#6C1D45|#99D6EA
Chelsea|#034694|#FFFFFF
Crystal Palace|#1B458F|#C4122E
Everton|#003399|#FFFFFF
Fulham|#FFFFFF|#000000
Leeds United|#FFFFFF|#1D428A
Liverpool|#C8102E|#FFFFFF
Manchester City|#6CABDD|#1C2C5B
Manchester United|#DA291C|#FFFFFF
Newcastle United|#241F20|#FFFFFF
Nottingham Forest|#DD0000|#FFFFFF
Sunderland|#EB172B|#FFFFFF
Tottenham Hotspur|#FFFFFF|#132257
West Ham United|#7A263A|#1BB1E7
Wolverhampton Wanderers|#FDB913|#231F20
Birmingham City|#0000FF|#FFFFFF
Blackburn Rovers|#009EE0|#FFFFFF
Bristol City|#E21C38|#FFFFFF
Charlton Athletic|#D4021D|#FFFFFF
Coventry City|#87CEEB|#0F2A4A
Derby County|#FFFFFF|#000000
Hull City|#F5A12D|#000000
Ipswich Town|#0044A9|#FFFFFF
Leicester City|#003090|#FFFFFF
Middlesbrough|#E21C23|#FFFFFF
Millwall|#001D5E|#FFFFFF
Norwich City|#FFF200|#00A650
Oxford United|#FEE033|#0A2240
Portsmouth|#001489|#FFFFFF
Preston North End|#FFFFFF|#1E3A8A
Queens Park Rangers|#1D5BA4|#FFFFFF
Sheffield United|#EE2737|#FFFFFF
Sheffield Wednesday|#0E63AD|#FFFFFF
Southampton|#D71920|#FFFFFF
Stoke City|#E03A3E|#FFFFFF
Swansea City|#FFFFFF|#000000
Watford|#FBEE23|#000000
West Bromwich Albion|#122F67|#FFFFFF
Wrexham|#CE1126|#FFFFFF
AFC Wimbledon|#0A2240|#FFE500
Barnsley|#D71920|#FFFFFF
Blackpool|#F68712|#FFFFFF
Bolton Wanderers|#FFFFFF|#263C7E
Bradford City|#7B2C3F|#F9B300
Burton Albion|#FFE500|#000000
Cardiff City|#0070B5|#FFFFFF
Doncaster Rovers|#D7182A|#FFFFFF
Exeter City|#E1262D|#FFFFFF
Huddersfield Town|#0E63AD|#FFFFFF
Leyton Orient|#E52A28|#FFFFFF
Lincoln City|#E31E26|#FFFFFF
Luton Town|#F78F1E|#002D62
Mansfield Town|#F2AD2B|#0A2240
Northampton Town|#7B2C3F|#FFFFFF
Peterborough United|#0C4DA2|#FFFFFF
Plymouth Argyle|#003D2E|#FFFFFF
Port Vale|#FFFFFF|#000000
Reading|#004494|#FFFFFF
Rotherham United|#DD1E29|#FFFFFF
Stevenage|#E31E26|#FFFFFF
Stockport County|#0B50A0|#FFFFFF
Wigan Athletic|#0E63AD|#FFFFFF
Wycombe Wanderers|#1A4A95|#5BC2E7
Accrington Stanley|#D71920|#FFFFFF
Barnet|#F9A01B|#000000
Barrow|#0033A0|#FFFFFF
Bristol Rovers|#0054A6|#FFFFFF
Bromley FC|#FFFFFF|#000000
Cambridge United|#F7B700|#000000
Cheltenham Town|#E4002B|#FFFFFF
Chesterfield|#0054A6|#FFFFFF
Colchester United|#0057A8|#FFFFFF
Crawley Town|#D71920|#FFFFFF
Crewe Alexandra|#D71920|#FFFFFF
Fleetwood Town|#D71920|#FFFFFF
Gillingham|#0054A6|#FFFFFF
Grimsby Town|#000000|#FFFFFF
Harrogate Town|#FFE500|#000000
MK Dons|#FFFFFF|#000000
Newport County|#F2AD2B|#000000
Notts County|#000000|#FFFFFF
Oldham Athletic|#0054A6|#FFFFFF
Salford City|#D71920|#FFFFFF
Shrewsbury Town|#0054A6|#F2AD2B
Swindon Town|#D71920|#FFFFFF
Tranmere Rovers|#FFFFFF|#0054A6
Walsall|#D71920|#FFFFFF
Athletic Bilbao|#EE2523|#FFFFFF
Atlético de Madrid|#CB3524|#FFFFFF
CA Osasuna|#D91A21|#0A346F
Celta Vigo|#8AC3EE|#0B2A4A
Deportivo Alavés|#0761AF|#FFFFFF
Elche CF|#FFFFFF|#00714B
FC Barcelona|#A50044|#EDBB00
Getafe CF|#004FA3|#FFFFFF
Girona FC|#CD2534|#FFFFFF
Levante UD|#0C3C8F|#C8102E
RCD Espanyol|#0A3C8F|#FFFFFF
RCD Mallorca|#E20613|#000000
Rayo Vallecano|#FFFFFF|#E53027
Real Betis|#00954C|#FFFFFF
Real Madrid|#FFFFFF|#00529F
Real Oviedo|#0033A0|#FFFFFF
Real Sociedad|#0067B1|#FFFFFF
Sevilla FC|#FFFFFF|#D4021D
Valencia CF|#FFFFFF|#000000
Villarreal CF|#FFE667|#005187
AC Milan|#FB090B|#000000
Atalanta|#1E71B8|#000000
Bologna|#1A2F48|#E4003A
Cagliari|#0C2340|#E4003A
Como|#0033A0|#FFFFFF
Cremonese|#A8A8A8|#D7182A
Fiorentina|#482E92|#FFFFFF
Genoa|#1A2F48|#E4003A
Hellas Verona|#FCE500|#0033A0
Inter|#000000|#0068A8
Juventus|#FFFFFF|#000000
Lazio|#87D8F7|#1B2A4A
Lecce|#FFE500|#D7182A
Napoli|#12A0D7|#FFFFFF
Parma|#FFE500|#1B3F8F
Pisa|#000000|#1B5FAF
Roma|#8E1F2F|#F0BC42
Sassuolo|#00A651|#000000
Torino|#881F19|#FFFFFF
Udinese|#FFFFFF|#000000
1. FC Heidenheim|#E30613|#1A2E7A
1. FC Köln|#FFFFFF|#ED1C24
1. FC Union Berlin|#EB1923|#FFFFFF
1. FSV Mainz 05|#C3141E|#FFFFFF
Bayer Leverkusen|#E32221|#000000
Borussia Dortmund|#FDE100|#000000
Borussia Mönchengladbach|#FFFFFF|#1D9A3E
Eintracht Frankfurt|#E1000F|#000000
FC Augsburg|#FFFFFF|#D01E2E
FC Bayern München|#DC052D|#FFFFFF
FC St. Pauli|#5A3A24|#FFFFFF
Hamburger SV|#0C3C8F|#FFFFFF
RB Leipzig|#FFFFFF|#DD0741
SC Freiburg|#E2001A|#FFFFFF
SV Werder Bremen|#1D9053|#FFFFFF
TSG Hoffenheim|#1C63B7|#FFFFFF
VfB Stuttgart|#FFFFFF|#E32219
VfL Wolfsburg|#65B32E|#FFFFFF
AJ Auxerre|#FFFFFF|#1B3F8F
AS Monaco|#E51B22|#FFFFFF
Angers SCO|#000000|#FFFFFF
Brest|#E30613|#FFFFFF
FC Lorient|#F47920|#000000
FC Metz|#7A1E3C|#FFFFFF
FC Nantes|#FFE500|#00843D
Le Havre|#87CEEB|#0A2240
Lille|#E30613|#FFFFFF
OGC Nice|#000000|#E4002B
Olympique Lyon|#FFFFFF|#1B3F8F
Olympique Marseille|#FFFFFF|#2FAEE0
Paris FC|#0A2240|#FFFFFF
Paris Saint-Germain|#004170|#DA291C
RC Lens|#FFE500|#E4002B
RC Strasbourg|#0079C2|#FFFFFF
Rennes|#E4002B|#000000
Toulouse FC|#5A2D81|#FFFFFF
AZ Alkmaar|#E4002B|#FFFFFF
Ajax|#FFFFFF|#D2122E
Excelsior|#000000|#E4002B
FC Groningen|#00A651|#FFFFFF
FC Twente|#E4002B|#FFFFFF
FC Utrecht|#E4002B|#FFFFFF
FC Volendam|#F47920|#000000
Feyenoord|#E4002B|#FFFFFF
Fortuna Sittard|#FFE500|#00843D
Go Ahead Eagles|#E4002B|#FFE500
Heracles Almelo|#000000|#FFFFFF
NAC Breda|#FFE500|#000000
NEC Nijmegen|#E4002B|#1A1A1A
PEC Zwolle|#0033A0|#FFFFFF
PSV Eindhoven|#E4002B|#FFFFFF
SC Heerenveen|#0033A0|#FFFFFF
SC Telstar|#FFFFFF|#000000
Sparta Rotterdam|#E4002B|#FFFFFF
AVS|#FFFFFF|#E4002B
Arouca|#FFE500|#0033A0
Benfica|#E4002B|#FFFFFF
Braga|#E4002B|#FFFFFF
CD Tondela|#00843D|#FFE500
Casa Pia AC|#000000|#FFFFFF
Estoril Praia|#FFE500|#0033A0
Estrela Amadora|#E4002B|#00843D
FC Alverca|#E4002B|#FFFFFF
FC Famalicão|#0033A0|#FFFFFF
Gil Vicente|#E4002B|#0033A0
Moreirense FC|#00843D|#FFFFFF
Nacional da Madeira|#000000|#FFFFFF
Porto|#0033A0|#FFFFFF
Rio Ave FC|#00843D|#FFFFFF
Santa Clara|#E4002B|#FFFFFF
Sporting CP|#00843D|#FFFFFF
Vitória Guimarães|#FFFFFF|#000000
Alanyaspor|#F47920|#00843D
Antalyaspor|#E4002B|#FFFFFF
Beşiktaş|#000000|#FFFFFF
Eyüpspor|#5A2D81|#FFE500
Fatih Karagümrük|#E4002B|#000000
Fenerbahçe|#0A2240|#FFE500
Galatasaray|#E4002B|#FFE500
Gaziantep FK|#E4002B|#000000
Gençlerbirliği|#E4002B|#000000
Göztepe|#FFE500|#E4002B
Kasımpaşa|#0033A0|#FFFFFF
Kayserispor|#FFE500|#E4002B
Kocaelispor|#00843D|#000000
Konyaspor|#00843D|#FFFFFF
Samsunspor|#E4002B|#FFFFFF
Trabzonspor|#7A1E3C|#2FAEE0
Çaykur Rizespor|#00843D|#0033A0
İstanbul Başakşehir|#F47920|#0A2240
Cercle Brugge|#00843D|#000000
Club Brugge|#0033A0|#000000
FCV Dender EH|#0033A0|#FFFFFF
KAA Gent|#0033A0|#FFFFFF
KRC Genk|#0033A0|#FFFFFF
KV Mechelen|#FFE500|#E4002B
KVC Westerlo|#FFE500|#0033A0
OH Leuven|#FFFFFF|#000000
RAAL La Louvière|#00843D|#FFFFFF
RSC Anderlecht|#5A2D81|#FFFFFF
Royal Antwerp FC|#E4002B|#FFFFFF
Sint-Truiden|#FFE500|#0033A0
Sporting Charleroi|#000000|#FFFFFF
Standard Liège|#E4002B|#FFFFFF
Union Saint-Gilloise|#FFE500|#0033A0
Zulte Waregem|#E4002B|#00843D
Aberdeen|#E4002B|#FFFFFF
Celtic|#00843D|#FFFFFF
Dundee FC|#0A2240|#FFFFFF
Dundee United|#F47920|#000000
Falkirk|#0033A0|#FFFFFF
Heart of Midlothian|#7A1E3C|#FFFFFF
Hibernian|#00843D|#FFFFFF
Kilmarnock|#0033A0|#FFFFFF
Livingston|#FFE500|#000000
Motherwell|#F2AD2B|#7A1E3C
Rangers|#0033A0|#FFFFFF
St Mirren|#000000|#FFFFFF
Blau-Weiss Linz|#0033A0|#FFFFFF
FK Austria Wien|#5A2D81|#FFFFFF
Grazer AK|#E4002B|#FFFFFF
LASK|#000000|#FFFFFF
RB Salzburg|#FFFFFF|#E4002B
SCR Altach|#000000|#FFFFFF
SK Rapid|#00843D|#FFFFFF
SK Sturm Graz|#000000|#FFFFFF
SV Oberbank Ried|#00843D|#000000
TSV Hartberg|#0033A0|#FFFFFF
WSG Tirol|#00843D|#FFFFFF
Wolfsberger AC|#000000|#FFFFFF
Qarabağ FK|#000000|#FFFFFF
Universidad Católica|#FFFFFF|#0033A0
Dinamo Zagreb|#0033A0|#FFFFFF
Hajduk Split|#FFFFFF|#0033A0
APOEL FC|#F47920|#0033A0
Slavia Praha|#E4002B|#FFFFFF
Sparta Praha|#7A1E3C|#FFE500
Viktoria Plzeň|#0033A0|#E4002B
AGF|#FFFFFF|#0033A0
Brøndby IF|#FFE500|#0033A0
FC Fredericia|#FFFFFF|#0033A0
FC København|#FFFFFF|#0033A0
FC Midtjylland|#000000|#E4002B
FC Nordsjælland|#FFE500|#E4002B
Odense BK|#0033A0|#FFFFFF
Randers FC|#0033A0|#FFFFFF
Silkeborg IF|#E4002B|#FFFFFF
Sønderjyske|#87CEEB|#0A2240
Vejle Boldklub|#E4002B|#FFFFFF
Viborg FF|#00843D|#FFFFFF
HJK Helsinki|#0033A0|#FFFFFF
AEK Athens|#FFE500|#000000
Olympiacos FC|#E4002B|#FFFFFF
PAOK FC|#000000|#FFFFFF
Panathinaikos|#00843D|#FFFFFF
Ferencvárosi TC|#00843D|#FFFFFF
BSC Young Boys|#FFE500|#000000
FC Basel 1893|#E4002B|#0033A0
FC Lugano|#000000|#FFFFFF
FC Luzern|#0033A0|#FFFFFF
FC Sion|#E4002B|#FFFFFF
FC St. Gallen|#00843D|#FFFFFF
FC Thun|#E4002B|#FFFFFF
FC Winterthur|#E4002B|#FFFFFF
FC Zürich|#FFFFFF|#0033A0
GC Zürich|#0033A0|#FFFFFF
Lausanne-Sport|#0033A0|#FFFFFF
Servette FC|#7A1E3C|#FFFFFF
Dynamo Kyiv|#FFFFFF|#0033A0
Shakhtar Donetsk|#F47920|#000000
Al Ain FC|#5A2D81|#FFFFFF
FK Bodø/Glimt|#FFE500|#000000
SK Brann|#E4002B|#FFFFFF
Molde FK|#0033A0|#FFFFFF
Rosenborg BK|#FFFFFF|#000000
Viking FK|#0A2240|#FFE500
Vålerenga Fotball|#0033A0|#E4002B
Malmö FF|#87CEEB|#0A2240
AIK|#000000|#FFE500
Hammarby IF|#00843D|#FFFFFF
Djurgårdens IF|#0033A0|#87CEEB
IFK Göteborg|#0033A0|#FFFFFF
BK Häcken|#FFE500|#000000
IF Elfsborg|#FFE500|#000000
Legia Warszawa|#FFFFFF|#00843D
Lech Poznań|#0033A0|#FFFFFF
Raków Częstochowa|#E4002B|#0033A0
Jagiellonia|#FFE500|#E4002B
Górnik Zabrze|#0033A0|#FFFFFF
Pogoń Szczecin|#7A1E3C|#0033A0
Wisła Płock|#0033A0|#FFFFFF
Cracovia|#E4002B|#FFFFFF
Widzew Łódź|#E4002B|#FFFFFF
FCSB|#E4002B|#0033A0
CFR 1907 Cluj|#7A1E3C|#FFFFFF
Universitatea Craiova|#0033A0|#FFFFFF
FC Rapid 1923|#7A1E3C|#FFFFFF
FC Dinamo 1948|#E4002B|#FFFFFF
Red Star Belgrade|#E4002B|#FFFFFF
Ludogorets Razgrad|#00843D|#FFFFFF
Maccabi Tel Aviv|#FFE500|#0033A0
Pafos|#0033A0|#FFFFFF
Kairat|#FFE500|#000000";
    }
}
