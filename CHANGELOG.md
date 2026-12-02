# Dəyişikliklər

Format: hər versiyada **Əlavə**, **Dəyişdi**, **Düzəldi** və performans göstəriciləri (vahid testlərin analiz vaxtı).

## [Buraxılmayıb]

### Əlavə
- Git reposu, `.gitignore`, `.gitattributes`; GitHub: `Dicapso/Sezryn`
- `PLAN.md` – inkişaf planı
- Xəta logu: `%LOCALAPPDATA%\Korbelyn\Sezryn\logs\` (gün başına fayl, 14 gün saxlanır); UI, `Task` və `AppDomain` xətaları yazılır
- `build.ps1` – testlər + publish bir əmrlə

### Dəyişdi
- .NET 8 → .NET 10 (LTS); `global.json` SDK-nı 10.0.x-ə bağlayır (Roslyn SDK-dan gəlir)
- F5 ilə işə düşən C# kodu və standart reference pack artıq Sezryn-in işlədiyi .NET versiyasından seçilir (əvvəl `net8.0` sabit yazılmışdı)
- `System.Security.Cryptography.ProtectedData` paketi silindi (.NET 10-da daxildir)

### Düzəldi
- net9 layihələri C# 13, net10+ layihələri ən son C# versiyası ilə yoxlanılır (əvvəl C# 12 idi: `field` və digər yeni sintaksis yalançı xəta verə bilərdi)
- Build `app\` qovluğundakı köhnə DLL-ləri istinad kimi götürürdü

### Məlum problemlər
- Python: `globals().update(...)` ilə yaradılan adlar tanınmır (`calendar.py`: `JANUARY`, `MONDAY`)

Performans (vahid testlər, 74/74, .NET 10): C# median 19 ms / max 621 ms, Python 94 / 134 ms, JavaScript 79 / 88 ms, JSON 0 / 7 ms.

## [0.9.0] – 2026-11-24

Git-dən əvvəlki son versiya. Məhsul adı: Sezryn, istehsalçı ORBYN → KORBELYN SYSTEMS.

Performans (vahid testlər, 74/74): C# median 21 ms / max 857 ms, Python 93 / 186 ms, JavaScript 82 / 92 ms, JSON 0 / 5 ms.
