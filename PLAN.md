# План разработки NotifyUser.exe (новая реализация)

Новая реализация пишется с нуля в `C:\Users\VM2\Claude Code\Notif` по `prompt.md`.
Старый код (`Old\`) используется только как справочник.

## Этапы

1. **Каркас и ассеты.** `build.cmd` (csc.exe C# 5, `/langversion:5 /warnaserror+`,
   x64, иконка, манифест, ресурс логотипа), `app.manifest`
   (PerMonitorV2, asInvoker, longPathAware). `Assets/logo.png` = `logo3.png`;
   `Assets/app.ico` (16…256) генерируется из эмблемы (круг «N» без текста).
2. **Json.cs.** Свой парсер: комментарии, trailing commas, BOM, дубликаты
   ключей запрещены, строгие типы, **лимит глубины вложенности (64)** и
   итеративная обработка вместо бесконечной рекурсии — нет StackOverflow.
   Квотирование строк для ответа.
3. **Config / ConfigLoader / TextContentLoader / AppPaths / CommandLine.**
   Все поля, defaults, валидация, коды 11 / `invalidConfig`, порядок
   источников текста, строгий UTF-8, лимиты 1 МиБ / 200 000 символов.
4. **SessionLauncher + NativeMethods.** WTS-перечисление, фильтр служебных
   учёток, `WTSQueryUserToken → DuplicateTokenEx → CreateEnvironmentBlock →
   CreateProcessAsUser`, скрытая консоль, Job-объект (child не переживает
   родителя), жёсткий таймаут → 13. Внутренний протокол exit-кода child
   (магия в старших битах + флаг «файл не записан»), не протекающий наружу.
5. **NotifyForm + MarkdownParser.** FixedDialog, TopMost, запрет перемещения,
   блокировка Alt+F4/крестика, countdown всех кнопок (AcceptButton = null),
   автозакрытие, markdown (заголовки, bold/italic, списки, ссылки,
   экранирование) и plain-режим для `.txt`. **Окно ограничивается рабочей
   областью экрана**: кнопки всегда видимы, текст прокручивается; пересчёт
   при смене DPI/разрешения.
6. **ResponseService.** Файл (UTF-8 без BOM, атомарно) / реестр
   (Registry64, компактный JSON). Гибрид: child пишет файл и HKCU,
   parent — HKLM/HKU/HKCR/HKCC и повтор файла. **Защита от junction/symlink/
   hardlink**: запись идёт через пошаговое открытие каталогов дескрипторами
   (`NtCreateFile` относительно родителя, без следования reparse points,
   каталоги удерживаются без `FILE_SHARE_DELETE`), временный файл создаётся
   с `FILE_CREATE`, затем rename по дескриптору с заменой. Только локальные
   диски, без UNC/устройств/ADS.
7. **AppLogger.** Потокобезопасный, `%ProgramData%` → `%LOCALAPPDATA%` →
   `%TEMP%`. От SYSTEM лог пишется только в каталог с проверенными
   владельцем/ACL (иначе fallback), файл открывается без следования
   ссылкам, hardlink отклоняется.
8. **Run-NotifyUserAsSystem.ps1.** Режимы ScheduledTask / PsExec. Рабочий
   каталог `%ProgramData%\Company\NotifyUser` **с явным защищённым ACL**
   (SYSTEM + Administrators, без наследования, проверка владельца и
   reparse point) — обёртку `task-*.ps1` пользователь не может подменить.
   Result-файл пишется атомарно (temp + rename), чтение с повторами —
   **нет гонки на пустом файле**.
9. **Сборка и тесты.** Сборка без предупреждений, размер exe; тестовый
   прогон JSON-парсера и валидации (включая глубокую вложенность), коды
   возврата без JSON / с ошибкой, `--help`, UI-проверка через UI Automation
   в режиме `--session current` (countdown, Enter, кнопки, ответ в файл/HKCU).
10. **README.md** со всеми разделами из п. 15 промпта.

## Отклонения, вынужденные .NET Framework

- `ApplicationConfiguration.Initialize()` из .NET 6+ нет — делается
  собственный статический класс `ApplicationConfiguration` с тем же именем.
- `File.Move(..., overwrite: true)` нет — атомарная замена делается
  rename-ом по дескриптору с `ReplaceIfExists`.
- Исходного `C:\Project\Notif\logo3.png` нет — берётся идентичный
  `Old\logo3.png`.
