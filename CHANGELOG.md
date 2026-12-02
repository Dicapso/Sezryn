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
- Redaktor nüvəsi AvalonEdit 6.3 (MIT): kod qatlama (blok, Python girintisi, XML/HTML teqləri, `#region`), sütun seçimi (Alt+siçan), kursor sətrinin vurğusu, virtual çəkilmə
- Parametrlər: tab ölçüsü (2/4/8), sətir bükmə, boşluqların görünməsi
- İnkremental rəngləmə: yazanda yalnız dəyişən yer yenidən skan olunur, skaner köhnə tokenlərlə üst-üstə düşəndə dayanır (C#, Python, JS, JSON)
- Testlər: hissəli skanın tam skanla eyniliyi (6 dil × təsadüfi redaktələr), yeni ayarların redaktora tətbiqi
- Çoxlu kursor: Ctrl+Alt+klik, Ctrl+Alt+↑/↓, Ctrl+D (seçilmiş sözün növbəti təkrarı); bir Ctrl+Z hamısını geri alır
- Minimap (sağda, klik və sürükləmə ilə keçid; Parametrlərdə söndürülür)
- Çox uzun sətirlərin 2000 simvoldan sonrası “… +N simvol” bloku kimi gizlənir, kursor girəndə açılır
- SQL və PowerShell üçün də inkremental rəngləmə; XML/HTML/CSS-də böyük faylın dəqiq rəngi fasilədə fonda hesablanır
- Testlər: qatlamanın kliklə bağlanması, çoxlu kursor, minimap, uzun sətir, böyük HTML

### Dəyişdi
- `TextBox` əsaslı redaktor AvalonEdit-ə köçürüldü; axtarış nəticələri, mötərizə cütü və dalğalı xətlər artıq ayrıca overlay deyil, redaktorun öz qatlarında çəkilir
- .NET 8 → .NET 10 (LTS); `global.json` SDK-nı 10.0.x-ə bağlayır (Roslyn SDK-dan gəlir)
- F5 ilə işə düşən C# kodu və standart reference pack artıq Sezryn-in işlədiyi .NET versiyasından seçilir (əvvəl `net8.0` sabit yazılmışdı)
- `System.Security.Cryptography.ProtectedData` paketi silindi (.NET 10-da daxildir)
- Python/JS analizi və tamamlaması daimi serverlərdə (`Workers/server.py`, `server.js`): hər sorğuda yeni proses açılmır
- İkili fayllar açılmır (əvvəl UTF-8 olmayan hər fayl rədd edilirdi)

### Düzəldi
- net9 layihələri C# 13, net10+ layihələri ən son C# versiyası ilə yoxlanılır (əvvəl C# 12 idi: `field` və digər yeni sintaksis yalançı xəta verə bilərdi)
- Build `app\` qovluğundakı köhnə DLL-ləri istinad kimi götürürdü
- Python: `@global_enum` üzvləri qlobal ad sayılır
- Ctrl+T ilə açılan yeni tabda fokus redaktora düşmürdü (yazılan mətn itirdi)
- Minify olunmuş tək sətirlik faylı (yüz minlərlə simvol) açanda redaktor donurdu
- AvalonEdit-in qatlama meneceri hər hərfdə onu əhatə edən blokun (class) bütün görünən sətirlərini yenidən qururdu; menecer artıq yalnız bağlı blok olanda TextView-ya qoşulur
- Yazarkən hər hərfdə bütün mətn yeni sətir kimi yaradılırdı (lexer, tamamlama, sənədin "dəyişib" yoxlaması)
- Ssenari testləri yerli NuGet keşini `nuget.config`-dən tapır, fixture-lər işləyən .NET-i hədəfləyir

Performans (vahid testlər, 83/83, .NET 10): C# median 21 ms / max 605 ms, **Python 3 / 183 ms** (əvvəl 94), **JavaScript 2 / 69 ms** (əvvəl 79), JSON 0 / 7 ms.
Real fayllar (Python stdlib 120 + npm 120): 0 yalançı xəta, median 5 ms.
50 000 sətirlik C# faylında bir hərf (çəkilmə daxil): **median 1.2 ms, p95 ~7 ms** (əvvəl 89 / 118 ms).

## [0.9.0] – 2026-11-24

Git-dən əvvəlki son versiya. Məhsul adı: Sezryn, istehsalçı ORBYN → KORBELYN SYSTEMS.

Performans (vahid testlər, 74/74): C# median 21 ms / max 857 ms, Python 93 / 186 ms, JavaScript 82 / 92 ms, JSON 0 / 5 ms.
