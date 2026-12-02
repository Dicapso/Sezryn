# Dəyişikliklər

Format: hər versiyada **Əlavə**, **Dəyişdi**, **Düzəldi** və performans göstəriciləri (vahid testlərin analiz vaxtı).

## [Buraxılmayıb]

### Əlavə
- Git reposu, `.gitignore`, `.gitattributes`; GitHub: `Dicapso/Sezryn`
- `PLAN.md` – inkişaf planı
- Xəta logu: `%LOCALAPPDATA%\Korbelyn\Sezryn\logs\` (gün başına fayl, 14 gün saxlanır); UI, `Task` və `AppDomain` xətaları yazılır
- `build.ps1` – testlər + publish bir əmrlə
- Sessiya: açılışda tablar, kursor və notebook rejimi qayıdır; saxlanmamış mətn 2 saniyədən bir ehtiyat nüsxəyə yazılır, çöküşdən sonra bərpa olunur
- **Son ▾** menyusu (son 15 fayl)
- ⚙ Parametrlər (Ctrl+,): şrift, ölçü, sessiyanın bərpası, son faylları təmizləmək
- Kodlaşdırma: UTF-16 LE/BE (BOM ilə və BOM-suz), sistemin köhnə kod səhifəsi (Windows-125x); faylın kodlaşdırması və sətir sonu saxlayanda qorunur və aşağı sətirdə görünür
- Bağlana bilən bildiriş zolağı (bərpa və tapılmayan fayllar)
- Testlər: `--session` (15 yoxlama), 8 kodlaşdırma testi

### Dəyişdi
- .NET 8 → .NET 10 (LTS); `global.json` SDK-nı 10.0.x-ə bağlayır (Roslyn SDK-dan gəlir)
- F5 ilə işə düşən C# kodu və standart reference pack artıq Sezryn-in işlədiyi .NET versiyasından seçilir (əvvəl `net8.0` sabit yazılmışdı)
- `System.Security.Cryptography.ProtectedData` paketi silindi (.NET 10-da daxildir)
- Python/JS analizi və tamamlaması daimi serverlərdə (`Workers/server.py`, `server.js`): hər sorğuda yeni proses açılmır
- İkili fayllar açılmır (əvvəl UTF-8 olmayan hər fayl rədd edilirdi)

### Düzəldi
- net9 layihələri C# 13, net10+ layihələri ən son C# versiyası ilə yoxlanılır (əvvəl C# 12 idi: `field` və digər yeni sintaksis yalançı xəta verə bilərdi)
- Build `app\` qovluğundakı köhnə DLL-ləri istinad kimi götürürdü
- Python: `@global_enum` üzvləri qlobal ad sayılır
- Ssenari testləri yerli NuGet keşini `nuget.config`-dən tapır, fixture-lər işləyən .NET-i hədəfləyir

Performans (vahid testlər, 83/83, .NET 10): C# median 21 ms / max 605 ms, **Python 3 / 183 ms** (əvvəl 94), **JavaScript 2 / 69 ms** (əvvəl 79), JSON 0 / 7 ms.
Real fayllar (Python stdlib 120 + npm 120): 0 yalançı xəta, median 5 ms.

## [0.9.0] – 2026-11-24

Git-dən əvvəlki son versiya. Məhsul adı: Sezryn, istehsalçı ORBYN → KORBELYN SYSTEMS.

Performans (vahid testlər, 74/74): C# median 21 ms / max 857 ms, Python 93 / 186 ms, JavaScript 82 / 92 ms, JSON 0 / 5 ms.
