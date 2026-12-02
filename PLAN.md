# Sezryn: inkişaf planı

Tarix: 2026-12-02 · Versiya: 0.9.0

## 1. Hazırkı vəziyyət

| | |
|---|---|
| Platforma | WPF, .NET 8 (`net8.0-windows`), framework-dependent publish |
| Kod | ~10 500 sətir C# (Tests daxil) + ~1 070 sətir worker skript (py/js/ps1) |
| Dillər | C# (Roslyn, bütöv layihə), Python, JS, JSON, SQL (+SQL Server), PowerShell, XML/XAML, HTML, CSS |
| Əlavə | Avtomatik tamamlama, axtarış/əvəz, tablar, F5 icra, notebook xanaları (`# %%`), SQL bağlantısı (DPAPI) |
| Testlər | Öz test runner-i (`Tests.exe`, 10+ rejim). Vahid testlər: **74/74 keçdi**. Analiz vaxtı median: C# 21 ms, Python 93 ms, JS 82 ms |
| Versiya nəzarəti | **Yoxdur** (git yoxdur) |

### Güclü tərəflər
- Analiz mühərriki yaxşı ayrılıb (`Analysis/` → `Engine.AnalyzeFile`), UI-dan asılı deyil, testlənir.
- Təhlükəsizlik düşünülüb: MSBuild işə salınmır, DTD rədd edilir, generatorlar imza ilə yoxlanır, SQL yoxlaması `NOEXEC` ilə.
- Simvol səhvlərinin virtual düzəldilməsi (`SymbolChecker` → `TextEdits`) – bir səhv o birilərini gizlətmir.
- Real fayllarda yalançı xəta testi (stdlib, npm) – nadir və dəyərli yanaşma.

### Risklər və texniki borc (vacibliyə görə)
1. **Git yoxdur.** Bir səhv silmə və ya pis refaktor bütün işi apara bilər. Ən birinci iş.
2. **.NET 8 dəstəyi 10 noyabr 2026-da bitib.** Təhlükəsizlik yeniləmələri gəlmir. .NET 10 (LTS, 2028-ə qədər) keçid lazımdır.
   Roslyn `$(MSBuildBinPath)\Roslyn\bincore`-dan götürülür – SDK versiyası dəyişəndə build də dəyişir, bunu sabitləmək lazımdır.
3. **Redaktor nüvəsi `TextBox`-dır** (`Editor/CodeEditor.cs`): mətn şəffaf yazılır, rənglər üst qatda çəkilir, hər düymədə bütün fayl yenidən lex olunur (`Lexer.Scan(Box.Text)`).
   Nəticə: böyük fayllarda ləngimə; qatlama (folding), çoxlu kursor, minimap, sətir hündürlüyü idarəsi praktiki olaraq mümkün deyil.
4. **Python/JS analizi hər dəfə yeni proses açır** (`ScriptAnalyzer` → `Process.Start`). ~80–90 ms-in çoxu prosesin açılmasıdır.
5. Xətalar yalnız `MessageBox` ilə göstərilir, log faylı yoxdur – istifadəçidə baş verən çöküşü təkrar etmək çətindir.
6. Build çıxışı (`bin`) işləyən `Sezryn.exe` ilə toqquşur: proqram açıq olanda test layihəsi build olunmur.
7. UI mətnləri koda yazılıb (azərbaycanca) – başqa dilə çıxmaq üçün resurs faylları lazım olacaq.
8. Quraşdırıcı, kod imzası, avtomatik yeniləmə yoxdur.

## 2. Mərhələlər

### Mərhələ 0 – Təməl (1 həftə) ✱ hər şeydən əvvəl
- [x] `git init`, `.gitignore` (`bin/ obj/ app/ __pycache__/ *.png` ekran şəkilləri istəyə görə), ilk commit
- [x] Uzaq repo: github.com/Dicapso/Sezryn (public)
- [x] .NET 10-a keçid (`net10.0-windows`), Roslyn-u sabit versiyalı paket və ya SDK-pin (`global.json`) ilə bağlamaq
- [ ] `Microsoft.Data.SqlClient` yeniləmə (5.2.2 → son 6.x)
- [x] Log: `%LOCALAPPDATA%\Korbelyn\Sezryn\logs\` – işlənməyən xətalar stack trace ilə yazılsın
- [x] Build skripti: publish + testlər bir əmrlə; test build-i ayrı çıxış qovluğuna
- [x] `CHANGELOG.md` başlamaq

### Mərhələ 1 – Tez qazanclar (1–2 həftə)
README-dəki "Məhdudiyyətlər" siyahısından ucuz olanlar:
- [x] Sessiyanı yadda saxlamaq (açıq tablar, kursor, saxlanmamış mətn – crash-dan bərpa)
- [x] Son açılan fayllar siyahısı
- [x] UTF-8-dən başqa kodlaşdırmalar (UTF-16, BOM-suz Windows-1251/1254 aşkarlanması)
- [x] Parametrlər pəncərəsi: şrift, ölçü, sessiya (tab ölçüsü Mərhələ 2-də əlavə olundu, tema → Mərhələ 2)
- [x] Python/JS workerlərini daimi proses etmək (kernel kimi stdin/stdout protokolu) → analiz 10–20 ms

### Mərhələ 2 – Redaktor nüvəsi (3–5 həftə) ✱ strateji qərar
`TextBox`-dan çıxmaq. İki yol:

| | AvalonEdit (MIT, açıq kod) | Öz mətn buferi + render |
|---|---|---|
| Vaxt | 3–4 həftə | 3–6 ay |
| Verir | rope buferi, virtual render, folding, sətir nömrələri, undo, böyük fayllar | tam nəzarət |
| Risk | inteqrasiya zamanı overlay/popup kodunun yenidən yazılması | çox iş, çoxlu kənar hal |

**Tövsiyə: AvalonEdit.** `Lexer`, `Problems`, `CompletionPopup` məntiqi qalır; yalnız `CodeEditor` və `Layer` yenidən yazılır.
Paralel: inkremental lexing (yalnız dəyişən sətirdən sonrakı hissə).
Hədəf: 50 000 sətirlik faylda yazarkən gecikmə < 16 ms.

Bundan sonra açılır: kod qatlama, çoxlu kursor, mötərizə cütü vurğusu, minimap, sütun seçimi.

- [x] AvalonEdit 6.3 inteqrasiyası (`CodeBox`, `CodeEditor`; axtarış, mötərizə, səhv xətləri öz render qatlarında)
- [x] İnkremental lexing (C#, Python, JS, JSON): 50 000 sətirdə hərf median 13 ms (əvvəl 89)
- [x] Kod qatlama, mötərizə cütü vurğusu, sütun seçimi, kursor sətri
- [x] Parametrlər: tab ölçüsü, sətir bükmə, boşluqlar
- [x] SQL və PowerShell üçün inkremental lexing; XML/HTML/CSS böyük faylda fonda tam skan
- [x] Hər hərfdə bütün mətnin sətir kimi yaradılması aradan qaldırıldı; AvalonEdit-in qatlama yükü düzəldildi → 50 000 sətirdə hərf median 1.2 ms, p95 ~7 ms
- [x] Çox uzun sətirlər: 650 000 simvolluq sətir 0.5 s-də açılır (əvvəl donurdu), hərf ~18 ms
- [x] Çoxlu kursor (Ctrl+Alt+klik, Ctrl+Alt+↑/↓, Ctrl+D), minimap
- [ ] Tema (açıq/tünd) seçimi

### Mərhələ 3 – Naviqasiya və layihə (3–4 həftə)
- [ ] Fayl ağacı paneli (qovluq açmaq)
- [ ] Layihə üzrə axtarış (Ctrl+Shift+F)
- [ ] C#: tərifə keç (F12), istinadları tap, adı dəyişdir (Roslyn bunları hazır verir – `SymbolFinder`, `Renamer`)
- [ ] Python/JS: tərifə keç (öz worker-də sadə)
- [ ] Fayl üzrə sürətli keçid (Ctrl+P)
- [ ] Problemlər paneli: yalnız açıq fayl yox, bütün açıq tablar

### Mərhələ 4 – Dil dərinliyi (davamlı)
Qərar nöqtəsi: **LSP müştərisi** əlavə etmək. Pyright, typescript-language-server, sqls kimi serverlər də lokaldır (internet lazım deyil),
bir dəfə LSP yazmaqla onlarla dil gəlir. Öz analizatorlar "yüngül rejim" kimi qalır (heç nə quraşdırılmayıbsa).
- [ ] HTML-də `<script>` JS yoxlaması
- [ ] PowerShell parametr tamamlaması
- [ ] PostgreSQL / MySQL (SQL sessiyasını interfeysə çevirmək)
- [ ] Notebook: `.ipynb` oxu/yaz, şəkil/qrafik çıxışı

### Mərhələ 5 – Məhsul (1.0 buraxılışı)
- [ ] Quraşdırıcı + avtomatik yeniləmə (Velopack və ya MSIX)
- [ ] Kod imzası sertifikatı (SmartScreen xəbərdarlığı olmasın)
- [ ] Self-contained publish seçimi (.NET quraşdırmadan işləsin)
- [ ] İngilis dili (UI mətnlərini `.resx`-ə köçürmək)
- [ ] Azərbaycan Əqli Mülkiyyət Agentliyində "Sezryn"/"KORBELYN" yoxlaması (`AD-ARASDIRMASI.md`-də açıq qalıb)
- [ ] Sayt / sənədləşmə

## 3. Versiya xəritəsi

| Versiya | Məzmun |
|---|---|
| 0.9.x | Mərhələ 0 + 1 |
| 0.10 | AvalonEdit nüvəsi |
| 0.11 | Fayl ağacı, layihə axtarışı, C# naviqasiya |
| 0.12 | LSP müştərisi (Python, TS) |
| 1.0 | Quraşdırıcı, imza, yeniləmə, EN |

## 4. İş qaydası (davamlı inkişaf üçün)
- Hər xüsusiyyət ayrı branch, kiçik commit.
- Hər buraxılışdan əvvəl: `bash run-tests.sh` + `--ui`, `--keys`, `--scenarios` rejimləri.
- Yalançı xəta tapılanda əvvəl `Tests/`-ə nümunə, sonra düzəliş.
- Performans göstəriciləri (median/max analiz vaxtı) hər buraxılışda `CHANGELOG.md`-ə yazılsın – reqressiya görünsün.
