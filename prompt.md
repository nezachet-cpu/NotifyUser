# Итоговый промпт: NotifyUser.exe

Ты — senior .NET-разработчик с экспертизой в Win32 API, WinForms и работе с
сессиями Windows. Реализуй законченное консольное приложение на C# для Windows:
`NotifyUser.exe` — утилиту, показывающую окно уведомления в интерактивной сессии
активного пользователя (Console или RDP). Утилита запускается как `SYSTEM` из
PowerShell-скрипта и возвращает коды завершения.

**Все решения ниже зафиксированы. Не задавай уточняющих вопросов.** Если
какая-то деталь не описана, выбери минимальное разумное решение, не меняющее
зафиксированные требования. В ответе выдай полный код всех файлов и README, без
сокращений и без лишних рассуждений.

## 1. Технологические требования

- Windows-only, x64, **C# 5**, `.NET Framework 4.x` (в Windows 10/11 установлен 4.8).
- Никакого .NET SDK и внешних NuGet-пакетов. Компиляция — встроенным
  `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (C# 5) через
  `build.cmd`.
- Исходники должны быть строго C# 5: без nullable reference types, records,
  интерполяции строк, pattern matching, switch expressions, `using var`,
  локальных функций, `out var`, диапазонов, `nameof`, `??=`, `?.`, `=>`-членов,
  target-typed `new()` и прочих возможностей C# 6+.
- Exe не содержит CLR: он использует установленный .NET Framework 4.x, поэтому
  размер должен быть небольшим (порядка 100–200 КБ, а не десятки мегабайт).
- JSON-парсер и JSON-квотирование — собственные, без `System.Text.Json`
  (недоступен в .NET Framework без NuGet). Поддержать комментарии, trailing
  commas, UTF-8 BOM, строгую типизацию и запрет неизвестных полей.
- Консольный родительский процесс; WinForms-окно создаётся только в дочернем
  процессе.
- `app.manifest` с `dpiAware = true/pm`, `dpiAwareness = PerMonitorV2`,
  `asInvoker`, `longPathAware`; встраивается через `/win32manifest`.
- Иконка exe и встроенный логотип задаются на этапе компиляции.
- Целевая ОС должна иметь .NET Framework 4.x; отдельная установка runtime не
  требуется.

Исходный логотип компании: `C:\Project\Notif\logo3.png` (300×200 PNG с
прозрачностью). В проекте:

- скопировать его в `Assets/logo.png` и встроить через
  `/resource:Assets\logo.png,NotifyUser.Assets.logo.png`;
- сделать многоразмерный `Assets/app.ico` из эмблемы логотипа и встроить через
  `/win32icon:Assets\app.ico`;
- иконку 16×16 делать из эмблемы, а не из полного логотипа с текстом.

Если логотип недоступен, используй нейтральный placeholder и явно отметь это в
README.

## 2. Обязательные файлы

```text
build.cmd
app.manifest
Program.cs
NativeMethods.cs
SessionLauncher.cs
Config.cs
ConfigLoader.cs
Json.cs
AppPaths.cs
TextContentLoader.cs
ResponseService.cs
MarkdownParser.cs
NotifyForm.cs
AppLogger.cs
CommandLine.cs
Assets/logo.png
Assets/app.ico
NotifyUser.json
Run-NotifyUserAsSystem.ps1
README.md
```

Допускается добавить вспомогательные `.cs`-файлы, но перечисленные обязанности
должны быть реализованы.

## 3. Режимы работы и командная строка

```text
NotifyUser.exe [--config <path>] [--session auto|current|<id>]
               [--timeout-minutes <1..10080>]
```

| Параметр | Смысл |
|---|---|
| `--config <path>` | Путь к JSON. По умолчанию `NotifyUser.json` рядом с exe. Относительный путь — от текущего каталога; переменные окружения раскрываются. |
| `--session auto` | Автовыбор (по умолчанию). Учитывает `targetSessionId` из JSON. |
| `--session current` | Текущая сессия вызывающего процесса; режим отладки. Игнорирует `targetSessionId`. |
| `--session <id>` | Явный SessionId 1..65535; приоритет над JSON. |
| `--timeout-minutes <n>` | Жёсткий таймаут ожидания дочернего окна; по умолчанию 1440 (24 ч), максимум 10080. |
| `--help`, `-h`, `-?` | Справка, код 0. |
| `--child` | Внутренний режим UI. Не сочетается с `--session`. Не предназначен для ручного запуска. |

Неверные аргументы — код 11. Справка — 0.

**JSON-файл обязателен.** Его отсутствие, ошибка чтения или синтаксическая ошибка
— код 11. При этом **все поля JSON необязательны и имеют значения по умолчанию**.

Приоритет выбора сессии:

1. `--session <id>` или `--session current`;
2. иначе `targetSessionId` из JSON (при `--session auto`);
3. иначе активная сессия Console/RDP с не-SYSTEM пользователем, минимальная по
   `SessionId`.

## 4. Архитектура запуска

### Родитель

1. Прочитать и провалидировать JSON, включая выбор источника текста.
2. Перечислить сессии через `WTSEnumerateSessions`.
3. Для каждой сессии получить через `WTSQuerySessionInformation`:
   `WTSUserName`, `WTSDomainName`, `WTSConnectState`, `WTSClientProtocolType`.
4. Выбрать сессию по правилам выше. Протоколы: Console (0) и RDP (2).
   Состояние обязательно `WTSActive`. `Disconnected`, `Listening` и остальные
   состояния не используются.
5. Исключить сервисные и машинные учётные записи: `SYSTEM`, `LOCAL SERVICE`,
   `NETWORK SERVICE`, `ANONYMOUS LOGON`, `DWM-*`, `UMFD-*`,
   `Font Driver Host`, имена на `$`.
6. Получить токен пользователя:
   `WTSQueryUserToken` → `DuplicateTokenEx(TokenPrimary)` →
   `CreateEnvironmentBlock` → `CreateProcessAsUser`.
7. Запустить тот же exe с аргументами `--child --config <abs path>`:
   `lpDesktop = "winsta0\\default"`,
   `dwCreationFlags = CREATE_UNICODE_ENVIRONMENT | CREATE_NEW_CONSOLE`,
   `bInheritHandles = false`.
8. Передать пользовательский environment block; если его создать не удалось —
   предупредить в лог и использовать окружение родителя.
9. Скрыть новую консоль дочернего процесса (в `STARTUPINFO` использовать
   `STARTF_USESHOWWINDOW` + `SW_HIDE`; дополнительно `ShowWindow` только для
   собственной консоли). Не скрывать унаследованную консоль вызывающего
   процесса.
10. Ждать завершения дочернего процесса с жёстким таймаутом (по умолчанию 24 ч).
    При таймауте завершить дочерний процесс и вернуть 13 (или переопределённый
    `userTimeout`).
11. После завершения дочернего процесса, если это требуется для `response`,
    выполнить родительскую часть записи ответа.

### Дочерний процесс

1. Скрыть собственную новую консоль, если она отдельная.
2. Повторно прочитать конфигурацию (включая текст).
3. Запустить WinForms-окно в STA-потоке:
   `[STAThread]` + `ApplicationConfiguration.Initialize()` +
   `Application.Run(new NotifyForm(...))`.
4. Вернуть внутренний код результата, который родитель преобразует в публичный.

Все UI-операции — только в STA-потоке. В UI-потоке нельзя использовать
`Thread.Sleep`. Таймеры — `System.Windows.Forms.Timer`.

### Особые случаи

- `--session current` в обычной пользовательской сессии использует токен
  текущего процесса. Если `CreateProcessAsUser` не удался, допустим прямой
  `Process.Start` без нового консольного окна.
- `--session current` из сессии 0 возвращает 10: интерактивного рабочего стола
  там нет.
- Если процесс запущен не как SYSTEM, писать предупреждение в лог, но не падать.
- При отказе `WTSQueryUserToken`, `DuplicateTokenEx` или
  `CreateProcessAsUser` вернуть 12. В лог — Win32-код и понятная подсказка.
- Ошибка `WTSEnumerateSessions` — 12.

## 5. Конфигурация

Пример итогового `NotifyUser.json`:

```json
{
  "title": "Внимание",
  "text": "# Заголовок\n**Важно**: обновление сервера.\n*Сохраните работу*.\n\n- пункт 1\n- пункт 2\n\n1. шаг\n2. шаг\n\nПодробнее: [инструкция](https://example.com)",
  "textFile": null,
  "logoPath": null,
  "showLogo": true,
  "showTitle": true,
  "showText": true,
  "showButton": true,
  "buttons": "ok",
  "buttonText": "ОК",
  "cancelButtonText": "Отмена",
  "yesButtonText": "Да",
  "noButtonText": "Нет",
  "buttonCountdownSeconds": 10,
  "autoCloseSeconds": 30,
  "showOkTimerOnButton": true,
  "width": 600,
  "height": 400,
  "allowUserClose": false,
  "targetSessionId": null,
  "response": {
    "enabled": false,
    "destination": "file",
    "filePath": "%LOCALAPPDATA%\\Company\\NotifyUser\\response.json",
    "registryKey": "HKCU\\Software\\Company\\NotifyUser",
    "registryValueName": "Response"
  },
  "returnCodes": {
    "noActiveSession": 10,
    "invalidConfig": 11,
    "childProcessFailed": 12,
    "userTimeout": 13,
    "userClosed": 14,
    "cancel": 15,
    "no": 16
  }
}
```

### Поля и значения по умолчанию

| Поле | Тип | По умолчанию | Описание |
|---|---|---|---|
| `title` | string | `"Внимание"` | Заголовок окна и Label. Не пустой при `showTitle=true`; максимум 200 символов. |
| `text` | string | `""` | Inline markdown. Резервный источник после файлов; если пуст — встроенный текст. Максимум 200 000 символов. |
| `textFile` | string/null | `null` | Явный txt/md-файл. Относительный путь — от каталога JSON. Отсутствие явного файла — ошибка 11. |
| `logoPath` | string/null | `null` | Внешний логотип; `null` — встроенный. Относительный путь — от каталога JSON, переменные окружения раскрываются. |
| `showLogo` | bool | `true` | Показывать логотип. |
| `showTitle` | bool | `true` | Показывать заголовок внутри окна. |
| `showText` | bool | `true` | Показывать RichTextBox. |
| `showButton` | bool | `true` | Показывать кнопки. |
| `buttons` | string | `"ok"` | `ok`, `okCancel` или `yesNo` (без учёта регистра). |
| `buttonText` | string | `"ОК"` | Подпись OK / основной кнопки в `okCancel`. |
| `cancelButtonText` | string | `"Отмена"` | Подпись Cancel. |
| `yesButtonText` | string | `"Да"` | Подпись Yes. |
| `noButtonText` | string | `"Нет"` | Подпись No. |
| `buttonCountdownSeconds` | int/null | `null` | Блокирует **все** кнопки до нуля. `null`/`0` — сразу активны. Требует `showButton=true`. |
| `autoCloseSeconds` | int/null | `null` | Автозакрытие с кодом 0. `null`/`0` — выключено. Ответ при автозакрытии не пишется. |
| `showOkTimerOnButton` | bool | `true` | Показывать на основной кнопке `"{подпись} ({N})"`. Вторичные кнопки текст не меняют. |
| `width` | int | `600` | Ширина клиентской области, 320..3840. |
| `height` | int | `400` | Высота клиентской области, 240..2160. |
| `allowUserClose` | bool | `false` | Разрешить крестик и Alt+F4. Ручное закрытие — код 14, ответ не пишется. |
| `targetSessionId` | int/null | `null` | Явный SessionId для auto, 1..65535. |

`response` и `returnCodes` — вложенные объекты, описаны ниже.

### Валидация JSON

- Собственный JSON-парсер: имена полей регистронезависимы, поддерживаются
  комментарии, trailing commas и UTF-8 BOM; дублирующиеся свойства и неизвестные
  поля запрещены на корне и во вложенных `response`/`returnCodes`.
- Файл больше 1 МиБ отклонять.
- `showButton=false` требует `autoCloseSeconds > 0` или `allowUserClose=true`.
- `autoCloseSeconds >= buttonCountdownSeconds`, если оба > 0.
- Подписи используемых кнопок не пустые, максимум 100 символов; неиспользуемые
  могут быть пустыми.
- `buttons` нормализовать к `ok`, `okCancel`, `yesNo`.
- `response.destination` нормализовать к `file`/`registry`.
- Пути `response.filePath`/`logoPath`/`textFile` имеют ограничение длины 32 000.
- `response.registryValueName`: не пустой, до 255 символов, без `\`.
- `response.registryKey` валидировать: корень + непустой подключ.
- `returnCodes` — значения 2..255; коды `userClosed`, `cancel`, `no` должны быть
  разными.
- Ошибка парсинга/валидации/явного `textFile` — код 11 (с учётом
  `returnCodes.invalidConfig`, если JSON уже разобран).
- При синтаксической ошибке или неизвестном поле `invalidConfig` применить
  невозможно: всегда 11.

## 6. Источник текста

Порядок:

1. Явный `textFile` (относительно каталога JSON).
2. Автопоиск рядом с exe: `message.md`, затем `message.txt`.
3. Inline `text`.
4. Встроенный текст: `Пожалуйста, ознакомьтесь с уведомлением.`

Правила:

- `.md` и `.markdown` — markdown; `.txt` и остальные — обычный текст без
  разбора markdown.
- Чтение только UTF-8; BOM допускается; невалидный UTF-8 — ошибка.
- Файл не больше 1 МиБ; итоговый текст не больше 200 000 символов.
- Явно заданный отсутствующий `textFile` — ошибка 11.
- Ошибка чтения автоматического `message.md`/`message.txt` — предупреждение в
  лог и переход к следующему источнику.
- Автоматический файл имеет приоритет над inline `text`.
- Текст читается как родителем, так и дочерним процессом. Явный `textFile`
  должен проверяться до запуска окна.
- Для `.txt` не применять markdown-разметку, ссылки и списки.

## 7. Логотип и иконка

- Встроенный логотип обязателен. Он загружается при компиляции и показывается,
  если `logoPath` не задан.
- Если `logoPath` задан и файл читается — использовать его.
- Если внешний файл отсутствует/не читается — предупреждение в лог и
  **встроенный логотип**.
- `showLogo=false` — скрыть.
- `PictureBox.SizeMode = Zoom`.
- Иконка exe — `Assets/app.ico`, многоразмерная (16, 24, 32, 48, 64, 128, 256).
- Иконка и логотип не должны требовать внешних файлов во время работы.

## 8. Кнопки, таймеры и коды

| `buttons` | Основная | Вторичная | Коды по умолчанию |
|---|---|---|---|
| `ok` | OK | — | 0 |
| `okCancel` | OK | Cancel | 0 / 15 |
| `yesNo` | Yes | No | 0 / 16 |

- `buttonCountdownSeconds > 0` блокирует **все** кнопки. После нуля все кнопки
  активируются одновременно. `AcceptButton` на время блокировки должен быть
  `null`, чтобы Enter не обходил таймаут.
- Пока идёт таймаут, основная кнопка показывает `"{подпись} ({N})"` при
  `showOkTimerOnButton=true`; вторичная не меняет текст.
- Если `buttonCountdownSeconds` null/0 — все кнопки активны сразу.
- `autoCloseSeconds` закрывает окно с кодом 0. **Ответ не пишется.**
- Крестик/Alt+F4 при `allowUserClose=true` — код 14, **ответ не пишется**.
  При `allowUserClose=false` закрытие блокируется.
- Закрытие ОС/`ApplicationExitCall` — код 0, ответ не пишется.
- Основная кнопка OK/Yes — код 0. Cancel — `returnCodes.cancel` (15), No —
  `returnCodes.no` (16).
- Кнопки должны быть доступны только после таймаута. Ранние клики и Enter не
  должны закрывать окно.
- `showButton=false` — кнопок нет; должны быть `autoCloseSeconds > 0` или
  `allowUserClose=true`.
- Подписи по умолчанию: `ОК`, `Отмена`, `Да`, `Нет`.

## 9. Ответ `response`

```json
{
  "response": {
    "enabled": false,
    "destination": "file",
    "filePath": "%LOCALAPPDATA%\\Company\\NotifyUser\\response.json",
    "registryKey": "HKCU\\Software\\Company\\NotifyUser",
    "registryValueName": "Response"
  }
}
```

| Поле | По умолчанию | Описание |
|---|---|---|
| `enabled` | `false` | Мастер-переключатель записи ответа. |
| `destination` | `"file"` | Один получатель: `file` или `registry`. |
| `filePath` | `%LOCALAPPDATA%\Company\NotifyUser\response.json` | Путь файла. Относительный — от каталога JSON; переменные окружения раскрываются. |
| `registryKey` | `HKCU\Software\Company\NotifyUser` | Полная ветка с корнем. Поддерживать `HKCU`, `HKLM`, `HKCR`, `HKU`, `HKCC` и длинные имена корней. |
| `registryValueName` | `"Response"` | Имя значения `REG_SZ` с JSON. |

Ответ:

- пишется **только** при нажатии кнопки OK, Yes, Cancel или No;
- пишется **только** при `response.enabled=true`;
- не пишется при автозакрытии, крестике/Alt+F4, закрытии ОС, ошибке запуска;
- формат — JSON:

```json
{
  "time": "2026-12-14T14:00:15.0725152+03:00",
  "username": "DOMAIN\\user",
  "processId": 3076,
  "button": "ok"
}
```

- `time` — локальное время формирования ответа, ISO 8601 со смещением;
- `username` — `DOMAIN\User` пользователя дочернего UI-процесса; при записи
  родителем — пользователя целевой сессии;
- `processId` — PID дочернего UI-процесса;
- `button` — `ok`, `yes`, `cancel`, `no`.

### Файл

- UTF-8 без BOM, JSON с отступами;
- запись атомарная: временный файл в том же каталоге + `File.Move(..., overwrite: true)`;
- каталоги создаются; существующий файл перезаписывается.

### Реестр

- 64-битное представление (`RegistryView.Registry64`);
- ключ создаётся, значение перезаписывается;
- одно значение `REG_SZ` с **компактным** JSON.

### Гибридная запись

- Дочерний процесс под пользователем пишет **HKCU** и **файлы**.
- Родитель-SYSTEM пишет **HKLM/HKU/HKCR/HKCC** после завершения окна.
- Если дочерний процесс не смог записать файл, он передаёт родителю внутренний
  признак ошибки; родитель повторяет запись файла, используя окружение целевого
  пользователя.
- Если не удалось записать HKCU, родитель не подменяет пользовательскую ветвь.
- Передача служебных признаков child→parent не должна попадать в публичный код
  возврата. Например, можно использовать старшие биты внутреннего exit code и
  преобразовывать их в родителе.
- Автозакрытие должно быть отличимо от нажатия кнопки, чтобы родитель не писал
  ответ при `autoCloseSeconds` (иначе оба случая дадут код 0).
- Любая ошибка записи ответа — только предупреждение в лог; код возврата окна
  не меняется.
- HKCU/файлы пользователя доступны дочернему процессу; системные пути/HKLM —
  родителю.

## 10. Коды возврата

| Код | Смысл |
|---:|---|
| 0 | OK/Yes, автозакрытие, закрытие ОС. |
| 10 | Нет активной интерактивной сессии Console/RDP; выбранная сессия неактивна/Disconnected/Listening или без пользователя. |
| 11 | Ошибка аргументов, JSON, валидации, явного `textFile`. |
| 12 | Не удалось получить/продублировать токен или запустить дочерний процесс. |
| 13 | Истёк жёсткий таймаут ожидания. |
| 14 | Крестик/Alt+F4 при `allowUserClose=true`. |
| 15 | Cancel. |
| 16 | No. |
| 1 | Непойманное исключение или нештатный код дочернего процесса. |

`returnCodes`:

| Поле | По умолчанию |
|---|---:|
| `noActiveSession` | 10 |
| `invalidConfig` | 11 |
| `childProcessFailed` | 12 |
| `userTimeout` | 13 |
| `userClosed` | 14 |
| `cancel` | 15 |
| `no` | 16 |

Правила:

- значения 2..255;
- коды 0 и 1 не переопределяются;
- `userClosed`, `cancel`, `no` должны быть разными;
- `invalidConfig` применяется только к ошибкам, возникшим после успешного
  разбора JSON (валидация, чтение явного `textFile`);
- при синтаксической ошибке/неизвестном поле — 11;
- ошибки `response` не меняют код.

## 11. Окно WinForms

- `FormBorderStyle = FixedDialog`, `MaximizeBox = false`, `MinimizeBox = false`.
- `StartPosition = Manual`; центрирование по
  `Screen.PrimaryScreen.WorkingArea` (не `Screen.FromPoint`/`CenterScreen`).
- `AutoScaleMode = Dpi`, `AutoScaleDimensions = 96×96`.
- `ClientSize` из `width`/`height`.
- `TopMost = true`.
- `Text` окна — `title` (или `NotifyUser`, если заголовок скрыт).
- Заголовок Label: `Segoe UI Semibold`, ~14pt, DPI-aware; скрывается по
  `showTitle`.
- Логотип: PictureBox слева в шапке, `SizeMode = Zoom`; скрывается по
  `showLogo`. Справа от него — Label заголовка.
- RichTextBox: `ReadOnly`, `BorderStyle = None`, `ScrollBars = Vertical`,
  `WordWrap = true`, `Dock = Fill`, шрифт `Segoe UI` ~10.5pt; скрывается по
  `showText`.
- Кнопки: снизу справа, основная затем вторичная; высота ~38 логических пикселей;
  подписи из конфигурации; `showButton=false` скрывает весь блок.
- Окно нельзя перетаскивать: отсекать `WM_MOVING`,
  `WM_NCLBUTTONDOWN` с `HTCAPTION`, `WM_SYSCOMMAND` с `SC_MOVE`.
- `ControlBox = allowUserClose`. При false крестика нет.
- Alt+F4 перехватывать при `allowUserClose=false` через `WM_SYSKEYDOWN` + `VK_F4`.
- В `FormClosing` блокировать `UserClosing` (и аналогичные попытки закрытия) при
  `allowUserClose=false`. При `allowUserClose=true` ручное закрытие → код 14.
- Окно фиксированного размера (`FixedDialog`); ресайза нет. Текст переносится по
  доступной ширине, при переполнении — вертикальный скролл.
- Все UI-операции — в STA-потоке.

## 12. Markdown

Лёгкий парсер без внешних зависимостей:

- `# Heading` (поддерживать 1..6) — крупный жирный шрифт;
- `**bold**`;
- `*italic*`;
- `- item` и `* item` — маркированный список;
- `1. item` — нумерованный список;
- `[text](url)` — ссылка;
- экранирование `\*`, `\#`, `\[`, `\\` и т. п.

Рендер в RichTextBox через `SelectionFont`, `SelectionColor`,
`SelectionBullet`, `SelectionIndent`.

Ссылки:

- кликабельные;
- открытие через `Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })`;
- разрешены только `http`, `https`, `mailto`;
- для явных ссылок вести карту диапазонов символов; `DetectUrls` отключить,
  чтобы не было двойного открытия.

Для `.txt` использовать отдельный plain-рендер без разбора markdown и без
ссылок.

## 13. Логирование

- Простой собственный потокобезопасный файловый writer без внешних пакетов.
- Основной путь: `%ProgramData%\Company\NotifyUser\logs\NotifyUser-YYYYMMDD.log`.
- Fallback: `%LOCALAPPDATA%\Company\NotifyUser\logs`, затем
  `%TEMP%\Company\NotifyUser\logs`.
- UTF-8 без BOM; запись с `FileShare.ReadWrite | FileShare.Delete`.
- Логировать: запуск, выбор сессии, параметры окна, источник текста, путь/ветку
  ответа, предупреждения, ошибки, полный стек исключений, результат child.
- Ошибка логирования не влияет на код возврата.

## 14. PowerShell-скрипт от SYSTEM

`Run-NotifyUserAsSystem.ps1` должен:

- запускаться из elevated PowerShell или от SYSTEM;
- поддерживать два режима:
  1. `ScheduledTask` (по умолчанию): временное задание через
     `schtasks /Create ... /RU SYSTEM /RL HIGHEST`, запуск через
     `schtasks /Run`, worker от SYSTEM вызывает `NotifyUser.exe`, проверяет
     `$LASTEXITCODE` и пишет код в result-файл; основной скрипт ждёт result и
     удаляет задание;
  2. `PsExec`: запуск себя с `-Worker` через `PsExec -accepteula -s -nobanner`;
- использовать сгенерированную PowerShell-обёртку (UTF-8 BOM) в
  `%ProgramData%\Company\NotifyUser`, чтобы не упираться в лимит `/TR` и
  поддерживать Unicode-пути;
- проверять `$LASTEXITCODE` у `NotifyUser.exe` в worker;
- проверять коды `schtasks`;
- возвращать код уведомления как свой exit code;
- удалять временное задание/обёртку/result-файл;
- иметь параметры и defaults: `ExePath`, `ConfigPath`, `Session=auto`,
  `SessionId=0`, `TimeoutMinutes=1440`, `Mode=ScheduledTask`,
  `PsExecPath=psexec.exe`, внутренние `Worker`, `ResultFile`;
- `-Session current` не использовать из SYSTEM-задачи: это режим только для
  прямого запуска worker в пользовательской сессии.

## 15. README

README обязан содержать:

- описание архитектуры и режимов parent/child;
- все CLI-параметры и их defaults;
- полную схему JSON и таблицу всех полей с defaults;
- источники текста и правила приоритета;
- описание логотипа/иконки;
- поведение кнопок, таймеров, автозакрытия и ручного закрытия;
- код-таблицу и правила `returnCodes`;
- JSON-формат ответа и оба получателя (`file`, `registry`);
- гибридную схему записи ответа;
- пример PowerShell-скрипта для SYSTEM;
- коды возврата и диагностику;
- ограничения и принятые решения.

## 16. Принятые решения и ограничения

- JSON обязателен; все поля имеют значения по умолчанию.
- Окно FixedDialog, ресайза нет; TopMost.
- Все кнопки заблокированы до `buttonCountdownSeconds=0`; автозакрытие — код 0;
  ответ при автозакрытии не пишется.
- Ответ пишется только при нажатии кнопок и только при `response.enabled=true`.
- Не писать ответ при крестике/Alt+F4/закрытии ОС.
- Один получатель ответа: файл или реестр.
- HKCU/файлы — child, HKLM/системные ветки — parent; файл при отказе child
  повторяет parent.
- Ошибка записи ответа — warning, код не меняется.
- `--session current` — отладочный режим; из сессии 0 — код 10.
- Код 1 зарезервирован; переопределения 2..255.
- При отсутствии внешнего логотипа — встроенный fallback.
- Иконка exe и встроенный логотип обязательны.

## 17. Критерии приёмки

- `build.cmd` собирает `publish\NotifyUser.exe` встроенным `csc.exe` (C# 5) без
  ошибок и предупреждений; .NET SDK не используется.
- Размер exe — порядка 100–200 КБ: CLR не входит в exe, используется
  установленный .NET Framework 4.x.
- Без JSON-файла — код 11.
- При ошибке JSON/валидации окно не создаётся.
- При отсутствии активной сессии — 10, с переопределением.
- При отказе запуска child — 12.
- Жёсткий таймаут — 13.
- OK/Yes/автозакрытие — 0, Cancel — 15, No — 16, ручное закрытие — 14.
- Все кнопки недоступны до конца countdown; ранние клики и Enter не срабатывают.
- Автозакрытие и крестик не создают ответ.
- Включённый `response` на OK/Yes/Cancel/No создаёт корректный JSON в файле или
  реестре; ошибка записи не меняет код.
- HKCU/файл пишет child; HKLM — parent; файл при ошибке child — fallback parent.
- Встроенный логотип отображается без `logoPath`; отсутствие внешнего файла
  приводит к fallback.
- Иконка exe и встроенный логотип присутствуют.
- `textFile` и автопоиск `message.md`/`message.txt` работают; `.txt` — plain,
  `.md` — markdown; отсутствующий явный файл — 11.
- В `NotifyForm` нет `Thread.Sleep` в UI-потоке.
- README полностью описывает итоговое поведение.

## 18. Формат ответа

Выдай полный код всех перечисленных файлов и README. Не задавай вопросов и не
сокращай код. Если проект уже существует, приведи его в соответствие с этим
промптом.
