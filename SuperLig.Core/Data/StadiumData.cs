using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Yapay zekâ kulüplerinin gerçek stadı (ad ve resmî kapasite, 2025–26; İngilizce Wikipedia lig sezonu sayfalarından — "Stadiums and locations" tabloları, gerekirse kulüp sayfası).
    /// Anahtar: LeagueKey | kulüp adı (oyuncu dosyasındaki gibi). Tablo kodun içindedir (Unity, konsol ve ağ istemcisi aynı veriyi görür; dosya yolu derdi yok).
    /// Tabloda olmayan kulüp: kapasite FM27'nin kapasitesidir (kulüp dosyası — ClubCsvLoader; ApplyFm), GameConfig.StadiumFmMin'in altındaki değer sayılmaz; adı "kulüp adı + Stadium".
    /// FM27'de de kapasitesi olmayan kulüp: kapasite sezon başı kadro değerinden üretilir — StadiumGenBase × (değer €M)^StadiumGenExp (kapasitesi bilinen kulüplerin log-log uyumu:
    /// €1M ≈ 3.500, €10M ≈ 9.500, €100M ≈ 26.000) × StadiumGenSpread aralığında rastgele (seed + kulüp kimliğinden, deterministik), 100'ün katına yuvarlanır, StadiumGenRange içinde.
    /// İnsan kulüpleri oyun ayarındaki kapasiteyle kalır (GameConfig.StadiumCapacity).
    /// </summary>
    public static class StadiumData
    {
        private static Dictionary<string, (string name, int cap)> _table, _byName;
        private static Dictionary<string, (string name, int cap)> Table
        {
            get
            {
                if (_table != null) return _table;
                var t = new Dictionary<string, (string, int)>(StringComparer.Ordinal);
                var n = new Dictionary<string, (string, int)>(StringComparer.Ordinal); var dup = new HashSet<string>(StringComparer.Ordinal);
                foreach (var line in Raw.Split('\n'))
                {
                    var f = line.Trim('\r').Split('|'); if (f.Length != 4) continue;
                    var v = (f[2], int.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture));
                    t[f[0] + "|" + f[1]] = v;
                    if (n.ContainsKey(f[1])) dup.Add(f[1]); else n[f[1]] = v;
                }
                foreach (var d in dup) n.Remove(d);   // aynı adı taşıyan iki kulüp: adla aranmaz
                _byName = n;
                return _table = t;
            }
        }

        /// <summary>Tablodaki kulüp sayısı (test için).</summary>
        public static int Count => Table.Count;

        /// <summary>Kulübün gerçek stadı (tabloda varsa).</summary>
        public static bool TryGet(Club c, out string name, out int capacity)
        {
            name = null; capacity = 0;
            if (c == null || c.Name == null) return false;
            // Lig + ad; kulüp tablodaki liginde değilse (lig değiştirmiş) yalnız adla — ad tabloda tekse
            if (!Table.TryGetValue((c.LeagueKey ?? "") + "|" + c.Name, out var v) && !_byName.TryGetValue(c.Name, out v)) return false;
            name = v.name; capacity = v.cap; return true;
        }

        /// <summary>Kapasitesi bilinmeyen kulübün kapasitesi: kadro değerinden (log-log uyum; GameConfig.StadiumGenBase / StadiumGenExp) × StadiumGenSpread aralığında rastgele, 100'ün katı, StadiumGenRange içinde.</summary>
        public static int Generate(World w, Club c)
        {
            double v = Math.Max(1.0, w.PlayersOf(c).Sum(p => (double)p.Value) / 1e6);
            uint h = (uint)(w.Settings.Seed * 2246822519u) ^ (uint)(c.Id * 3266489917u + 0x5AD1u); h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12;
            var g = GameConfig.Current;
            double lo = g.StadiumGenSpread != null && g.StadiumGenSpread.Length > 0 ? g.StadiumGenSpread[0] : 0.70, hi = g.StadiumGenSpread != null && g.StadiumGenSpread.Length > 1 ? g.StadiumGenSpread[1] : 1.40;
            double k = lo + (hi - lo) * (h % 10007) / 10006.0;
            int cap = (int)Math.Round(g.StadiumGenBase * Sim.DMath.Pow(v, g.StadiumGenExp) * k / 100.0) * 100;
            int min = g.StadiumGenRange != null && g.StadiumGenRange.Length > 0 ? g.StadiumGenRange[0] : 1000, max = g.StadiumGenRange != null && g.StadiumGenRange.Length > 1 ? g.StadiumGenRange[1] : 80000;
            return Math.Max(min, Math.Min(max, cap));
        }

        /// <summary>FM27'nin kapasitesi (kulüp dosyasından; ClubCsvLoader): gerçek stad tablosunda olmayan yapay zekâ kulübünün stadı bu kapasiteyle kurulur (bölümler Stadium.Default şablonundan).
        /// GameConfig.StadiumFmMin'in altındaki değer sayılmaz; insan kulübüne ve tablodaki kulübe dokunmaz. Döner: uygulandı mı.</summary>
        public static bool ApplyFm(Club c, int fmCapacity)
        {
            if (c == null || c.IsHuman || fmCapacity < Math.Max(1, GameConfig.Current.StadiumFmMin) || TryGet(c, out _, out _)) return false;
            c.Stadium = Stadium.Default(fmCapacity);
            if (string.IsNullOrEmpty(c.StadiumName)) c.StadiumName = c.Name + " Stadium";
            return true;
        }

        /// <summary>Yapay zekâ kulüplerine stad verir (dünya kurulurken, piyasa değerleri hesaplandıktan sonra; eski kayıtta bir kez): gerçek ad ve kapasite, yoksa kadro değerinden üretilen
        /// (FM27'nin kapasitesi kulüp dosyası yüklenince üretilenin yerini alır — ApplyFm).
        /// Bölümler ve taban fiyatlar Stadium.Default şablonundan; insan kulüplerine dokunmaz. Döner: (tablodan, üretilen).</summary>
        public static (int real, int generated) Assign(World w)
        {
            int real = 0, gen = 0;
            foreach (var c in w.Clubs)
            {
                if (c.IsHuman) continue;
                if (TryGet(c, out var name, out var cap)) { c.Stadium = Stadium.Default(cap); c.StadiumName = name; real++; }
                else { c.Stadium = Stadium.Default(Generate(w, c)); if (string.IsNullOrEmpty(c.StadiumName)) c.StadiumName = c.Name + " Stadium"; gen++; }
            }
            return (real, gen);
        }

        // LeagueKey | kulüp | stad | kapasite
        private const string Raw = @"Argentina - Liga Profesional|Aldosivi|Estadio José María Minella|35180
Argentina - Liga Profesional|Argentinos Juniors|Estadio Diego Armando Maradona|25000
Argentina - Liga Profesional|Atlético Tucumán|Estadio Monumental José Fierro|32700
Argentina - Liga Profesional|Banfield|Estadio Florencio Sola|34901
Argentina - Liga Profesional|Barracas Central|Estadio Claudio ""Chiqui"" Tapia|4400
Argentina - Liga Profesional|Belgrano|Estadio Julio César Villagra|30000
Argentina - Liga Profesional|Boca Juniors|La Bombonera|54000
Argentina - Liga Profesional|Central Córdoba|Estadio Único Madre de Ciudades|30000
Argentina - Liga Profesional|Defensa y Justicia|Estadio Norberto ""Tito"" Tomaghello|12000
Argentina - Liga Profesional|Deportivo Riestra|Estadio Guillermo Laza|3000
Argentina - Liga Profesional|Estudiantes de La Plata|Estadio Jorge Luis Hirschi|30000
Argentina - Liga Profesional|Gimnasia La Plata|Estadio Juan Carmelo Zerillo|24544
Argentina - Liga Profesional|Godoy Cruz|Estadio Malvinas Argentinas|42000
Argentina - Liga Profesional|Huracán|Estadio Tomás Adolfo Ducó|48314
Argentina - Liga Profesional|Independiente|Estadio Libertadores de América|52853
Argentina - Liga Profesional|Independiente Rivadavia|Estadio Bautista Gargantini|24000
Argentina - Liga Profesional|Instituto|Estadio Juan Domingo Perón|26535
Argentina - Liga Profesional|Lanús|Estadio Ciudad de Lanús - Néstor Díaz Pérez|46619
Argentina - Liga Profesional|Newell's Old Boys|Estadio Marcelo Bielsa|38095
Argentina - Liga Profesional|Platense|Estadio Ciudad de Vicente López|28530
Argentina - Liga Profesional|Racing Club|El Cilindro|55880
Argentina - Liga Profesional|River Plate|Estadio Mâs Monumental|83196
Argentina - Liga Profesional|Rosario Central|Estadio Gigante de Arroyito|41654
Argentina - Liga Profesional|San Lorenzo|Estadio Pedro Bidegain|39494
Argentina - Liga Profesional|San Martín de San Juan|Estadio Ingeniero Hilario Sánchez|26500
Argentina - Liga Profesional|Sarmiento|Estadio Eva Perón|19000
Argentina - Liga Profesional|Talleres|Estadio Mario Alberto Kempes|57000
Argentina - Liga Profesional|Tigre|Estadio José Dellagiovanna|26282
Argentina - Liga Profesional|Unión Santa Fe|Estadio 15 de Abril|22852
Argentina - Liga Profesional|Vélez Sarsfield|Estadio José Amalfitani|45540
Australia - A-League|Adelaide United|Coopers Stadium|16500
Australia - A-League|Auckland FC|Go Media Stadium|27700
Australia - A-League|Brisbane Roar|Suncorp Stadium|52500
Australia - A-League|Central Coast Mariners|Polytec Stadium|20059
Australia - A-League|Macarthur FC|Campbelltown Sports Stadium|17500
Australia - A-League|Melbourne City|AAMI Park|30050
Australia - A-League|Melbourne Victory|AAMI Park|30050
Australia - A-League|Newcastle Jets|McDonald Jones Stadium|30000
Australia - A-League|Perth Glory|HBF Park|20500
Australia - A-League|Sydney FC|Allianz Stadium|42500
Australia - A-League|Wellington Phoenix|Hnry Stadium|34500
Australia - A-League|Western Sydney Wanderers|CommBank Stadium|30000
Austria - Bundesliga|Blau-Weiss Linz|Hofmann Personal Stadion|5595
Austria - Bundesliga|FK Austria Wien|Generali Arena|17656
Austria - Bundesliga|Grazer AK|Merkur-Arena|16364
Austria - Bundesliga|LASK|Raiffeisen Arena|19080
Austria - Bundesliga|RB Salzburg|Red Bull Arena|30188
Austria - Bundesliga|SCR Altach|Stadion Schnabelholz|8500
Austria - Bundesliga|SK Rapid|Allianz Stadion|28600
Austria - Bundesliga|SK Sturm Graz|Merkur-Arena|16364
Austria - Bundesliga|SV Oberbank Ried|Keine Sorgen Arena|7680
Austria - Bundesliga|TSV Hartberg|Profertil Arena Hartberg|5024
Austria - Bundesliga|WSG Tirol|Tivoli Stadion Tirol|16008
Austria - Bundesliga|Wolfsberger AC|Lavanttal-Arena|7300
Azerbaijan - Premyer Liqa|Qarabağ FK|Tofiq Bahramov Stadium|31200
Belgium - Pro League|Cercle Brugge|Jan Breydel Stadium|29042
Belgium - Pro League|Club Brugge|Jan Breydel Stadium|29042
Belgium - Pro League|FCV Dender EH|Van Roystadion|6429
Belgium - Pro League|KAA Gent|Planet Group Arena|20000
Belgium - Pro League|KRC Genk|Cegeka Arena|24956
Belgium - Pro League|KV Mechelen|AFAS-stadion Achter de Kazerne|16700
Belgium - Pro League|KVC Westerlo|Het Kuipje|8035
Belgium - Pro League|OH Leuven|Den Dreef|10000
Belgium - Pro League|RAAL La Louvière|Easi Arena|8050
Belgium - Pro League|RSC Anderlecht|Constant Vanden Stock Stadium|21500
Belgium - Pro League|Royal Antwerp FC|Bosuilstadion|16144
Belgium - Pro League|Sint-Truiden|Stayen|14600
Belgium - Pro League|Sporting Charleroi|Stade du Pays de Charleroi|14000
Belgium - Pro League|Standard Liège|Stade Maurice Dufrasne|30023
Belgium - Pro League|Union Saint-Gilloise|Stade Joseph Marien|9400
Belgium - Pro League|Zulte Waregem|Regenboogstadion|12500
Chile - Primera División|Universidad Católica|Claro Arena|20249
China PR - Super League|Beijing FC|Workers' Stadium|68000
China PR - Super League|Changchun Yatai|Changchun Stadium|41638
China PR - Super League|Chengdu FC|Phoenix Hill Football Stadium|50695
China PR - Super League|Dalian Yingbo|Dalian Suoyuwan Football Stadium|63671
China PR - Super League|Henan FC|Hanghai Stadium|29860
China PR - Super League|Meizhou Hakka FC|Huitang Stadium|27000
China PR - Super League|Qingdao Hainiu|Qingdao Youth Football Stadium|50000
China PR - Super League|Qingdao West Coast|Qingdao West Coast University City Sports Center|27000
China PR - Super League|Shandong Taishan|Jinan Olympic Sports Center Stadium|56808
China PR - Super League|Shanghai Port FC|Pudong Football Stadium|37000
China PR - Super League|Shanghai Shenhua|Shanghai Stadium|72436
China PR - Super League|Shenzhen Peng City|Shenzhen Sports Center Stadium|45000
China PR - Super League|Tianjin Jinmen Tiger|TEDA Soccer Stadium|36390
China PR - Super League|Wuhan Three Towns|Wuhan Sports Center|56201
China PR - Super League|Yunnan Yukun|Yuxi Plateau Sports Center Stadium|30300
China PR - Super League|Zhejiang Pro|Huanglong Sports Center Stadium|51971
Croatia - HNL|Dinamo Zagreb|Stadion Maksimir|24851
Croatia - HNL|Hajduk Split|Stadion Poljud|33987
Cyprus - First Division|APOEL FC|GSP Stadium|22859
Czech Republic - Chance Liga|Slavia Praha|Fortuna Arena|19370
Czech Republic - Chance Liga|Sparta Praha|epet ARENA|18349
Czech Republic - Chance Liga|Viktoria Plzeň|Doosan Arena|11597
Denmark - Superliga|AGF|Ceres Park Vejlby|12000
Denmark - Superliga|Brøndby IF|Brøndby Stadium|28000
Denmark - Superliga|FC Fredericia|Monjasa Park|6000
Denmark - Superliga|FC København|Parken|38009
Denmark - Superliga|FC Midtjylland|MCH Arena|11809
Denmark - Superliga|FC Nordsjælland|Right to Dream Park|9900
Denmark - Superliga|Odense BK|Nature Energy Park|15633
Denmark - Superliga|Randers FC|Cepheus Park Randers|11801
Denmark - Superliga|Silkeborg IF|JYSK Park|10000
Denmark - Superliga|Sønderjyske|Sydbank Park|10100
Denmark - Superliga|Vejle Boldklub|Vejle Stadion|11060
Denmark - Superliga|Viborg FF|Energi Viborg Arena|10000
England - Championship|Birmingham City|St Andrew's|29409
England - Championship|Blackburn Rovers|Ewood Park|31367
England - Championship|Bristol City|Ashton Gate|26462
England - Championship|Charlton Athletic|The Valley|27111
England - Championship|Coventry City|Coventry Building Society Arena|32609
England - Championship|Derby County|Pride Park|32926
England - Championship|Hull City|MKM Stadium|25586
England - Championship|Ipswich Town|Portman Road|30056
England - Championship|Leicester City|King Power Stadium|32259
England - Championship|Middlesbrough|Riverside Stadium|34742
England - Championship|Millwall|The Den|20146
England - Championship|Norwich City|Carrow Road|27359
England - Championship|Oxford United|Kassam Stadium|12500
England - Championship|Portsmouth|Fratton Park|20867
England - Championship|Preston North End|Deepdale|23408
England - Championship|Queens Park Rangers|Loftus Road|18439
England - Championship|Sheffield United|Bramall Lane|32050
England - Championship|Sheffield Wednesday|Hillsborough Stadium|39732
England - Championship|Southampton|St Mary's Stadium|32384
England - Championship|Stoke City|bet365 Stadium|30089
England - Championship|Swansea City|Swansea.com Stadium|21088
England - Championship|Watford|Vicarage Road|22200
England - Championship|West Bromwich Albion|The Hawthorns|26850
England - Championship|Wrexham|Racecourse Ground|10669
England - League One|AFC Wimbledon|Plough Lane|9215
England - League One|Barnsley|Oakwell|23287
England - League One|Blackpool|Bloomfield Road|16616
England - League One|Bolton Wanderers|Toughsheet Community Stadium|28723
England - League One|Bradford City|Valley Parade|25136
England - League One|Burton Albion|Pirelli Stadium|6912
England - League One|Cardiff City|Cardiff City Stadium|33280
England - League One|Doncaster Rovers|Eco-Power Stadium|15231
England - League One|Exeter City|St. James Park|8219
England - League One|Huddersfield Town|Kirklees Stadium|24121
England - League One|Leyton Orient|Brisbane Road|9271
England - League One|Lincoln City|Sincil Bank|10669
England - League One|Luton Town|Kenilworth Road|12300
England - League One|Mansfield Town|Field Mill|9186
England - League One|Northampton Town|Sixfields Stadium|8203
England - League One|Peterborough United|London Road Stadium|15314
England - League One|Plymouth Argyle|Home Park|18173
England - League One|Port Vale|Vale Park|16800
England - League One|Reading|Madejski Stadium|24161
England - League One|Rotherham United|New York Stadium|12021
England - League One|Stevenage|Broadhall Way|7200
England - League One|Stockport County|Edgeley Park|10841
England - League One|Wigan Athletic|Brick Community Stadium|25133
England - League One|Wycombe Wanderers|Adams Park|10137
England - League Two|Accrington Stanley|Crown Ground|5450
England - League Two|Barnet|The Hive Stadium|6500
England - League Two|Barrow|Holker Street|6500
England - League Two|Bristol Rovers|Memorial Stadium|12500
England - League Two|Bromley FC|Hayes Lane|6100
England - League Two|Cambridge United|Abbey Stadium|8127
England - League Two|Cheltenham Town|Whaddon Road|7066
England - League Two|Chesterfield|SMH Group Stadium|10504
England - League Two|Colchester United|Colchester Community Stadium|10105
England - League Two|Crawley Town|Broadfield Stadium|5996
England - League Two|Crewe Alexandra|Gresty Road|10153
England - League Two|Fleetwood Town|Highbury Stadium|5327
England - League Two|Gillingham|Priestfield Stadium|11582
England - League Two|Grimsby Town|Blundell Park|9052
England - League Two|Harrogate Town|Wetherby Road|5000
England - League Two|MK Dons|Stadium MK|30500
England - League Two|Newport County|Rodney Parade|7850
England - League Two|Notts County|Meadow Lane|19841
England - League Two|Oldham Athletic|Boundary Park|13513
England - League Two|Salford City|Moor Lane|5108
England - League Two|Shrewsbury Town|New Meadow|9875
England - League Two|Swindon Town|County Ground|15728
England - League Two|Tranmere Rovers|Prenton Park|16789
England - League Two|Walsall|Bescot Stadium|11300
England - Premier League|AFC Bournemouth|Dean Court|11307
England - Premier League|Arsenal|Emirates Stadium|60704
England - Premier League|Aston Villa|Villa Park|43205
England - Premier League|Brentford|Brentford Community Stadium|17250
England - Premier League|Brighton & Hove Albion|Falmer Stadium|31876
England - Premier League|Burnley|Turf Moor|21990
England - Premier League|Chelsea|Stamford Bridge|40044
England - Premier League|Crystal Palace|Selhurst Park|25194
England - Premier League|Everton|Hill Dickinson Stadium|52769
England - Premier League|Fulham|Craven Cottage|28800
England - Premier League|Leeds United|Elland Road|37645
England - Premier League|Liverpool|Anfield|61276
England - Premier League|Manchester City|City of Manchester Stadium|52900
England - Premier League|Manchester United|Old Trafford|74244
England - Premier League|Newcastle United|St James' Park|52264
England - Premier League|Nottingham Forest|City Ground|31042
England - Premier League|Sunderland|Stadium of Light|48707
England - Premier League|Tottenham Hotspur|Tottenham Hotspur Stadium|62850
England - Premier League|West Ham United|London Stadium|62500
England - Premier League|Wolverhampton Wanderers|Molineux Stadium|31750
Finland - Veikkausliiga|HJK Helsinki|Bolt Arena|10770
France - Ligue 1|AJ Auxerre|Stade Abbé Deschamps|21379
France - Ligue 1|AS Monaco|Stade Louis II|18523
France - Ligue 1|Angers SCO|Stade Raymond Kopa|18752
France - Ligue 1|Brest|Stade Francis-Le Blé|15931
France - Ligue 1|FC Lorient|Stade du Moustoir|18890
France - Ligue 1|FC Metz|Stade Saint-Symphorien|28786
France - Ligue 1|FC Nantes|Stade de la Beaujoire|35322
France - Ligue 1|Le Havre|Stade Océane|25178
France - Ligue 1|Lille|Stade Pierre-Mauroy|50186
France - Ligue 1|OGC Nice|Allianz Riviera|35624
France - Ligue 1|Olympique Lyon|Groupama Stadium|59186
France - Ligue 1|Olympique Marseille|Stade Vélodrome|67394
France - Ligue 1|Paris FC|Stade Jean-Bouin|20000
France - Ligue 1|Paris Saint-Germain|Parc des Princes|47926
France - Ligue 1|RC Lens|Stade Bollaert-Delelis|37705
France - Ligue 1|RC Strasbourg|Stade de la Meinau|29230
France - Ligue 1|Rennes|Roazhon Park|29778
France - Ligue 1|Toulouse FC|Stadium de Toulouse|33150
France - Ligue 2|AS Nancy Lorraine|Stade Marcel Picot|20087
France - Ligue 2|AS Saint-Étienne|Stade Geoffroy Guichard|41965
France - Ligue 2|Amiens SC|Stade de la Licorne|12097
France - Ligue 2|Clermont Foot 63|Stade Gabriel Montpied|11980
France - Ligue 2|ESTAC Troyes|Stade de l'Aube|21684
France - Ligue 2|En Avant Guingamp|Stade de Roudourou|18378
France - Ligue 2|FC Annecy|Parc des Sports|15660
France - Ligue 2|Grenoble Foot 38|Stade des Alpes|20068
France - Ligue 2|Laval MFC|Stade Francis Le Basser|18607
France - Ligue 2|Le Mans FC|Stade Marie-Marvingt|25000
France - Ligue 2|Montpellier|Stade de la Mosson|32900
France - Ligue 2|Pau FC|Nouste Camp|4031
France - Ligue 2|Red Star FC|Stade Bauer|10000
France - Ligue 2|Rodez AF|Stade Paul Lignon|5955
France - Ligue 2|SC Bastia|Stade Armand Cesari|16078
France - Ligue 2|Stade de Reims|Stade Auguste-Delaune|21029
France - Ligue 2|US Boulogne|Stade de la Libération|9534
France - Ligue 2|USL Dunkerque|Stade Marcel Tribut|4933
Germany - 2. Bundesliga|1. FC Magdeburg|Avnet Arena|30098
Germany - 2. Bundesliga|1. FC Nürnberg|Max-Morlock-Stadion|49923
Germany - 2. Bundesliga|Arminia Bielefeld|Schüco-Arena|27332
Germany - 2. Bundesliga|Dynamo Dresden|Rudolf-Harbig-Stadion|32249
Germany - 2. Bundesliga|Eintracht Braunschweig|Eintracht-Stadion|23325
Germany - 2. Bundesliga|FC Schalke 04|Veltins-Arena|62271
Germany - 2. Bundesliga|Fortuna Düsseldorf|Merkur Spiel-Arena|54600
Germany - 2. Bundesliga|Greuther Fürth|Sportpark Ronhof Thomas Sommer|16626
Germany - 2. Bundesliga|Hannover 96|Heinz von Heiden Arena|49000
Germany - 2. Bundesliga|Hertha BSC|Olympiastadion|74649
Germany - 2. Bundesliga|Holstein Kiel|Holstein-Stadion|15034
Germany - 2. Bundesliga|Kaiserslautern|Fritz-Walter-Stadion|49327
Germany - 2. Bundesliga|Karlsruher SC|BBBank Wildpark|34302
Germany - 2. Bundesliga|Preußen Münster|LVM-Preußenstadion|14300
Germany - 2. Bundesliga|SC Paderborn 07|Home Deluxe Arena|15000
Germany - 2. Bundesliga|SV Darmstadt 98|Merck-Stadion am Böllenfalltor|17650
Germany - 2. Bundesliga|SV Elversberg|Waldstadion an der Kaiserlinde|10000
Germany - 2. Bundesliga|VfL Bochum 1848|Vonovia Ruhrstadion|26000
Germany - 3. Liga|1. FC Saarbrücken|Ludwigsparkstadion|16003
Germany - 3. Liga|1860 München|Grünwalder Stadion|15000
Germany - 3. Liga|Alemannia Aachen|Tivoli|32960
Germany - 3. Liga|Energie Cottbus|LEAG Energie Stadion|22528
Germany - 3. Liga|FC Erzgebirge Aue|eins Erzgebirgsstadion|16485
Germany - 3. Liga|FC Hansa Rostock|Ostseestadion|29000
Germany - 3. Liga|FC Ingolstadt 04|Audi Sportpark|15200
Germany - 3. Liga|FC Schweinfurt 05|Riedel Bau Arena|12000
Germany - 3. Liga|Jahn Regensburg|Jahnstadion Regensburg|15210
Germany - 3. Liga|MSV Duisburg|Schauinsland-Reisen-Arena|31514
Germany - 3. Liga|Rot-Weiss Essen|Stadion an der Hafenstraße|19962
Germany - 3. Liga|SC Verl|Sportclub Arena|5207
Germany - 3. Liga|SSV Ulm 1846|Donaustadion|17400
Germany - 3. Liga|TSG Hoffenheim II|Dietmar-Hopp-Stadion|6350
Germany - 3. Liga|TSV Havelse|Eilenriedestadion|5001
Germany - 3. Liga|VfB Stuttgart II|WIRmachenDRUCK Arena|10001
Germany - 3. Liga|VfL Osnabrück|Stadion an der Bremer Brücke|15741
Germany - 3. Liga|Viktoria Köln|Sportpark Höhenberg|8343
Germany - 3. Liga|Waldhof Mannheim|Carl-Benz-Stadion|24302
Germany - 3. Liga|Wehen Wiesbaden|BRITA-Arena|15295
Germany - Bundesliga|1. FC Heidenheim|Voith-Arena|15000
Germany - Bundesliga|1. FC Köln|RheinEnergieStadion|49698
Germany - Bundesliga|1. FC Union Berlin|Stadion An der Alten Försterei|22012
Germany - Bundesliga|1. FSV Mainz 05|MEWA Arena|33305
Germany - Bundesliga|Bayer Leverkusen|BayArena|30210
Germany - Bundesliga|Borussia Dortmund|Signal Iduna Park|81365
Germany - Bundesliga|Borussia Mönchengladbach|Borussia-Park|54057
Germany - Bundesliga|Eintracht Frankfurt|Deutsche Bank Park|59500
Germany - Bundesliga|FC Augsburg|WWK Arena|30660
Germany - Bundesliga|FC Bayern München|Allianz Arena|75024
Germany - Bundesliga|FC St. Pauli|Millerntor-Stadion|29546
Germany - Bundesliga|Hamburger SV|Volksparkstadion|57000
Germany - Bundesliga|RB Leipzig|Red Bull Arena|47800
Germany - Bundesliga|SC Freiburg|Europa-Park Stadion|34700
Germany - Bundesliga|SV Werder Bremen|Weserstadion|42100
Germany - Bundesliga|TSG Hoffenheim|PreZero Arena|30150
Germany - Bundesliga|VfB Stuttgart|MHPArena|60058
Germany - Bundesliga|VfL Wolfsburg|Volkswagen Arena|30000
Greece - Super League|AEK Athens|Agia Sophia Stadium (OPAP Arena)|32500
Greece - Super League|Olympiacos FC|Karaiskakis Stadium|33334
Greece - Super League|PAOK FC|Toumba Stadium|28703
Greece - Super League|Panathinaikos|Leoforos Alexandras Stadium|16003
Hungary - NB I|Ferencvárosi TC|Groupama Aréna|22043
India - Indian Super League|Bengaluru FC|Sree Kanteerava Stadium|25810
India - Indian Super League|Chennaiyin FC|Marina Arena|40000
India - Indian Super League|East Bengal|Vivekananda Yuba Bharati Krirangan|85000
India - Indian Super League|FC Goa|Fatorda Stadium|19000
India - Indian Super League|Hyderabad FC|Jawaharlal Nehru Stadium (New Delhi)|60254
India - Indian Super League|Jamshedpur FC|JRD Tata Sports Complex|24424
India - Indian Super League|Kerala Blasters|Jawaharlal Nehru Stadium (Kochi)|40000
India - Indian Super League|Mohun Bagan SG|Vivekananda Yuba Bharati Krirangan|85000
India - Indian Super League|Mumbai City FC|Mumbai Football Arena|7000
India - Indian Super League|NorthEast United|Indira Gandhi Athletic Stadium|21600
India - Indian Super League|Punjab FC|Jawaharlal Nehru Stadium (New Delhi)|60254
Italy - Serie A|AC Milan|San Siro|75710
Italy - Serie A|Atalanta|Stadio di Bergamo|23439
Italy - Serie A|Bologna|Stadio Renato Dall'Ara|38279
Italy - Serie A|Cagliari|Unipol Domus|16416
Italy - Serie A|Como|Stadio Giuseppe Sinigaglia|13602
Italy - Serie A|Cremonese|Stadio Giovanni Zini|20641
Italy - Serie A|Fiorentina|Stadio Artemio Franchi|43118
Italy - Serie A|Genoa|Stadio Luigi Ferraris|33205
Italy - Serie A|Hellas Verona|Stadio Marcantonio Bentegodi|31713
Italy - Serie A|Inter|San Siro|75710
Italy - Serie A|Juventus|Allianz Stadium|41507
Italy - Serie A|Lazio|Stadio Olimpico|70634
Italy - Serie A|Lecce|Stadio Via del Mare-Ettore Giardiniero|30354
Italy - Serie A|Napoli|Stadio Diego Armando Maradona|54732
Italy - Serie A|Parma|Stadio Ennio Tardini|22352
Italy - Serie A|Pisa|Cetilar Arena|12508
Italy - Serie A|Roma|Stadio Olimpico|70634
Italy - Serie A|Sassuolo|Mapei Stadium – Città del Tricolore|21515
Italy - Serie A|Torino|Stadio Olimpico Grande Torino|28177
Italy - Serie A|Udinese|Bluenergy Stadium|25132
Italy - Serie B|Avellino|Stadio Partenio-Adriano Lombardi|26000
Italy - Serie B|Bari|Stadio San Nicola|58270
Italy - Serie B|Carrarese Calcio|Stadio dei Marmi - IV Olimpionici Azzurri|4194
Italy - Serie B|Catanzaro|Stadio Nicola Ceravolo|14650
Italy - Serie B|Cesena|Orogel Stadium - Dino Manuzzi|20194
Italy - Serie B|Empoli|Stadio Carlo Castellani – Computer Gross Arena|16284
Italy - Serie B|Entella|Stadio Enrico Sannazzari|5587
Italy - Serie B|Frosinone|Stadio Benito Stirpe|16227
Italy - Serie B|Mantova|Stadio Danilo Martelli|14884
Italy - Serie B|Modena|Stadio Alberto Braglia|21151
Italy - Serie B|Monza|U-Power Stadium|17102
Italy - Serie B|Padova|Stadio Euganeo|32420
Italy - Serie B|Palermo|Stadio Renzo Barbera|36365
Italy - Serie B|Pescara|Stadio Adriatico – Giovanni Cornacchia|20476
Italy - Serie B|Reggiana|MAPEI Stadium - Città del Tricolore|21525
Italy - Serie B|SS Juve Stabia|Stadio Romeo Menti|7642
Italy - Serie B|Sampdoria|Stadio Luigi Ferraris|33205
Italy - Serie B|Spezia|Stadio Alberto Picco|12273
Italy - Serie B|Südtirol|Stadio Marco Druso|5539
Italy - Serie B|Venezia|Stadio Pier Luigi Penzo|12048
Korea Republic - K League 1|Daegu FC|DGB Daegu Bank Park|12415
Korea Republic - K League 1|Daejeon Hana|Daejeon World Cup Stadium|40903
Korea Republic - K League 1|FC Anyang|Anyang Stadium|17143
Korea Republic - K League 1|FC Seoul|Seoul World Cup Stadium|66704
Korea Republic - K League 1|Gangwon FC|Gangneung Stadium|22333
Korea Republic - K League 1|Gimcheon Sangmu|Gimcheon Stadium|25000
Korea Republic - K League 1|Gwangju FC|Gwangju World Cup Stadium|40245
Korea Republic - K League 1|Jeju United|Jeju World Cup Stadium|29791
Korea Republic - K League 1|Jeonbuk Hyundai|Jeonju World Cup Stadium|42477
Korea Republic - K League 1|Pohang Steelers|Pohang Steel Yard|17443
Korea Republic - K League 1|Suwon FC|Suwon Stadium|11808
Korea Republic - K League 1|Ulsan HD FC|Ulsan Munsu Football Stadium|44102
Netherlands - Eredivisie|AZ Alkmaar|AFAS Stadion|19478
Netherlands - Eredivisie|Ajax|Johan Cruyff Arena|55865
Netherlands - Eredivisie|Excelsior|Van Donge & De Roo Stadion|4500
Netherlands - Eredivisie|FC Groningen|Euroborg|22550
Netherlands - Eredivisie|FC Twente|De Grolsch Veste|30205
Netherlands - Eredivisie|FC Utrecht|Stadion Galgenwaard|23750
Netherlands - Eredivisie|FC Volendam|Kras Stadion|7384
Netherlands - Eredivisie|Feyenoord|De Kuip|47500
Netherlands - Eredivisie|Fortuna Sittard|Fortuna Sittard Stadion|10300
Netherlands - Eredivisie|Go Ahead Eagles|De Adelaarshorst|10000
Netherlands - Eredivisie|Heracles Almelo|Asito Stadion|12080
Netherlands - Eredivisie|NAC Breda|Rat Verlegh Stadion|19000
Netherlands - Eredivisie|NEC Nijmegen|Goffertstadion|12500
Netherlands - Eredivisie|PEC Zwolle|MAC³PARK Stadion|13250
Netherlands - Eredivisie|PSV Eindhoven|Philips Stadion|36500
Netherlands - Eredivisie|SC Heerenveen|Abe Lenstra Stadion|27224
Netherlands - Eredivisie|SC Telstar|BUKO Stadion|5338
Netherlands - Eredivisie|Sparta Rotterdam|Spartastadion Het Kasteel|11000
Norway - Eliteserien|Bryne FK|Bryne Stadion|5000
Norway - Eliteserien|FK Bodø/Glimt|Aspmyra Stadion|8200
Norway - Eliteserien|FK Haugesund|Haugesund Sparebank Arena|8983
Norway - Eliteserien|Fredrikstad FK|Fredrikstad Stadion|12560
Norway - Eliteserien|HamKam Fotball|Briskeby Stadion|8068
Norway - Eliteserien|KFUM-Kameratene|KFUM Arena|3300
Norway - Eliteserien|Kristiansund BK|Nordmøre Stadion|4364
Norway - Eliteserien|Molde FK|Aker Stadion|11249
Norway - Eliteserien|Rosenborg BK|Lerkendal Stadion|21423
Norway - Eliteserien|SK Brann|Brann Stadion|17500
Norway - Eliteserien|Sandefjord|Jotun Arena|6582
Norway - Eliteserien|Sarpsborg 08|Sarpsborg Stadion|8022
Norway - Eliteserien|Strømsgodset IF|Marienlyst Stadion|8935
Norway - Eliteserien|Tromsø IL|Romssa Arena|6691
Norway - Eliteserien|Viking FK|Lyse Arena|15900
Norway - Eliteserien|Vålerenga Fotball|Intility Arena|16556
Poland - Ekstraklasa|Arka Gdynia|GOSiR Stadium|15139
Poland - Ekstraklasa|Bruk-Bet Termalica|Bruk-Bet Stadium|4666
Poland - Ekstraklasa|Cracovia|Marshal Józef Piłsudski Stadium|15016
Poland - Ekstraklasa|GKS Katowice|Arena Katowice|15048
Poland - Ekstraklasa|Górnik Zabrze|Ernest Pohl Stadium|28236
Poland - Ekstraklasa|Jagiellonia|Chorten Arena|22372
Poland - Ekstraklasa|Korona Kielce|Exbud Arena|15700
Poland - Ekstraklasa|Lech Poznań|Enea Stadium|42837
Poland - Ekstraklasa|Lechia Gdańsk|Polsat Plus Arena Gdańsk|41620
Poland - Ekstraklasa|Legia Warszawa|Polish Army Stadium|31006
Poland - Ekstraklasa|Motor Lublin|Motor Lublin Arena|15247
Poland - Ekstraklasa|Piast Gliwice|Piotr Wieczorek Stadium|9913
Poland - Ekstraklasa|Pogoń Szczecin|Florian Krygier Stadium|21163
Poland - Ekstraklasa|Radomiak Radom|Czachor Brothers Stadium|14440
Poland - Ekstraklasa|Raków Częstochowa|Miejski Stadion Piłkarski Raków|5500
Poland - Ekstraklasa|Widzew Łódź|Widzew Łódź Stadium|18018
Poland - Ekstraklasa|Wisła Płock|Kazimierz Górski Orlen Stadium|15004
Poland - Ekstraklasa|Zagłębie Lubin|KGHM Zagłębie Arena|16086
Portugal - Primeira Liga|AVS|Estádio do Clube Desportivo das Aves|6230
Portugal - Primeira Liga|Arouca|Estádio Municipal de Arouca|5000
Portugal - Primeira Liga|Benfica|Estádio da Luz|68100
Portugal - Primeira Liga|Braga|Estádio Municipal de Braga|30286
Portugal - Primeira Liga|CD Tondela|Estádio João Cardoso|5000
Portugal - Primeira Liga|Casa Pia AC|Estádio Municipal de Rio Maior|7000
Portugal - Primeira Liga|Estoril Praia|Estádio António Coimbra da Mota|5094
Portugal - Primeira Liga|Estrela Amadora|Estádio José Gomes|9288
Portugal - Primeira Liga|FC Alverca|Complexo Desportivo FC Alverca|6932
Portugal - Primeira Liga|FC Famalicão|Estádio Municipal de Famalicão|5186
Portugal - Primeira Liga|Gil Vicente|Estádio Cidade de Barcelos|12046
Portugal - Primeira Liga|Moreirense FC|Estádio Comendador Joaquim de Almeida Freitas|6150
Portugal - Primeira Liga|Nacional da Madeira|Estádio da Madeira|5200
Portugal - Primeira Liga|Porto|Estádio do Dragão|50033
Portugal - Primeira Liga|Rio Ave FC|Estádio dos Arcos|5300
Portugal - Primeira Liga|Santa Clara|Estádio de São Miguel|12500
Portugal - Primeira Liga|Sporting CP|Estádio José Alvalade|52095
Portugal - Primeira Liga|Vitória Guimarães|Estádio D. Afonso Henriques|30029
Republic of Ireland - Premier Division|Bohemians|Dalymount Park|4500
Republic of Ireland - Premier Division|Cork City|Turners Cross|7485
Republic of Ireland - Premier Division|Derry City|Ryan McBride Brandywell Stadium|6242
Republic of Ireland - Premier Division|Drogheda United|Sullivan and Lambe Park|3500
Republic of Ireland - Premier Division|Galway United|Eamonn Deacy Park|5000
Republic of Ireland - Premier Division|Shamrock Rovers|Tallaght Stadium|10500
Republic of Ireland - Premier Division|Shelbourne|Tolka Park|6450
Republic of Ireland - Premier Division|Sligo Rovers|The Showgrounds|3873
Republic of Ireland - Premier Division|St Patrick's Athletic|Richmond Park|5500
Republic of Ireland - Premier Division|Waterford|RSC|5160
Romania - Liga I|CFR 1907 Cluj|Dr. Constantin Rădulescu Stadium|22198
Romania - Liga I|FC Argeș|Orășenesc Stadium (Mioveni)|11000
Romania - Liga I|FC Botoșani|Botoșani Municipal Stadium|7782
Romania - Liga I|FC Dinamo 1948|Arcul de Triumf Stadium|8207
Romania - Liga I|FC Hermannstadt|Sibiu Municipal Stadium|12363
Romania - Liga I|FC Metaloglobus|Clinceni Stadium|4500
Romania - Liga I|FC Petrolul|Ilie Oană Stadium|15073
Romania - Liga I|FC Rapid 1923|Superbet Arena-Giulești|14047
Romania - Liga I|FCSB|Arena Națională|55634
Romania - Liga I|FK Csíkszereda|Miercurea Ciuc Municipal Stadium|4000
Romania - Liga I|Farul Constanța|Gheorghe Hagi Academy Central Stadium (Ovidiu)|4554
Romania - Liga I|SC Oțelul Galați|Oțelul Stadium|13500
Romania - Liga I|UTA Arad|Francisc von Neuman Stadium|11500
Romania - Liga I|Unirea Slobozia|1 Mai Stadium|6000
Romania - Liga I|Universitatea Cluj|Cluj Arena|30355
Romania - Liga I|Universitatea Craiova|Ion Oblemenco Stadium|30983
Saudi Arabia - Saudi Pro League|Al Ahli|King Abdullah Sports City Stadium|60342
Saudi Arabia - Saudi Pro League|Al Ettifaq|EGO Stadium|12984
Saudi Arabia - Saudi Pro League|Al Fateh|Maydan Tamweel Aloula|11851
Saudi Arabia - Saudi Pro League|Al Fayha|Majmaah Sports City Stadium|6843
Saudi Arabia - Saudi Pro League|Al Hazem|Al-Hazem Club Stadium|5100
Saudi Arabia - Saudi Pro League|Al Hilal|Kingdom Arena|26090
Saudi Arabia - Saudi Pro League|Al Ittihad|King Abdullah Sports City Stadium|60342
Saudi Arabia - Saudi Pro League|Al Khaleej|Prince Mohamed bin Fahd Stadium|22042
Saudi Arabia - Saudi Pro League|Al Kholood|Al-Hazem Club Stadium|5100
Saudi Arabia - Saudi Pro League|Al Najmah|King Abdullah Sports City Stadium (Buraidah)|30180
Saudi Arabia - Saudi Pro League|Al Nassr|Al-Awwal Park|26004
Saudi Arabia - Saudi Pro League|Al Okhdood|Prince Hathloul bin Abdulaziz Sports City Stadium|12000
Saudi Arabia - Saudi Pro League|Al Qadsiah|Prince Mohamed bin Fahd Stadium|22042
Saudi Arabia - Saudi Pro League|Al Riyadh|SHG Arena|13537
Saudi Arabia - Saudi Pro League|Al Shabab|SHG Arena|13537
Saudi Arabia - Saudi Pro League|Al Taawoun|King Abdullah Sports City Stadium (Buraidah)|30180
Saudi Arabia - Saudi Pro League|Damac|Prince Sultan bin Abdulaziz Sports City Stadium|25000
Saudi Arabia - Saudi Pro League|Neom|King Khalid Sport City Stadium|12000
Scotland - Premiership|Aberdeen|Pittodrie Stadium|19274
Scotland - Premiership|Celtic|Celtic Park|60411
Scotland - Premiership|Dundee FC|Dens Park|11775
Scotland - Premiership|Dundee United|Tannadice Park|14223
Scotland - Premiership|Falkirk|Falkirk Stadium|7937
Scotland - Premiership|Heart of Midlothian|Tynecastle Park|19852
Scotland - Premiership|Hibernian|Easter Road|20421
Scotland - Premiership|Kilmarnock|Rugby Park|15003
Scotland - Premiership|Livingston|Almondvale Stadium|9713
Scotland - Premiership|Motherwell|Fir Park|13677
Scotland - Premiership|Rangers|Ibrox Stadium|51700
Scotland - Premiership|St Mirren|St Mirren Park|8000
South America - Copa Libertadores (clubs)|Alianza Lima|Estadio Alejandro Villanueva|35938
South America - Copa Libertadores (clubs)|Atlético Nacional|Estadio Atanasio Girardot|44826
South America - Copa Libertadores (clubs)|Barcelona SC|Estadio Monumental Banco Pichincha|59283
South America - Copa Libertadores (clubs)|Bolívar|Estadio Hernando Siles|41143
South America - Copa Libertadores (clubs)|Bucaramanga|Estadio Américo Montanini|28000
South America - Copa Libertadores (clubs)|Carabobo FC|Estadio Misael Delgado|10400
South America - Copa Libertadores (clubs)|Cerro Porteño|Estadio General Pablo Rojas|45000
South America - Copa Libertadores (clubs)|Colo-Colo|Estadio Monumental David Arellano|47347
South America - Copa Libertadores (clubs)|Deportivo Táchira|Estadio Polideportivo de Pueblo Nuevo|42500
South America - Copa Libertadores (clubs)|Independiente del Valle|Estadio Banco Guayaquil|12000
South America - Copa Libertadores (clubs)|LDU Quito|Estadio Rodrigo Paz Delgado|41575
South America - Copa Libertadores (clubs)|Libertad|Estadio Tigo La Huerta|15000
South America - Copa Libertadores (clubs)|Nacional da Madeira|Gran Parque Central|38000
South America - Copa Libertadores (clubs)|Olimpia|Estadio Defensores del Chaco|34451
South America - Copa Libertadores (clubs)|Peñarol|Estadio Campeón del Siglo|40000
South America - Copa Libertadores (clubs)|San Antonio|Estadio Dr. Carlos Villegas|17000
South America - Copa Libertadores (clubs)|Sporting Cristal|Estadio Alberto Gallardo|11600
South America - Copa Libertadores (clubs)|Universidad de Chile|Estadio Nacional Julio Martínez Prádanos|48665
South America - Copa Libertadores (clubs)|Universitario|Estadio Monumental|80093
South America - Copa Sudamericana (clubs)|América de Cali|Estadio Olímpico Pascual Guerrero|38000
South America - Copa Sudamericana (clubs)|Atlético Grau|Estadio Campeones del 36|12000
South America - Copa Sudamericana (clubs)|Boston River|Estadio Campeones Olímpicos|5124
South America - Copa Sudamericana (clubs)|Caracas FC|Estadio Olímpico de la UCV|23940
South America - Copa Sudamericana (clubs)|Cerro Largo|Estadio Arquitecto Antonio Eleuterio Ubilla|9000
South America - Copa Sudamericana (clubs)|Cienciano|Estadio Inca Garcilaso de la Vega|45056
South America - Copa Sudamericana (clubs)|Deportes Iquique|Estadio Tierra de Campeones|13171
South America - Copa Sudamericana (clubs)|FBC Melgar|Estadio Monumental Virgen de Chapi|40370
South America - Copa Sudamericana (clubs)|GV San José|Estadio Jesús Bermúdez|33000
South America - Copa Sudamericana (clubs)|Guaraní|Estadio Rogelio Livieres|8000
South America - Copa Sudamericana (clubs)|Mushuc Runa|Estadio Olímpico Fernando Guerrero (Riobamba)|14400
South America - Copa Sudamericana (clubs)|Nacional Potosí|Estadio Víctor Agustín Ugarte|29210
South America - Copa Sudamericana (clubs)|Once Caldas|Estadio Palogrande|32000
South America - Copa Sudamericana (clubs)|Palestino|Estadio Municipal de La Cisterna|8500
South America - Copa Sudamericana (clubs)|Puerto Cabello|Complejo Deportivo Socialista|7000
South America - Copa Sudamericana (clubs)|Racing Club|Estadio Osvaldo Roberto|8500
South America - Copa Sudamericana (clubs)|Sportivo Luqueño|Estadio Feliciano Cáceres|24000
South America - Copa Sudamericana (clubs)|Universidad Católica (Ecuador)|Estadio Olímpico Atahualpa|35742
South America - Copa Sudamericana (clubs)|Unión Española|Estadio Santa Laura|19000
Spain - La Liga|Athletic Bilbao|Estadio San Mamés|53289
Spain - La Liga|Atlético de Madrid|Estadio Riyadh Air Metropolitano|70692
Spain - La Liga|CA Osasuna|Estadio El Sadar|23576
Spain - La Liga|Celta Vigo|Estadio ABANCA Balaídos|24870
Spain - La Liga|Deportivo Alavés|Campo de Fútbol de Mendizorrotza|19840
Spain - La Liga|Elche CF|Estadio Martínez Valero|31388
Spain - La Liga|FC Barcelona|Camp Nou|62652
Spain - La Liga|Getafe CF|Estadio Coliseum|16500
Spain - La Liga|Girona FC|Estadio Municipal de Montilivi|14624
Spain - La Liga|Levante UD|Estadio Ciutat de València|26354
Spain - La Liga|RCD Espanyol|RCDE Stadium|37776
Spain - La Liga|RCD Mallorca|Estadi Mallorca Son Moix|23142
Spain - La Liga|Rayo Vallecano|Campo de Fútbol de Vallecas|14708
Spain - La Liga|Real Betis|Estadio Olímpico de la Cartuja|70000
Spain - La Liga|Real Madrid|Santiago Bernabéu|83186
Spain - La Liga|Real Oviedo|Estadio Carlos Tartiere|30500
Spain - La Liga|Real Sociedad|Reale Arena|39313
Spain - La Liga|Sevilla FC|Estadio Ramón Sánchez-Pizjuán|43883
Spain - La Liga|Valencia CF|Camp de Mestalla|49430
Spain - La Liga|Villarreal CF|Estadio de la Cerámica|23008
Spain - La Liga 2|AD Ceuta FC|Estadio Alfonso Murube|6500
Spain - La Liga 2|Albacete BP|Estadio Carlos Belmonte|17524
Spain - La Liga 2|Burgos CF|Estadio El Plantío|12194
Spain - La Liga 2|CD Castellón|Estadio SkyFi Castàlia|15500
Spain - La Liga 2|CD Leganés|Estadio Ontime Butarque|12450
Spain - La Liga 2|CD Mirandés|Estadio Municipal de Anduva|5759
Spain - La Liga 2|Cultural Leonesa|Estadio Reino de León|13346
Spain - La Liga 2|Cádiz CF|JP Financial Estadio|20724
Spain - La Liga 2|Córdoba CF|Estadio Bahrain Victorious Nuevo Arcángel de Córdoba|20989
Spain - La Liga 2|Deportivo La Coruña|Estadio ABANCA-RIAZOR|32660
Spain - La Liga 2|FC Andorra|Nou Estadi Encamp|5108
Spain - La Liga 2|Granada CF|Estadio Nuevo Los Cármenes|19189
Spain - La Liga 2|Málaga CF|La Rosaleda Stadium|30044
Spain - La Liga 2|Racing Santander|Stadium El Sardinero|22222
Spain - La Liga 2|Real Sociedad B|Estadio Zubieta|4000
Spain - La Liga 2|Real Valladolid|Estadio Municipal José Zorrilla|27618
Spain - La Liga 2|Real Zaragoza|Ibercaja Stadium|20000
Spain - La Liga 2|SD Eibar|Estadio Municipal de Ipurua|8164
Spain - La Liga 2|SD Huesca|Estadio El Alcoraz|9100
Spain - La Liga 2|Sporting Gijón|Estadio El Molinón-Enrique Castro ""Quini""|29371
Spain - La Liga 2|UD Almería|UD Almería Stadium|15000
Spain - La Liga 2|UD Las Palmas|Estadio Gran Canaria|32392
Sweden - Allsvenskan|AIK|Nationalarenan (Strawberry Arena)|50000
Sweden - Allsvenskan|BK Häcken|Bravida Arena|6316
Sweden - Allsvenskan|Brommapojkarna|Grimsta IP|5000
Sweden - Allsvenskan|Degerfors IF|Stora Valla|5880
Sweden - Allsvenskan|Djurgårdens IF|3Arena|30000
Sweden - Allsvenskan|GAIS|Gamla Ullevi|18454
Sweden - Allsvenskan|Halmstads BK|Örjans Vall|10873
Sweden - Allsvenskan|Hammarby IF|3Arena|30000
Sweden - Allsvenskan|IF Elfsborg|Borås Arena|16200
Sweden - Allsvenskan|IFK Göteborg|Gamla Ullevi|18454
Sweden - Allsvenskan|IFK Norrköping|Nya Parken|16000
Sweden - Allsvenskan|IFK Värnamo|Finnvedsvallen|5000
Sweden - Allsvenskan|IK Sirius|Studenternas IP|10522
Sweden - Allsvenskan|Malmö FF|Eleda Stadion|22500
Sweden - Allsvenskan|Mjällby AIF|Strandvallen|7500
Sweden - Allsvenskan|Östers IF|Spiris Arena|12000
Switzerland - Super League|BSC Young Boys|Stadion Wankdorf|31120
Switzerland - Super League|FC Basel 1893|St. Jakob-Park|37994
Switzerland - Super League|FC Lugano|Stadio Cornaredo|6390
Switzerland - Super League|FC Luzern|Swissporarena|16490
Switzerland - Super League|FC Sion|Stade de Tourbillon|14283
Switzerland - Super League|FC St. Gallen|Kybunpark|19455
Switzerland - Super League|FC Thun|Stockhorn Arena|10000
Switzerland - Super League|FC Winterthur|Stadion Schützenwiese|8400
Switzerland - Super League|FC Zürich|Letzigrund|26105
Switzerland - Super League|GC Zürich|Letzigrund|26103
Switzerland - Super League|Lausanne-Sport|Stade de la Tuilière|12544
Switzerland - Super League|Servette FC|Stade de Genève|28833
Turkey - Süper Lig|Alanyaspor|Alanya Oba Stadium|9789
Turkey - Süper Lig|Antalyaspor|Corendon Airlines Park|29307
Turkey - Süper Lig|Beşiktaş|Tüpraş Stadium|42445
Turkey - Süper Lig|Eyüpspor|Recep Tayyip Erdoğan Stadium|13797
Turkey - Süper Lig|Fatih Karagümrük|Atatürk Olympic Stadium|77563
Turkey - Süper Lig|Fenerbahçe|Chobani Stadium|47430
Turkey - Süper Lig|Galatasaray|Rams Park|53978
Turkey - Süper Lig|Gaziantep FK|Gaziantep Stadium|30320
Turkey - Süper Lig|Gençlerbirliği|Eryaman Stadium|20000
Turkey - Süper Lig|Göztepe|Gürsel Aksel Stadium|20756
Turkey - Süper Lig|Kasımpaşa|Recep Tayyip Erdoğan Stadium|13797
Turkey - Süper Lig|Kayserispor|RHG Enertürk Enerji Stadium|32856
Turkey - Süper Lig|Kocaelispor|Kocaeli Stadium|34829
Turkey - Süper Lig|Konyaspor|Konya Metropolitan Municipality Stadium|41600
Turkey - Süper Lig|Samsunspor|Samsun 19 Mayıs Stadium|33303
Turkey - Süper Lig|Trabzonspor|Papara Park|40980
Turkey - Süper Lig|Çaykur Rizespor|Rize City Stadium|14850
Turkey - Süper Lig|İstanbul Başakşehir|Başakşehir Fatih Terim Stadium|17067
Ukraine - Premier Liga|Dynamo Kyiv|Valeriy Lobanovskyi Dynamo Stadium|16873
Ukraine - Premier Liga|Shakhtar Donetsk|Arena Lviv|34725
United Arab Emirates - UAE Pro League|Al Ain FC|Hazza bin Zayed Stadium|25965
United States - MLS|Atlanta United|Mercedes-Benz Stadium|42500
United States - MLS|Austin FC|Q2 Stadium|20738
United States - MLS|CF Montréal|Saputo Stadium|19619
United States - MLS|Charlotte FC|Bank of America Stadium|38000
United States - MLS|Chicago Fire FC|Soldier Field|24955
United States - MLS|Colorado Rapids|Dick's Sporting Goods Park|18061
United States - MLS|Columbus Crew|Lower.com Field|20011
United States - MLS|D.C. United|Audi Field|20000
United States - MLS|FC Cincinnati|TQL Stadium|26000
United States - MLS|FC Dallas|Toyota Stadium|20500
United States - MLS|Houston Dynamo|Shell Energy Stadium|22039
United States - MLS|Inter Miami CF|Chase Stadium|21550
United States - MLS|LA Galaxy|Dignity Health Sports Park|27000
United States - MLS|LAFC|BMO Stadium|22000
United States - MLS|Minnesota United|Allianz Field|19400
United States - MLS|Nashville SC|Geodis Park|30000
United States - MLS|New England Revolution|Gillette Stadium|20000
United States - MLS|New York City FC|Yankee Stadium|28743
United States - MLS|New York Red Bulls|Sports Illustrated Stadium|25000
United States - MLS|Orlando City|Inter&Co Stadium|25500
United States - MLS|Philadelphia Union|Subaru Park|18500
United States - MLS|Portland Timbers|Providence Park|25218
United States - MLS|Real Salt Lake|America First Field|20213
United States - MLS|San Diego FC|Snapdragon Stadium|35000
United States - MLS|San Jose Earthquakes|PayPal Park|18000
United States - MLS|Seattle Sounders|Lumen Field|37722
United States - MLS|Sporting KC|Children's Mercy Park|18467
United States - MLS|St. Louis CITY SC|Energizer Park|22423
United States - MLS|Toronto FC|BMO Field|28351
United States - MLS|Vancouver Whitecaps|BC Place|22120";
    }
}
