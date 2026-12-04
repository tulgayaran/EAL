# FM27_Oyun.dat — üretim raporu

```
Elle değer düzeltmesi (Data/FM27/duzeltme/oyuncu_degerleri.csv): 3 oyuncu — Ousmane Dembélé €330.54M → €230.66M; Unai Simón €285.32M → €145.07M; Désiré Doué €304.5M → €250M.
Değer tahmini: en yakın 12 oyuncunun ortancası (60011 oyuncu arasından). Denetim (15003 oyuncu, kendisi dışarıda): tipik hata ×1.59 (ortanca), ×4.12 (%90).
Oyun dosyası: Assets/StreamingAssets/FM27_Oyun.dat — 66217 oyuncu (A takım 41187, alt takım 25030), 1691 kulüp, 109 lig; 84 sütun; düz metin 24.4 MB, paketli (sıkıştırılmış + şifreli) 7.4 MB.
Serbest oyuncular: 1294 kulüpsüz satır (Serbest.csv'nin 36802 oyuncusundan OVR ≥ 65); oyun OVR ≥ 70 olanları yükler: 145 oyuncu.
U18 dosyası: Assets/StreamingAssets/FM27_U18.dat — 11043 genç, 797 kulüp; kulübü oyun dosyasında olan 10817 genç (690 kulüp); giriş yılına göre: 2027: 3422 · 2028: 4806 · 2029: 2815; düz metin 3.8 MB, paketli 1.1 MB.
Personel dosyası: Assets/StreamingAssets/FM27_Personel.dat — 31781 kişi (coach 17313, gk coach 3299, fitness 3369, physio 4781, scout 3019); kulübü oyun dosyasında olan 26049, olmayan 5732 (havuz); 29 sütun; düz metin 4.9 MB, paketli 1.6 MB.
  Yıldız (kalite / 40; rolün işine göre — genel koçta beş alanın en iyi ikisi):  rol        5★   4½★    4★   3–3½★  2–2½★   <2★   ortanca maaş 4–5★ / 3–3½★ / 2–2½★ (€)
    Coach                  2    23   295    3999   9791  3203     260,024 /  82,761 /  34,215
    Goalkeeping Coach      8    17   159     959   1839   317      92,924 /  49,303 /  23,357
    Fitness Coach         19    38   317    1054   1537   404      81,309 /  40,970 /  21,969
    Physiotherapist      226   135   692    1776   1558   394      63,128 /  44,190 /  20,958
    Scout                 13    45   399    1527    865   170     108,454 /  63,128 /  30,365
  Maaş: FM27'deki maaş (yıllık €); kayıtta maaşı olmayan 1096 kişiye rolünün ve yıldız bandının ortancası. En yüksek: Simone Inzaghi (Al Hilal) €27.1M · Diego Simeone (Atlético de Madrid) €22.9M · Oliver Glasner (Nottingham Forest) €15.8M · Xabi Alonso (Chelsea) €13.3M · Andoni Iraola (Liverpool) €12M.
Kulüp dosyası: Assets/StreamingAssets/FM27_Kulupler.dat — 1691 kulüp; itibarı olan 1691, FM27 kapasitesi olan 804; stad: gerçek stad tablosunda 582, tabloda olmayıp FM27 kapasitesiyle 415, kapasitesi kadro değerinden üretilecek 694 (FM27 kapasitesi 1000'in altında olduğu için sayılmayan 25); 5 sütun; düz metin 97 kB, paketli 26 kB.
Lig kataloğu: Assets/StreamingAssets/FM27_Ligler.csv — 109 satır: zorunlu 4, seçmeli 102, yalnız kupa kulübü 3; 50 ülke.
  En küçük dünya (yalnız zorunlu ligler + kupa kulüpleri): 226 kulüp, A takım 5789 + alt takım 4551 = 10340 oyuncu.
  En büyük dünya (bütün ligler): 106 lig, 1691 kulüp, A takım 41187 + alt takım 25030 = 66217 oyuncu.
  Kupa kulübü adları: 98; dosyada bulunan 96; bulunmayan 2 (Hapoel Be'er-Sheva, NK Celje).
  Avrupa kupalarının kura havuzu (ligi seçilmese de yüklenen en kuvvetli kulüpler; yer sayısı + 3): 119 kulüp, 22 ülke; kupa kulübü adlarında olmayan 46.
Değer: FM'den 60011, tahmin 6206. Maaşı boş 2774, sözleşme bitişi boş 2742. Ana mevkinin yanında natural (FM 18–20) mevki: 17430; yazılmayan kaleci ↔ saha puanı: 45. Kanat bek puanı (WBR / WBL, 2 ve üstü): 19777 yer; ana mevkisi FM'de kanat bek olan 975 oyuncu (oyunda ana mevkisi bek).
Kalibrasyon: 58 düğüm (ayar dosyasına yazılmadı).
  OvrCalibRaw=23.31,31.59,33.69,35.55,38.01,40.64,42.22,43.39,44.3,45.05,45.78,46.35,46.9,47.4,47.9,48.35,48.78,49.16,49.57,49.95,50.3,50.69,51.05,51.4,51.75,52.1,52.43,52.75,53.1,53.43,53.75,54.1,54.42,54.75,55.1,55.47,55.85,56.2,56.6,57,57.4,57.8,58.25,58.7,59.2,59.7,60.21,60.8,61.5,62.3,63.3,64.6,66.75,68.79,70.65,73.14,75.34,84.1
  OvrCalibOvr=37.4,40.9,42.4,44.1,46.8,49.7,51.2,52.1,52.6,53.5,54.1,54.1,55,55.6,55.6,56.2,56.8,57,57,57.6,57.9,58.5,58.5,59.1,59.4,60,60,60.6,60.9,61.5,61.5,62,62.6,62.9,63.2,63.5,64.1,64.4,64.7,65.3,65.9,66.2,66.5,67,67.3,67.9,68.5,69.1,69.7,70.3,71.5,72.6,74.7,76.7,78.5,80.9,82.9,91.4
Yükleme: 66362 oyuncu (A takım 41332, alt takım 25030), 1691 kulüp, 109 lig; kapsam dışı satır 0, atlanan satır 0; havuz kulübü 0 (0 oyuncu; süzgeci geçemeyen satır 0); serbest oyuncu 145 (yüklenmeyen 1149); değer FM'den 60011 + tahmin 6351, maaş FM'den 63443, sözleşme bitişi FM'den 63475
OVR = CA'nın karşılığı (35 + 0.294 × CA). Niteliklerden hesaplanan OVR ile farkı (kişisel düzeltme): ortalama mutlak 2.06; |fark| ≤ 2: %67.5, ≤ 4: %90.9; en büyük 15.
  mevki   oyuncu  ort. fark  ort. mutlak
  GK       7104      +0.23        1.55
  RB       5038      +1.64        2.18
  LB       4958      +1.54        2.12
  CB      11518      -1.02        1.84
  CDM      5222      -0.01        1.96
  CM       8471      +0.24        1.99
  CAM      4435      +0.17        2.39
  RM        760      +0.43        2.14
  LM        609      +0.41        2.01
  RW       4641      -0.32        2.19
  LW       4716      -0.28        2.13
  ST       8890      -0.59        2.48
Yıldız dağılımı (oyun başı; CA / gerçek PA):
  5.0★  CA      0   PA      6
  4.5★  CA     12   PA     55
  4.0★  CA     42   PA    279
  3.5★  CA    163   PA    950
  3.0★  CA    849   PA   3761
  2.5★  CA   2707   PA  10670
  2.0★  CA   7984   PA  16489
  1.5★  CA  12811   PA  17334
  1.0★  CA  41794   PA  16818
En yüksek 15 (OVR · CA · potansiyel · değer · yıllık maaş):
  Kylian Mbappé              ST    27  OVR 91  CA 192  pot 93  ★★★★½    €227.9M             €36.4M
  Harry Kane                 ST    32  OVR 90  CA 188  pot 91  ★★★★½   €147.57M (tahmin)   €25.25M
  Erling Haaland             ST    25  OVR 90  CA 187  pot 92  ★★★★½   €217.32M            €29.83M
  Ousmane Dembélé            ST    29  OVR 90  CA 186  pot 90  ★★★★½   €230.66M            €18.96M
  Michael Olise              RW    24  OVR 89  CA 185  pot 91  ★★★★½   €230.84M            €14.04M
  Declan Rice                CDM   27  OVR 89  CA 182  pot 89  ★★★★½      €177M            €15.78M
  Thibaut Courtois           GK    34  OVR 88  CA 181  pot 88  ★★★★½    €49.63M            €16.05M
  Jude Bellingham            CAM   23  OVR 88  CA 181  pot 90  ★★★★½    €295.8M            €21.69M
  Bukayo Saka                RW    24  OVR 88  CA 180  pot 90  ★★★★½   €180.28M            €18.94M
  Rodri                      CDM   30  OVR 88  CA 180  pot 88  ★★★★½   €162.25M            €27.11M
  Lamine Yamal               RW    18  OVR 88  CA 180  pot 92  ★★★★½   €223.98M (tahmin)   €21.69M
  Raphinha                   LW    29  OVR 88  CA 179  pot 88  ★★★★½   €190.06M             €20.8M
  Bruno Fernandes            CAM   31  OVR 87  CA 178  pot 87  ★★★★     €97.29M            €18.94M
  Vitinha                    CDM   26  OVR 87  CA 177  pot 88  ★★★★    €231.38M            €12.33M
  Joshua Kimmich             CDM   31  OVR 87  CA 177  pot 89  ★★★★    €112.76M (tahmin)   €19.76M
Ligler (kulüp · A takım oyuncusu · alt takım oyuncusu · A takım ortalama OVR · A takım toplam değer · A takım toplam yıllık maaş):
  England - Premier League                        20   536   473   75.4     €23.31B       €2.7B
  Spain - La Liga                                 20   499   771   74.7     €16.19B      €1.49B
  Italy - Serie A                                 20   559   586   73.1     €10.32B      €1.27B
  Germany - Bundesliga                            18   478   518   72.9      €7.93B      €1.18B
  France - Ligue 1                                18   415   488   71.7      €6.21B    €702.32M
  Mexico - Liga MX                                18   404   630   70.1    €989.18M    €167.41M
  Brazil - Série A                                20   640   594   69.8       €3.5B    €465.11M
  Portugal - Primeira Liga                        18   461   643   69.5      €5.23B    €257.95M
  Argentina - Liga Profesional                    30   789  1600   69.5      €2.98B    €181.58M
  England - Championship                          24   642   501   69.3      €5.33B    €601.36M
  Netherlands - Eredivisie                        18   426   513   69.2      €3.13B     €178.8M
  Spain - La Liga 2                               20   513   551   69.0      €1.76B    €259.55M
  Germany - 2. Bundesliga                         18   452   482   68.8    €845.75M    €200.53M
  Belgium - Pro League                            18   422   472   68.1      €1.56B    €153.79M
  Austria - Bundesliga                            12   283   306   67.8       €746M      €80.6M
  Cyprus - First Division                          1    17     0   67.4       €7.6M      €3.22M
  Turkey - Süper Lig                              18   464   167   67.3      €2.36B    €571.71M
  Denmark - Superliga                             12   290   133   67.3      €1.33B     €87.34M
  United States - MLS                             30   832   440   67.3      €2.12B    €582.76M
  Japan - J1 League                               20   498   132   67.3    €463.82M    €118.03M
  Russia - Russian Premier League                 16   401   456   67.2    €839.88M     €258.7M
  Poland - Ekstraklasa                            18   415   397   67.1    €335.86M     €78.87M
  Saudi Arabia - Saudi Pro League                 18   440   246   67.0      €3.86B      €1.37B
  Armenia - Premier League                         1    17     0   66.9      €9.09M      €2.15M
  Scotland - Premiership                          12   284   107   66.9    €699.39M     €94.82M
  Czech Republic - Chance Liga                    16   410   421   66.9    €587.62M     €48.79M
  Azerbaijan - Premyer Liqa                        1    13     0   66.9     €10.42M      €2.73M
  Norway - Eliteserien                            16   383   234   66.9      €1.12B     €40.44M
  Argentina - Primera Nacional                    36   833   915   66.7    €319.57M     €29.79M
  Italy - Serie B                                 20   586    60   66.6    €908.19M    €190.92M
  Colombia - Primera A                            20   535   251   66.5    €287.59M    €117.22M
  Switzerland - Super League                      12   324   516   66.3    €493.26M     €123.8M
  Greece - Super League                           14   412   102   66.3      €1.24B    €202.62M
  France - Ligue 2                                18   422   511   65.8    €480.01M     €78.96M
  Korea Republic - K League 1                     12   300   148   65.7     €70.21M     €29.71M
  Uruguay - Primera División                      16   416   293   65.7    €216.55M     €37.33M
  Sweden - Allsvenskan                            16   394   183   65.7    €350.43M     €36.73M
  Croatia - HNL                                   10   263    72   65.7    €297.46M     €33.73M
  Peru - Liga 1                                   18   430   315   65.4     €53.23M     €28.16M
  Brazil - Série B                                20   700   242   65.1    €471.42M    €101.37M
  Ukraine - Premier Liga                          16   398   482   65.1       €664M     €34.96M
  Hungary - NB I                                  12   264   241   64.9    €175.95M     €44.18M
  Germany - 3. Liga                               18   501    31   64.9    €185.96M     €85.25M
  Serbia - SuperLiga                              14   356    61   64.9    €236.56M     €28.71M
  Portugal - Liga Portugal 2                      15   375   341   64.4    €244.93M     €32.89M
  South Africa - South African Premiership        16   391   531   64.3     €57.01M     €28.86M
  Chile - Primera División                        16   421   213   64.3     €532.5M     €35.28M
  England - League One                            24   632   241   64.3    €995.13M    €191.93M
  Romania - Liga I                                16   441   100   64.1    €272.79M     €52.04M
  Netherlands - Eerste Divisie                    16   365   397   64.0    €335.66M     €30.03M
  Bulgaria - Parva Liga                           14   343   133   63.9    €233.56M      €35.7M
  Spain - Primera Federación Grupo 2              17   403    20   63.9    €101.09M     €58.99M
  United Arab Emirates - UAE Pro League           14   453   162   63.6    €869.22M    €398.39M
  Belgium - Challenger Pro League                 11   245   215   63.4    €108.15M     €24.44M
  Italy - Serie C Girone C                        19   421     1   63.0    €113.02M     €36.97M
  Italy - Serie C Girone B                        19   419     3   63.0    €112.87M     €38.56M
  Colombia - Primera B                            16   403   274   62.9     €106.1M     €38.11M
  Slovakia - Niké Liga                            12   304    92   62.9     €79.27M     €19.49M
  Australia - A-League                            12   228   269   62.8    €108.08M      €16.6M
  Poland - I liga                                 18   367   245   62.7     €64.32M     €20.87M
  Austria - 2. Liga                               12   246   250   62.6     €91.39M     €12.59M
  Spain - Primera Federación Grupo 1              18   422    15   62.6    €123.95M     €59.33M
  Uruguay - Segunda División                      14   340   181   62.5     €18.29M     €11.86M
  Russia - First League                           18   389   279   62.5    €141.64M     €69.51M
  Korea Republic - K League 2                     17   401   197   62.3     €26.19M     €24.21M
  Mexico - Liga de Expansión MX                   15   266   187   62.3     €17.05M     €20.04M
  Italy - Serie C Girone A                        19   377     0   62.3     €77.72M     €27.16M
  Sweden - Superettan                             16   371   105   62.1     €73.14M     €14.73M
  Norway - 1. divisjon                            16   372   170   62.1    €234.54M     €15.18M
  Finland - Veikkausliiga                         12   290   232   62.1     €54.41M     €10.82M
  Serbia - Prva Liga                              15   362    42   62.1     €72.36M       €5.3M
  Turkey - 1. Lig                                 20   503   175   61.8    €147.71M     €67.52M
  Denmark - 1. Division                           12   268   185   61.8     €116.9M     €22.44M
  Egypt - Egyptian Premier League                 20   627   113   61.7    €263.88M    €102.29M
  France - National                               18   423   327   61.6     €76.94M     €27.95M
  Japan - J2 League                               20   566    57   61.5    €180.03M     €54.27M
  Chile - Primera B                               16   437    83   61.4    €293.26M      €8.99M
  Switzerland - Challenge League                  10   274   140   61.3      €49.7M     €28.58M
  Iceland - Besta deild                           12   285    19   61.3     €20.44M     €16.06M
  England - League Two                            24   634    86   60.7    €230.34M     €85.07M
  Czech Republic - Chance Národní Liga            14   343   153   60.2     €55.57M     €11.06M
  Scotland - Scottish Championship                10   213    30   60.1     €43.27M     €10.22M
  Portugal - Liga 3 Série B                       10   231     6   60.1     €23.45M      €5.58M
  Republic of Ireland - Premier Division          10   247    87   60.1     €49.76M     €17.09M
  Hungary - NB II                                 16   330   133   59.9     €46.38M     €16.54M
  Portugal - Liga 3 Série A                        9   211     8   59.8     €13.28M      €4.75M
  South Africa - National First Division          16   311   343   59.7       €7.6M     €13.52M
  Croatia - Prva NL                               15   359    32   59.6     €28.32M     €10.94M
  Ukraine - Persha Liha                           14   286   156   59.6     €22.44M      €6.84M
  Belgium - Division 1 ACFF                        9   176   116   59.0     €25.45M      €2.47M
  Canada - Canadian Premier League                 8   203     3   59.0     €26.47M      €5.09M
  Greece - Super League 2                         13   399     7   58.9     €26.87M     €15.89M
  Finland - Ykkösliiga                             8   163    48   58.4      €7.19M      €1.84M
  Romania - Liga II                               22   496   129   58.1     €66.49M     €14.49M
  Iceland - 1. deild                              12   275     6   58.1      €8.77M      €6.73M
  Belgium - Division 1 VV                         14   249   122   58.0      €15.7M      €4.42M
  Slovakia - 2. Liga                              14   297    50   57.9      €17.7M      €6.37M
  Northern Ireland - NIFL Premiership             12   249    56   57.7     €15.33M      €8.54M
  Japan - J3 League                               20   570    43   57.6     €44.86M     €46.18M
  Denmark - 2. Division                           12   237   204   57.1     €14.35M      €5.64M
  Bulgaria - Vtora Liga                           16   319    37   56.8     €18.51M      €4.84M
  Scotland - Scottish League One                  10   203    47   56.2      €9.48M      €6.51M
  Finland - Ykkönen                                9   170    84   55.5      €1.76M     €750.5K
  Republic of Ireland - First Division            10   223    86   55.0     €10.91M      €3.95M
  Scotland - Scottish League Two                  10   180    65   54.3      €8.25M      €3.38M
  Denmark - 3. Division                           12   238   232   53.8      €5.56M      €1.52M
  Northern Ireland - NIFL Championship            16   275   189   52.1      €4.66M      €1.64M
  Wales - Cymru Premier                           16   371    56   50.3      €1.87M      €4.86M
  Northern Ireland - NIFL Premier Intermediate League  12   182   138   47.9      €1.31M     €158.1K
Alt takımlar: 1364 kulüpte (toplam 1691); kulüp başına ortanca 15, en çok 91; oyuncuların ortalama yaşı 19.7, ortalama OVR 56.1; 21 yaşından büyük 3812.
```
