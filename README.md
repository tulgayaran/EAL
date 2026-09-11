# SuperLig — iskelet v0.1

Yapı (tasarım belgesi: `Design/SuperLig-Tasarim.md`):

```
SuperLig/
  SuperLig.sln
  SuperLig.Core/        saf C# çekirdek (netstandard2.1, Unity'den bağımsız)
    Model/              Enums (Position, Attr, Tier), Attributes (34 ham nitelik), Player, Club, World
    Data/               CsvReader, PlayerCsvLoader (FC26_Oyuncular_Duzeltilmis.csv)
    Rating/             RatingCalculator: 6 ana nitelik + mevkiye göre OVR (OVR gizli, arka plan)
    World/              WorldBuilder: Best11 → ÜST/ORTA/ALT, seed'li kura 6/5/5 (ülke ≤3), 4 insan koltuğu, fikstür, takvim
    Sim/                GameCalendar (gün döngüsü, olaylar), Fixture (38 tur)
    Commands/           Command (Continue, SetManagerName…), GameSession (senkron bariyer, gelen kutusu, gün ilerletme)
    Save/               SaveGame: yalnızca değişen durum (JSON), dünya CSV+seed'den yeniden kurulur
  SuperLig.Console/     çekirdeği Unity olmadan deneme: dünya kur, listele, 5 gün ilerlet, kaydet/yükle
  Data/                 FC26_Oyuncular_Duzeltilmis.csv (+ diğer veri dosyaları)
  Unity/Assets/         Unity 6 projesine kopyalanacak Assets içeriği
    SuperLig/Scripts/Core   çekirdeğin kopyası (asmdef: noEngineReferences)
    SuperLig/Scripts/Game   GameBootstrap, UIShell (UI Toolkit kabuk), Pages/ (Home, Inbox, Squad, Schedule, Competitions, diğerleri placeholder)
    SuperLig/UI             MainShell.uxml + MainShell.uss (koyu tema)
    SuperLig/Editor         SceneSetup: menü "SuperLig ▸ Sahneyi Kur"
    StreamingAssets         CSV (oyun buradan okur)
```

## Konsol testi

```
cd SuperLig
dotnet build -c Release
dotnet SuperLig.Console/bin/Release/net8.0/SuperLig.Console.dll Data/FC26_Oyuncular_Duzeltilmis.csv 2026
```

## Unity kurulumu

1. Unity Hub → New project → **Unity 6**, şablon **2D (URP)** ya da Universal 2D; konum `D:\04 unity\SuperLig\Unity` (Hub proje adını ekler → proje kökü `D:\04 unity\SuperLig\Unity\SuperLig`).
2. Proje açılınca kapat; proje kökündeki `Assets` klasörüne bu depodaki `Unity/Assets` içeriğini kopyala (SuperLig ve StreamingAssets klasörleri).
3. Projeyi aç, derlenmesini bekle. Üst menü **SuperLig ▸ Sahneyi Kur** → `Assets/SuperLig/Scenes/Main.unity` oluşur ve açılır.
4. Play. Sol menü, üst şerit (tarih, 4 hazır noktası, CONTINUE), Squad'da ligdeki kulüplerin kadroları (OVR yok, 6 ana nitelik).
   - Hierarchy'de `GameBootstrap` üzerinde seed, menajer adı, kulüp adı değiştirilebilir.
   - Input: UI Toolkit runtime kendi olay sistemini kullanır (ek EventSystem yok). Joystick/gamepad ekseninden gelen yön girişi UI'da engellenir (`UIShell.BlockNonKeyboardNavigation`) — uçuş donanımı takılıyken listelerde seçimin kendi kendine yürümesini önler.
   - Teşhis: `UI` nesnesinde `debugPointer` işaretlenirse UI'nin algıladığı fare konumu kırmızı nokta ile çizilir.

## Mimari notlar

- UI dünyayı doğrudan değiştirmez; `GameBootstrap.Send(Command)` → `GameSession.Execute`. Ağ geldiğinde `Send` komutu host'a yollar, işleyici değişmez.
- Tek oyunculuda 4 koltuktan yalnızca 0 dolu; boş koltuklar "hazır" sayılır, Continue günü hemen ilerletir.
- Gün ilerlerken `IDayProcessor` listesi çalışır (maç günü, transfer AI, moral… buraya eklenecek).
- OVR hesaplanır ama ekranda gösterilmez. Başlangıçta EA OVR ile birebir olsun diye oyuncuya `OvrAdjust` sabitlenir; sonra gelişim/gerileme niteliklerden gelir.
- Çekirdek dosyaları `SuperLig.Core/` altında düzenlenir, Unity'ye kopyalanır (`Unity/Assets/SuperLig/Scripts/Core`).
