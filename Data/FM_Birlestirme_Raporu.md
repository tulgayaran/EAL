# FM23 birleştirme raporu

Tarih: 2026-09-22 20:18  ·  EA: `FC26_Oyuncular_Duzeltilmis.csv`  ·  FM: `FM2023_players.csv` + `FM 2023_limited.csv`

FM23: 87163 oyuncu; CA/PA bilinen 7689.
EA: 16228 oyuncu.

## Eşleştirme

Tam ad: **10594** · bulanık (soyad + doğum yılı + uyruk): **489** · eşleşmeyen: **5145** (%32).

| EA yaş | oyuncu | eşleşen | % |
|---|---|---|---|
| ≤21 | 2752 | 1137 | 41 |
| 22–25 | 5040 | 3364 | 67 |
| 26–29 | 4405 | 3369 | 76 |
| 30+ | 4031 | 3213 | 80 |

## Ölçek kalibrasyonu (eşleşmeyenler için)

Olgun eşleşen çiftler (2023'te ≥ 24 yaş): 5019. Ortalama değerler, saha oyuncuları:

| nitelik | EA→eski 1–20 | FM23 | EA kalibre |
|---|---|---|---|
| Acceleration | 13.7 | 12.4 | 12.5 |
| Sprint Speed | 13.7 | 12.6 | 12.6 |
| Positioning | 12.4 | 11.4 | 11.4 |
| Finishing | 11.4 | 9.4 | 9.4 |
| Long Shots | 11.7 | 9.7 | 9.8 |
| Penalties | 11.4 | 9.3 | 9.3 |
| Vision | 12.0 | 11.1 | 11.1 |
| Crossing | 12.5 | 10.0 | 10.1 |
| Free Kick Accuracy | 10.6 | 8.7 | 8.7 |
| Short Passing | 13.8 | 11.8 | 11.9 |
| Long Passing | 12.7 | 11.8 | 11.9 |
| Dribbling | 13.2 | 11.0 | 11.0 |
| Agility | 13.8 | 12.1 | 12.1 |
| Balance | 13.8 | 12.1 | 12.1 |
| Ball Control | 13.8 | 11.7 | 11.7 |
| Composure | 13.6 | 11.6 | 11.6 |
| Heading | 12.7 | 10.5 | 10.5 |
| Marking | 11.7 | 9.6 | 9.6 |
| Tackling | 11.6 | 10.4 | 10.4 |
| Jumping | 14.8 | 10.8 | 10.9 |
| Stamina | 14.7 | 13.0 | 13.0 |
| Strength | 14.6 | 11.7 | 11.7 |
| Aggression | 13.6 | 11.8 | 11.8 |

## Regresyon (eşleşmeyenlerde üretilen nitelikler)

| nitelik | eğitim n | R² | artık σ |
|---|---|---|---|
| Anticipation | 11083 | 0.44 | 1.8 |
| Bravery | 11083 | 0.40 | 2.2 |
| Concentration | 11083 | 0.42 | 1.9 |
| Decisions | 11083 | 0.18 | 1.9 |
| Determination | 11083 | 0.10 | 3.2 |
| Flair | 11083 | 0.55 | 2.6 |
| Leadership | 11083 | 0.26 | 2.8 |
| Teamwork | 11083 | 0.42 | 2.1 |
| Work Rate | 11083 | 0.40 | 2.1 |
| Aerial Reach | 1221 | 0.31 | 2.3 |
| Communication | 1221 | 0.37 | 2.2 |
| Eccentricity | 1221 | 0.12 | 3.2 |
| One on Ones | 1221 | 0.44 | 2.2 |
| Punching | 1221 | 0.09 | 3.1 |
| Throwing | 1221 | 0.38 | 2.3 |
| Consistency (gizli) | 11083 | 0.09 | 2.5 |
| Important Matches (gizli) | 11083 | 0.11 | 3.3 |
| Injury Proneness (gizli) | 11083 | 0.02 | 3.1 |
| Versatility (gizli) | 11083 | 0.13 | 3.0 |
| Dirtiness (gizli) | 11083 | 0.08 | 3.0 |
| Adaptability (gizli) | 11083 | 0.03 | 3.6 |
| Ambition (gizli) | 11083 | 0.14 | 2.0 |
| Controversy (gizli) | 11083 | 0.10 | 2.9 |
| Loyalty (gizli) | 11083 | 0.06 | 2.2 |
| Pressure (gizli) | 11083 | 0.07 | 1.9 |
| Professionalism (gizli) | 11083 | 0.15 | 2.1 |
| Sportsmanship (gizli) | 11083 | 0.04 | 2.3 |
| Temperament (gizli) | 11083 | 0.06 | 3.3 |

Genç kaydırma: 6777 oyuncu, ortalama -0.2 basamak.

EA sınırı: OVR = kırp(kalibre, EA ± 2) — 4738 oyuncu kırpıldı.

## OVR (yeni formül, kalibre)

| grup | n | EA OVR ort | yeni OVR ort | korelasyon |
|---|---|---|---|---|
| Goalkeeper | 1816 | 64.7 | 64.6 | 0.98 |
| Defender | 5433 | 66.4 | 66.6 | 0.97 |
| Midfielder | 6079 | 66.6 | 66.7 | 0.98 |
| Forward | 2900 | 66.1 | 66.1 | 0.98 |

FM CA ile korelasyon (4204 oyuncu): EA OVR 0.69 → yeni OVR **0.70**; olgunlarda (2023'te ≥ 26): 0.82.

| bant | EA OVR | yeni OVR |
|---|---|---|
| A ≥86 | 65 | 59 |
| B 75–85 | 1683 | 1691 |
| C 70–74 | 3123 | 3268 |
| D 60–69 | 8845 | 8780 |
| <60 | 2512 | 2430 |

Potansiyel: FM PA'dan 4204 (CA→OVR: OVR ≈ 33.9 + 0.304×CA), üretilen 12024.

## Örnekler

| oyuncu | yaş | eşleşme | kaydırma | EA OVR → yeni | Pot | Fin | Dri | Pas | Cmp | Hea | Tck | Pac | Str | Ant | Dec | Wor | Det |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Erling Haaland | 25 | exact (21) |  | 90 → **90** | 93 | 18 | 14 | 13 | 18 | 15 | 7 | 19 | 17 | 18 | 13 | 13 | 20 |
| Kylian Mbappé | 27 | exact (23) | +1 | 91 → **90** | 94 | 18 | 19 | 16 | 19 | 8 | 5 | 20 | 12 | 18 | 16 | 11 | 16 |
| Mohamed Salah | 33 | exact (30) | -1 | 91 → **89** | 91 | 17 | 17 | 15 | 15 | 10 | 7 | 17 | 14 | 16 | 15 | 16 | 18 |
| Kevin De Bruyne | 34 | exact (30) | -1 | 87 → **87** | 91 | 16 | 15 | 18 | 15 | 6 | 9 | 13 | 12 | 14 | 18 | 15 | 17 |
| Jude Bellingham | 22 | exact (18) | +2 | 90 → **89** | 89 | 15 | 18 | 17 | 17 | 14 | 15 | 17 | 13 | 16 | 15 | 19 | 20 |
| Gianluigi Donnarumma | 27 | exact (23) | +1 | 89 → **89** | 89 | 4 | 5 | 8 | 15 | 8 | 8 | 13 | 17 | 17 | 16 | 14 | 16 |
| Hakan Çalhanoğlu | 32 | exact (28) |  | 86 → **84** | 84 | 13 | 11 | 18 | 14 | 7 | 11 | 12 | 9 | 14 | 15 | 10 | 12 |
| Virgil van Dijk | 34 | exact (30) | -1 | 90 → **89** | 89 | 8 | 13 | 16 | 17 | 18 | 17 | 15 | 16 | 17 | 17 | 12 | 16 |
| Lamine Yamal | 18 | - |  | 89 → **88** | 94 | 16 | 18 | 17 | 16 | 4 | 4 | 15 | 7 | 11 | 13 | 10 | 13 |
| Arda Güler | 21 | exact (17) | +2 | 81 → **79** | 84 | 15 | 15 | 16 | 16 | 14 | 6 | 12 | 8 | 15 | 10 | 9 | 18 |
| Rodri | 29 | exact (26) |  | 90 → **88** | 88 | 9 | 13 | 15 | 17 | 13 | 17 | 13 | 16 | 18 | 18 | 16 | 13 |
| Vini Jr. | 25 | exact (21) | +2 | 89 → **91** | 91 | 18 | 20 | 16 | 17 | 13 | 8 | 19 | 14 | 16 | 17 | 17 | 20 |
| Pedri | 23 | exact (19) | +1 | 89 → **89** | 89 | 12 | 18 | 18 | 17 | 8 | 10 | 14 | 10 | 18 | 17 | 16 | 15 |
| Bukayo Saka | 24 | exact (20) | +2 | 88 → **89** | 89 | 13 | 17 | 15 | 16 | 9 | 12 | 17 | 13 | 18 | 18 | 17 | 18 |
| Florian Wirtz | 22 | exact (19) | +3 | 89 → **90** | 90 | 16 | 18 | 18 | 17 | 10 | 13 | 16 | 11 | 17 | 16 | 19 | 18 |
| Kenan Yıldız | 20 | exact (17) | +3 | 79 → **81** | 81 | 14 | 16 | 15 | 14 | 10 | 8 | 13 | 14 | 13 | 11 | 11 | 19 |
| Victor Osimhen | 27 | exact (23) | +1 | 87 → **88** | 88 | 16 | 14 | 13 | 15 | 15 | 9 | 20 | 17 | 15 | 14 | 14 | 15 |
| Alisson | 33 | exact (29) | -1 | 89 → **88** | 89 | 3 | 10 | 14 | 17 | 7 | 2 | 12 | 14 | 17 | 16 | 17 | 19 |
| Declan Rice | 27 | exact (23) | +2 | 87 → **89** | 89 | 11 | 16 | 17 | 19 | 14 | 19 | 15 | 15 | 17 | 17 | 19 | 19 |
| Pau Cubarsí | 19 | - |  | 82 → **80** | 91 | 7 | 14 | 16 | 15 | 16 | 16 | 13 | 13 | 10 | 10 | 11 | 11 |

Yeni OVR'a göre ilk 15: Federico Valverde 91 (EA 89), Vini Jr. 91 (EA 89), Kylian Mbappé 90 (EA 91), Erling Haaland 90 (EA 90), Vitinha 90 (EA 89), Florian Wirtz 90 (EA 89), Mohamed Salah 89 (EA 91), Virgil van Dijk 89 (EA 90), Jude Bellingham 89 (EA 90), Gianluigi Donnarumma 89 (EA 89), Pedri 89 (EA 89), Thibaut Courtois 89 (EA 89), Robert Lewandowski 89 (EA 88), Bukayo Saka 89 (EA 88), Frenkie de Jong 89 (EA 87)

Kalibrasyon düğümleri (ham → OVR): 13.0→47 36.0→54 45.1→59 49.5→62 52.4→64 54.7→65 56.8→67 58.8→68 60.8→70 63.3→73 67.4→77 78.7→87

