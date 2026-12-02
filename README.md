![Sezryn](Assets/sezryn-icon.png)

# Sezryn Code Editor

İstehsalçı: **KORBELYN SYSTEMS**

Yazarkən səhvi tapan və düzgün variantı təklif edən sadə kod redaktoru.

Paketlər yalnız yerli NuGet keşindən gəlir (`nuget.config`).

**İşə salmaq:** `app\Sezryn.exe [fayl1 fayl2 ...]`

| Düymə | İş |
|---|---|
| Alt+Enter | Kursorun sətrindəki təklifi qəbul et |
| F8 | Etibarlı düzəlişlərin hamısını tətbiq et (bir Ctrl+Z geri alır) |
| F5 | Bütün faylı işə sal (nəticə proqramın Çıxış panelində) |
| Esc | Təklifi gizlət |
| Ctrl+Space | Tamamlama siyahısını aç |
| Tab / Enter | Siyahıdan seç (↑ ↓ ilə gəz) |
| Ctrl+F / Ctrl+H | Axtar / Əvəz et |
| F3 / Shift+F3 | Növbəti / əvvəlki nəticə |
| Ctrl+Alt+Enter | Əvəz xanasında: hamısını əvəz et |
| Ctrl+T | Yeni tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Növbəti / əvvəlki tab |
| Ctrl+W, orta düymə | Tabı bağla |
| Ctrl+Alt+S | Bütün tabları saxla |
| Ctrl+N / O / S | Yeni / Aç / Saxla |
| Ctrl+Shift+S | Fərqli saxla |
| Ctrl+təkər | Şriftin ölçüsü |
| Ctrl+, | Parametrlər (şrift, ölçü, tab ölçüsü, sətir bükmə, boşluqlar, minimap, sessiya) |
| Alt+siçanla seçim | Sütun (düzbucaqlı) seçim |
| Ctrl+Alt+klik, Ctrl+Alt+↑/↓ | Əlavə kursor |
| Ctrl+D | Seçilmiş sözün növbəti təkrarını da seç (çoxlu kursor) |

## Redaktor

Redaktor nüvəsi [AvalonEdit](https://github.com/icsharpcode/AvalonEdit)-dir (MIT lisenziyası): böyük fayllar virtual çəkilir, 50 000 sətirlik faylda bir hərf yazmaq ~1 ms çəkir.

- **Kod qatlama:** `{ }` və `[ ]` blokları, Python girintisi, XML/HTML teqləri və çoxsətirli şərhlər, C# `#region`. Sətir nömrələrinin yanındakı ⊟ işarəsi ilə bağlanır.
- **Mötərizə cütü:** kursorun yanındakı mötərizə və onun cütü vurğulanır (sətir və şərhlərdəkilər sayılmır).
- Kursorun sətri vurğulanır, sətir nömrələri, sütun seçimi (Alt+siçan).
- **Tab ölçüsü** (2/4/8), **sətir bükmə** və **boşluqların görünməsi** ⚙ Parametrlərdədir. Tab düyməsi boşluq yazır; Enter girintini saxlayır, `{`, `[`, `:` (Python), `BEGIN` (SQL) və açıq teqdən sonra artırır.
- **Çoxlu kursor:** Ctrl+Alt+klik və ya Ctrl+Alt+↑/↓ əlavə kursor qoyur, Ctrl+D seçilmiş sözün növbəti təkrarını əlavə edir. Yazı, Backspace, Delete, Enter, Tab və oxlar hamısında işləyir, hamısı bir Ctrl+Z ilə geri alınır; Esc və ya adi klik sıfırlayır.
- **Minimap:** sağda faylın kiçildilmiş görünüşü; klik və sürükləmə həmin yerə aparır (⚙ Parametrlərdə söndürülür).
- Rəngləmə yalnız dəyişən yerdən yenidən hesablanır (bütün fayl yox). XML, HTML və CSS-də böyük faylın dəqiq rəngi yazmağa fasilə verəndə fonda hesablanır.
- **Çox uzun sətirlər** (minify olunmuş JS, bir sətirlik JSON): ilk 2000 simvoldan sonrası “… +N simvol” kimi gizlənir və rənglənmir. Kursor ora girəndə, axtarış tapanda və ya işarəyə kliklənəndə açılır.

## Sessiya, son fayllar, kodlaşdırma

- **Sessiya:** açılışda əvvəlki tablar, kursor yeri və notebook rejimi qayıdır (⚙ Parametrlərdə söndürmək olar).
  İşləyərkən saxlanmamış mətn 2 saniyədən bir `%LOCALAPPDATA%\Korbelyn\Sezryn\session.json`-a yazılır:
  proqram çöksə, növbəti açılışda bərpa olunur, diskdəki fayl isə toxunulmaz qalır. Normal bağlananda yalnız fayl yolları saxlanır.
  Bir neçə Sezryn açıqdırsa, sessiyanı birinci açılan idarə edir.
- **Son ▾:** son 15 fayl.
- **Kodlaşdırma:** UTF-8 (BOM ilə və ya BOM-suz), UTF-16 LE/BE, sistemin köhnə kod səhifəsi (məsələn Windows-1254, Windows-1251).
  Fayl öz kodlaşdırması və sətir sonu (CRLF/LF) ilə saxlanır, bunlar aşağı sətirdə görünür. Köhnə kod səhifəsində olmayan simvol (məsələn, ə) yazılanda UTF-8 təklif olunur.
  İkili (binary) fayllar açılmır.
- **Xəta logu:** `%LOCALAPPDATA%\Korbelyn\Sezryn\logs\`.

## Avtomatik tamamlama

Hərf və ya nöqtə yazanda açılır. `WL` yazmaq `WriteLine` tapır.

- **C#:** layihə, NuGet, WPF `x:Name`, extension metodlar. `using`-i olmayan tip seçiləndə `using` özü əlavə olunur.
- **Python:** adlar, builtins, standart modullar, sadə tip çıxarışı, öz siniflərinin üzvləri.
- **JavaScript:** adlar, daxili obyektlər, Node modulları, öz sinif və obyektlərinin üzvləri.
- **JSON:** `true/false/null` və fayldakı açarlar.

Nöqtədən dərhal sonra və ya söz tam yazılanda Enter siyahıdan seçmir, yeni sətir açır.

## Axtarış

Böyük/kiçik hərf, tam söz və regex (`$1`, `\n`, `\t`). Axtarış açıq fayl üzrədir.

## Tablar

Hər tabın öz undo tarixçəsi və kursoru var. Saxlanmamış dəyişiklik digər tabların analizində və tamamlamasında dərhal nəzərə alınır.
Kənarda dəyişən təmiz fayl avtomatik yenilənir, dəyişdirilmiş fayl üstünə yazılmazdan əvvəl soruşulur.

## Nə yoxlanılır

| Dil | Mühərrik | Dərinlik | Tələb |
|---|---|---|---|
| C# | Roslyn | sintaksis, tiplər, metodlar, `using`, bütöv layihə | .NET 10 SDK |
| Python | `ast` + öz qaydaları | sintaksis, adlar, standart modul və tip üzvləri | Python |
| JavaScript | Node parser + öz qaydaları | sintaksis, açar sözlər, oxşar adlar, daxili obyektlər | Node.js |
| JSON | öz yoxlayıcısı | vergül, dırnaq, literal, mötərizə | yoxdur |

Bütün dillərdə səhv simvollar (“ ” – × ≤, gizli boşluq, latına oxşayan kiril hərfi) və mötərizələr yoxlanılır.

Analiz lokaldır, internetə heç nə göndərmir və yazdığınız kodu icra etmir. Kod yalnız F5 ilə işə düşür.

## İcra və notebook

Nəticə proqramın içində, aşağıdakı **Çıxış** panelində görünür (cmd açılmır).

| Düymə | İş |
|---|---|
| F5 | Bütün fayl (Python/JS/PowerShell-də yeni kernel ilə) |
| Ctrl+Enter | Seçilmiş hissə; yoxdursa kursorun xanası (`# %%`); SQL-də boş sətirlə ayrılmış blok |
| Ctrl+F5 | Xarici konsolda (Console.ReadLine kimi giriş istəyən proqramlar üçün) |
| ■ Dayandır | İcranı kəsir (kernel yenidən başlayır) |

**▦ Notebook** düyməsi faylı Jupyter kimi xanalara bölür: `# %%` (Python, PowerShell), `// %%` (C#, JS), `-- %%` (SQL).
Fayl adi mətn olaraq qalır, VS Code və Jupyter də bu formatı oxuyur. Shift+Enter işlədib növbəti xanaya keçir, Ctrl+Enter yalnız işlədir.

- Python, JavaScript, PowerShell: dəyişənlər xanalar arasında qalır. Python-da `input()` xananın altında soruşulur.
- C#: dəyişən saxlayan mühit yoxdur, xananı işlədəndə ondan əvvəlki xanalar da yenidən işləyir.
- SQL: cədvəllər xananın altında; müvəqqəti cədvəl və tranzaksiya sessiyada qalır.

## SQL və SQL Server

`.sql` faylında **🔌 Serverə qoşul** düyməsi çıxır. Windows hesabı və ya SQL login ilə qoşulur, bağlantı susmaya görə şifrəlidir.
Parol yalnız istəsəniz saxlanılır, Windows DPAPI ilə şifrələnir (`%APPDATA%\Korbelyn\Sezryn\connections.json`; köhnə ORBYN qovluğu ilk açılışda avtomatik köçürülür).

| | Serversiz | Qoşulanda |
|---|---|---|
| Açar söz səhvi (SELCT, FORM, WHRE) | ✓ | ✓ |
| `= NULL`, `==`, `&&`, artıq vergül, `"mətn"` | ✓ | ✓ |
| Cədvəl və sütun adı səhvi | | ✓ bazanın sxemindən |
| Tamamlama | açar söz, funksiya | + cədvəl, sütun, ləqəb.sütun |
| Tam sintaksis və tip yoxlaması | | ✓ server kompilyasiya edir |

Canlı yoxlama sorğunu **icra etmir**: ayrı bağlantıda `SET NOEXEC ON` ilə yalnız kompilyasiya olunur.
`NOEXEC`, `PARSEONLY` və ya `FMTONLY` sözü olan mətn yoxlamaya göndərilmir.

**F5** sorğunu icra edir: seçilmiş hissə varsa yalnız onu. Nəticə və mesajlar aşağı paneldə görünür (hər nəticə üçün ən çox 10 000 sətir).
`GO` ayırıcısı dəstəklənir. **■ Dayandır** icranı dayandırır.
WHERE-siz `DELETE`/`UPDATE`, `DROP`, `TRUNCATE` və `ALTER` əvvəlcə təsdiq istəyir. Açıq tranzaksiya qalsa xəbərdarlıq edilir.

### Sınaq serveri

Bu kompüterdə Microsoft SQL Server 2022 LocalDB quraşdırılıb. Qoşulma pəncərəsi `(localdb)\MSSQLLocalDB` təklif edir.
Testlər ayrıca `(localdb)\SezrynSinaq` instansiyasında, `SezrynDemo` bazasında aparılır:

    Tests\bin\Release\net10.0-windows\Tests.exe --sqllive "(localdb)\SezrynSinaq"
    Tests\bin\Release\net10.0-windows\Tests.exe --sqlui-live <qovluq> "(localdb)\SezrynSinaq"

Silmək üçün: `SqlLocalDB stop SezrynSinaq` və `SqlLocalDB delete SezrynSinaq`.

## Digər dillər

- **PowerShell:** Windows-un öz parseri, cmdlet adlarında yazı səhvi, dəyər verilməmiş dəyişən. F5 skripti konsolda işə salır (`-ExecutionPolicy Bypass` yalnız həmin prosesə aiddir).
- **XML / XAML:** teqlərin cütlüyü, tək `&`, XML quruluşu (DTD açılmır).
- **HTML:** naməlum teq və atribut, bağlanmamış teq, `<style>` daxilində CSS. F5 brauzerdə açır.
- **CSS:** xüsusiyyət adları, unudulmuş `:` və `;`, rəng kodu, ölçü vahidi, @-qaydalar.

## C# layihələri

`.cs` faylı açanda aid olduğu `.csproj` avtomatik tapılır:

- layihənin digər faylları və `ProjectReference` layihələri;
- NuGet paketləri (`dotnet restore` edilmiş olmalıdır);
- WPF: `InitializeComponent` və `x:Name`, build etmədən;
- WinForms, ASP.NET Core, .NET Framework 4.x, COM interop DLL;
- `Directory.Build.props`, global using;
- Microsoft və .NET Foundation source generatorları.

Aşağı sətirdə layihənin adı yazılır. Nəsə çatışmırsa səbəbi yazılır və yalançı xəta çıxmasın deyə yalnız sintaksis yoxlanılır.

F5 layihədə `dotnet run --no-restore` işlədir: fayl saxlanmış olmalıdır, layihənin build addımları da icra olunur.

### Təhlükəsizlik

Layihə açılanda MSBuild işə salınmır, csproj-dakı əmrlər icra olunmur. Şəbəkə yolları və XML DTD rədd edilir.
Generator yalnız etibarlı Microsoft/.NET Foundation imzası ilə və ya .NET quraşdırma qovluğundan yüklənir.

## Məhdudiyyətlər

- Səhvlər yalnız açıq fayl üçün göstərilir. XAML faylının özü redaktə və yoxlanış olunmur.
- csproj statik oxunur: build zamanı kod yaradan qeyri-standart targetlər, Razor, Protobuf və imzasız generatorlar dəstəklənmir.
- `TargetFrameworks` siyahısından birinci hədəf yoxlanılır.
- SQL: oflayn yoxlama qaydalara əsaslanır; tam yoxlama serverə qoşulanda olur. PostgreSQL və MySQL dəstəklənmir.
- PowerShell: cmdlet parametrləri tamamlanmır, analiz Windows PowerShell 5.1 ilə aparılır.
- HTML-də `<script>` daxilindəki JavaScript yoxlanmır.
- Notebook çıxışları fayla yazılmır (.ipynb deyil); şəkil və qrafik (matplotlib) göstərilmir.
- PowerShell-də `Read-Host` və C#-da `Console.ReadLine` proqramın içində işləmir: Ctrl+F5 ilə xarici konsolda işlədin.
- Python və JS-də üçüncü tərəf kitabxanaların metodları yoxlanılmır.
- Python və JS-də ad yoxlaması qaydalara əsaslanır, dinamik kodda nadir yalançı xəbərdarlıq ola bilər.
- `dynamic` və tipi bilinməyən dəyərlərdə tamamlama məhduddur.
- Bütün layihədə axtarış, "tərifə keç" və adın layihə üzrə dəyişdirilməsi yoxdur.
- Çoxlu kursorda Shift+oxlarla seçimi genişləndirmək və hər kursora ayrıca yapışdırmaq yoxdur (digər düymələr əlavə kursorları sıfırlayır).
- Redaktor WPF-dir, yalnız Windows-da işləyir.

## Yığma və test

    .\build.ps1          # vahid testlər + app\ qovluğuna publish (proqram bağlı olmalıdır)
    .\build.ps1 -Full    # + Python stdlib və npm fayllarında yalançı xəta yoxlaması

Ayrı test rejimləri (UI testləri pəncərə açır):

    Tests\bin\Release\net10.0-windows\Tests.exe --ui <qovluq>
    Tests\bin\Release\net10.0-windows\Tests.exe --session <qovluq>
    Tests\bin\Release\net10.0-windows\Tests.exe --exec <qovluq>
    Tests\bin\Release\net10.0-windows\Tests.exe --scenarios <qovluq>
    Tests\bin\Release\net10.0-windows\Tests.exe --features <qovluq>
    Tests\bin\Release\net10.0-windows\Tests.exe --languages <qovluq> [real fayllar]
    Tests\bin\Release\net10.0-windows\Tests.exe --sqlui <qovluq>
    Tests\bin\Release\net10.0-windows\Tests.exe --keys <qovluq>
    Tests\bin\Release\net10.0-windows\Tests.exe --robust <qovluq> <böyük.cs> [skriptlər]
    Tests\bin\Release\net10.0-windows\Tests.exe --complete-real <a.csproj> <b.csproj>
    Tests\bin\Release\net10.0-windows\Tests.exe --projects --mutate <a.csproj> <b.csproj>
