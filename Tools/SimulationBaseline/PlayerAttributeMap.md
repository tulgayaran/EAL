# Oyuncu özellikleri ve saha davranışı · 5.1

Bu harita 47 özelliğin ilk incelenecek kararını, fiziksel etkisini veya takım tepkisini gösterir. Birden çok hesabı etkileyen özellikler için bir örnek seçildi. Son sütun, SuperLig.Core/Sim/Match altındaki sınıf, yöntem ve 5.1 sürümündeki satırı gösterir. Fitness bir üst klasördedir.

**Kontrol düzeni** Aynı oyuncuyu, mevkisini, yükünü, rolünü, takım emrini, saha yerleşimini ve başlangıç tohumunu sabit tut. Bir özelliği değiştir. Kontrol sütunundaki etkileri aynı eylemi zorlayarak karşılaştır. Maç akışı ayrıştıktan sonra kıyaslama yapma.

**Ölçek** İç puan 75, 76, 80 ve 81 için görünen değer 15, 16, 16 ve 17’dir. FM dosyasından gelen aynı sayılar önce FromFmRaw ile çevrildiği için sonuç 15, 15, 16 ve 16’dır. Ham değer ölçeği bu sürümde korunur.

**Kapsam** --profile51 dört odak özelliğini ve üç tercihi eşleştirir. Ayrıca cesaret için hava mücadelesi olasılığı, kararlılık için geri bildirime tepki katsayısı ve yumruklama için iki rakip varken topu tutmama olasılığı ölçülür. Bunlar model çıktısıdır. Maç frekansıyla karıştırılmamalıdır. 47 özelliğin tamamı için ölçek kontrolü çalışır. Aşağıdaki diğer davranış deneyleri ayrı kabul önerileridir. --preferences51 iki veri dosyasını ayrı sayar. --blind51, 40 tekrar ve .html uzantılı yeni çıktı ile çalıştırıldığında her profil için 40 çift ve 8 nötr çift üretir. Test aracını projenin kökünden çalıştır.

| Özellik | Karar veya fiziksel etki | Gözlenebilir ölçü | Sabit kalacak kontrol | Kaynak |
|---|---|---|---|---|
| Korner (Corners) | Vurucu seçimi ve orta dağılımı | İstenen bölgeye uzaklık | Açık oyun pası | MatchRatings.Compute (39) → Passing.Cross |
| Orta (Crossing) | Orta seçeneği ve servis sapması | Hedefe uzaklık | Penaltı | MatchRatings.Compute (27) → Passing.Cross |
| Top sürme (Dribbling) | Dar alanda taşıma ve topa dokunuş | Rakibe rağmen ilerlenen metre | Duran top | MatchSim.Decisions.Decide (813) |
| Bitiricilik (Finishing) | Şut tercihi ve vuruş hatası | Aynı açıdan hedef sapması | Orta hatası | MatchSim.Shooting.ShotSkill (265) |
| İlk kontrol (FirstTouch) | İlk temas ve toparlanma | Açılma mesafesi, süre | Gelen pasın yörüngesi | MatchSim.Ball.FirstContact (128) |
| Frikik (FreeKickTaking) | Vurucu seçimi ve şut kontrolü | Baraj sonrası hedef sapması | Penaltı | MatchRatings.Compute (37) → Shooting.ShotSkill |
| Kafa vuruşu (Heading) | Hava topunda yönlendirme | Kafa şutu isabet oranı | Yerden pas | MatchSim.Shooting.ShotSkill (244) |
| Uzaktan şut (LongShots) | Mesafe arttıkça vuruş seçimi ve kontrolü | Aynı noktadan sapma | Penaltı | MatchSim.Decisions.ShotPreference (185) |
| Uzun taç (LongThrows) | Taç menzili ve dağılımı | Hedefe kalan metre | Kalecinin elle başlatması | MatchSim.Passing.ThrowIn (378) |
| Markaj (Marking) | Eşleşme ve takip konumu | Karşılamadaki mesafe | Korner vuruş tekniği | MatchSim.Marking.MarkerFit (180) |
| Pas (Passing) | Hedef sapması ve ara pas | Sabit alıcıya son nokta hatası | Sprint üst hızı | MatchSim.Passing.ThroughError (114) → Passing.PassError (444) |
| Penaltı (PenaltyTaking) | Vurucu seçimi ve vuruş hassasiyeti | Hedef sapması | Frikik | MatchRatings.Compute (38) → Shooting.ShotSkill |
| Müdahale (Tackling) | Hamle mesafesi ve risk | Temiz kazanım, faul | Yerden pas | MatchSim.Defending.TackleReach (452) |
| Teknik (Technique) | Baskı ve mesafede pas, plase | Pas sapması, plase hedefi | Aynı gelen topun hızı | MatchSim.Passing.PassError (481) → Shooting.PlacedControl (347) |
| Agresiflik (Aggression) | Müdahale ve faul riski | Aynı müdahalede faul | Kontrol mesafesi | MatchSim.Attributes.AngerSensitivity (168) |
| Sezgi (Anticipation) | Yön değişimi ve topa hazırlanma | Koşuya başlama gecikmesi | Taç menzili | MatchSim.Ball.PossessionChanged (524) |
| Cesaret (Bravery) | Hava mücadelesi ve kafa | Eşit yükseklikte temas | Sprint üst hızı | MatchSim.Ball.AerialChance (542) |
| Soğukkanlılık (Composure) | Baskıda uygulama ve plase | Baskılı ve rahat sapma farkı | Gelen top hızı | MatchSim.Attributes.ComposureEdge (107) |
| Konsantrasyon (Concentration) | Durgun oyunda tepki | Boşta bekledikten sonra gecikme | Taç menzili | MatchSim.Attributes.FocusTarget (208) |
| Karar (Decisions) | Fırsatları tartma ve seçim yayılımı | Aynı iki seçenekten güvenli olanın payı | Sabit sahnede görüş eşiği | MatchSim.Decisions.DecisionReading (462) |
| Kararlılık (Determination) | Geri bildirim ve kenar talimatı | Seslenişe moral tepkisi | Taze oyuncunun sürati | MatchSim.Attributes.FeedbackResponse (274) |
| Yaratıcılık (Flair) | Aldatma ve hücum çözümü | Aynı rakibe çalım denemesi | Duran top kullanıcısının boyu | MatchSim.Build (447) |
| Liderlik (Leadership) | Saha lideri ve organizasyon | Gol sonrası takımın moral kaybı | Kendi top sürme hızı | MatchSim.Attributes.FieldLeader (136) |
| Topsuz alan (OffTheBall) | Boşa kaçma ve ayrışma | Koşu sayısı, markajdan kopma | Penaltı | MatchSim.Attacking.AttackPosition (180) |
| Pozisyon alma (Positioning) | Hat adımı ve savunma desteği | Hat hizası ve açık koridor | Şut çıkış hızı | MatchSim.Defending.NarrowBlock (27) |
| Takım oyunu (Teamwork) | Destek ve servis seçimi | Üçgen kurma oranı | Penaltı | MatchSim.Ball.KnockDown (555) |
| Görüş (Vision) | Takım arkadaşını ve koşuyu algılama | Fark edilen koşu oranı | Öndeki kısa, engelsiz pası görme | MatchSim.Decisions.PassSight (88) |
| Çalışkanlık (WorkRate) | Destek ve geri dönüş isteği | Tekrar koşu sayısı | Sabit hedefte pas sapması | MatchSim.Attributes.WorkDrive (52) |
| Hızlanma (Acceleration) | İlk metrelerde ivme | İlk 5 metre süresi | Plase hedefi | MatchSim.Movement.RunAcceleration (15) |
| Çeviklik (Agility) | Hamle sonrası toparlanma | Ters yöne dönüş süresi | Korner hedefi | MatchSim.Dribbling.RecoveryLoad (85) |
| Denge (Balance) | Temas ve hareketli vuruş | Baskıda kontrol mesafesi | Duran penaltıda ilk hız | MatchSim.Ball.FirstContact (129) |
| Sıçrama (JumpingReach) | Hava teması ve baraj erişimi | En yüksek temas | Yerden pas | MatchSim.Ball.AerialChance (541) |
| Doğal kondisyon (NaturalFitness) | Efor sonrası toparlanma | Aralıklı koşuda yenilenme | Dinç ilk pas | MatchSim.Movement.Move (458) |
| Sürat (Pace) | Koşu üst hızı | Uzun sprintte tepe hız | Penaltı | MatchSim.RefreshSpeed (62) |
| Dayanıklılık (Stamina) | Koşu enerji maliyeti | Aynı yükte kalan enerji | İlk vuruş hedefi | MatchSim.Movement.Move (450) |
| Güç (Strength) | Top saklama ve fiziksel mücadele | Sırtı dönük topu koruma | Görüş eşiği | MatchSim.Ball.AerialChance (541) |
| Hava hâkimiyeti (AerialReach) | Yüksek top ve kurtarış erişimi | Yetişilen yükseklik | Elle dağıtım menzili | MatchSim.Goalkeeping.CanClaim (222) |
| Ceza alanı hâkimiyeti (CommandOfArea) | Çıkış ve savunmayı yönlendirme | Ortaya çıkma kararı | Ayakla pas hatası | MatchSim.Goalkeeping.PositionKeeper (97) |
| İletişim (Communication) | Yakın savunmacıya yön verme | Hat hatasındaki düzeltme | Kalecinin doğrudan kurtarış gücü | MatchSim.Goalkeeping.KeeperGuidance (231) |
| Sıra dışı çıkış (Eccentricity) | Riskli süpürücü koşusu | Sınır pozisyonda çıkış oranı | Rutin tutuş | MatchSim.Goalkeeping.PositionKeeper (26) |
| Top tutma (Handling) | Yakalama ve çelme | Tutulan top payı | Şut öncesi yörünge | MatchSim.Goalkeeping.CatchChoice (262) |
| Ayakla dağıtım (Kicking) | Ayaktan servis | Uzun pas sapması | Elle dağıtım | MatchSim.Passing.PassError (444–446) |
| Bire bir (OneOnOnes) | Açı kapama ve öne çıkış derinliği | Forvetle kalan mesafe | Korner kullanımı | MatchSim.Goalkeeping.KeeperDepth (193) |
| Yumruklama (Punching) | Kalabalıkta yakalama veya yumruk | Yumruk tercih oranı | İlk erişim mesafesi | MatchSim.Goalkeeping.CatchChoice (263) |
| Refleksler (Reflexes) | Reaksiyon ve dalış süresi | Kısa uçuşta erişim | Dağıtım hatası | MatchSim.Shooting.KeeperReach (280) |
| Çıkışlar (RushingOut) | Hamle zamanlaması ve derinlik | Boş topa çıkış mesafesi | Elle pas tekniği | MatchSim.Goalkeeping.PositionKeeper (27) |
| Elle dağıtım (Throwing) | Elle servis hedefi | Aynı hedefe sapma | Ayaktan başlatma | MatchSim.Passing.PassError (444–446) |
