# claude-split — техническое задание на переписывание на C#

Документ описывает **существующее рабочее приложение** (PowerShell 5.1 + WinForms) настолько точно, чтобы его можно было переписать на C# без потери поведения. Все числа, порты, имена файлов и подводные камни — из реальной работающей системы.

---

## 1. Что делает приложение

Windows-клиент, который заворачивает **только выбранные домены** в VLESS/Reality (или SOCKS5/HTTP) туннель, а весь остальной трафик оставляет напрямую, где его обрабатывает zapret (обход DPI для YouTube/Discord).

Ключевая идея: **системный PAC-файл** решает, что идёт через локальный прокси, а что напрямую. Никаких TUN-адаптеров, никакого перехвата всего трафика.

```
Claude / ChatGPT / выбранные сайты ──► PAC ──► xray (127.0.0.1:10809) ──► сервер
Всё остальное ───────────────────────► DIRECT ──► zapret ──► интернет
```

### Что приложение НЕ делает

- Не поднимает TUN/VPN-адаптер и не меняет маршруты.
- Не заворачивает весь трафик (кроме режима «YouTube через VPN»).
- Не читает и не хранит аккаунты Anthropic/OpenAI.
- Не работает без прав администратора для zapret и firewall (UAC один раз).

---

## 2. Расположение на машине

| Что | Путь |
|---|---|
| Рабочая копия (твоя) | `C:\Users\R2D2\Documents\deepseek-harness\default-workspace\claude-vpn` |
| Публичный репозиторий | `C:\Users\R2D2\Documents\deepseek-harness\default-workspace\claude-split` |
| GitHub | https://github.com/4crist1an/claude-split |
| Точка входа | `proxy\start-all.ps1`, ярлык «Claude VPN» на рабочем столе |
| Скрипты | `proxy\*.ps1` |
| Ядро xray | `bin\xray.exe` (скачивается при первом запуске) |
| zapret | `zapret\` (скачивается с Flowseal/zapret-discord-youtube) |
| Конфиг | `proxy\config.json` |
| Состояние узлов | `proxy\nodes.json` |
| Логи | `proxy\app.log`, `proxy\zapret-run.log` |

---

## 3. Структура файлов (что во что переписывать)

| PowerShell | Назначение | Класс в C# |
|---|---|---|
| `app.ps1` | GUI, таймеры, трей, обработчики | `MainForm`, `TrayController` |
| `lib.ps1` | конфиг, подписки, парсинг VLESS, PAC, xray, kill-switch | `ConfigService`, `SubscriptionService`, `VlessParser`, `PacService`, `XrayService`, `KillSwitchService` |
| `pac.ps1` | локальный HTTP-сервер PAC на TcpListener :18080 | `PacServer` |
| `zapret-lib.ps1` | скачивание/обновление zapret, пресеты, запуск | `ZapretService` |
| `zapret-uac.ps1` | запуск пресета в UAC-процессе (живёт, пока жив winws) | `ZapretRunner` (отдельный exe/режим) |
| `zapret-kill.ps1` | taskkill winws в UAC-процессе | `ZapretKiller` |
| `kill-audit.ps1` | локальная проверка защиты | `KillSwitchAudit` |
| `install-killswitch.ps1` / `uninstall-killswitch.ps1` | правила firewall | `KillSwitchInstaller` |
| `update-zapret.ps1` | обновление с GitHub | `ZapretUpdater` |
| `bench.ps1` | автоподбор пресета | `ZapretBenchmark` |
| `start-all.ps1` | автозапуск: PAC, xray, zapret, окно | `StartupFlow` |
| `bootstrap.ps1` | первичное скачивание xray и zapret | `Bootstrap` |
| `tail.ps1` | окно логов | `LogViewer` |

---

## 4. Конфиг `proxy\config.json`

```json
{
  "subscriptions": [ { "name": "Подписка 83b3", "url": "https://.../sub/<base64>" } ],
  "activeSub": "Подписка 83b3",
  "manual": [
    { "name": "45.38.107.97:6014", "host": "45.38.107.97", "port": 6014,
      "kind": "http", "user": "fkowqayt", "pass": "qxr5cevgwmy2",
      "sub": "вручную", "id": "", "flow": "", "sni": "", "pbk": "", "sid": "", "fp": "" }
  ],
  "selectedNode": "152.232.57.104:1443",
  "mode": "zapret",
  "sites": ["spotify.com", "chatgpt.com", "openrouter.ai"],
  "killSwitch": true,
  "autoZapret": true,
  "checkUpdates": false,
  "codex": true,
  "zapretPreset": "general (ALT).bat"
}
```

Правила:

- `selectedNode` — ключ `host:port`. **Никогда не менять автоматически** (Claude не любит смену IP).
- `mode`: `zapret` (медиа напрямую) или `vpn-all` (медиа в туннель).
- `sites` — домены пользователя; пусто = только Claude.
- `codex` — включает OpenAI-домены и переменные окружения.
- `manual[].sub` всегда строка `вручную` — по ней отличаются ручные серверы от подписочных.
- Файл читать/писать целиком, с временным файлом и атомарной заменой.

---

## 5. Подписки

1. Скачать URL (curl/HttpClient, таймаут 25 с, UA `v2rayN/6.31`).
2. Тело может быть base64 (стандарт или URL-safe, без паддинга) либо plain-список `vless://...` по строкам.
3. Base64: добавить `=` до кратности 4, заменить `-`→`+`, `_`→`/`, декодировать UTF-8.
4. Каждая строка `vless://uuid@host:port?params#Name`.
5. **Отбрасывать служебные строки**: названия с `t.me`, `shuka.site`, `Приложение`, `Перейдите`, пустые.
6. `security=reality` без `pbk` — пропускать. `security=tls` — оставлять (xhttp/ws узлы).
7. Дедупликация по ключу **`name|host:port`** (не только host:port — бывают узлы с одинаковым адресом и разным SNI).
8. Сохранять `nodes.json`: `[{name, host, port, id, flow, sni, pbk, sid, fp, type, security, path, hostHeader, alpn, sub}]`.
9. `Get-AllNodes`: сначала `manual`, затем узлы активной подписки. Без активной подписки — только ручные.

---

## 6. Ручные серверы

- Типы: VLESS (ссылка), SOCKS5, HTTP.
- Формат для SOCKS5/HTTP: `socks5://user:pass@host:port` / `http://user:pass@host:port`.
- Валидация с понятными ошибками (это требование пользователя):
  - нет `scheme://` → «нужен формат: socks5://логин:пароль@хост:порт»;
  - нет host → «в ссылке нет адреса сервера»;
  - нет port → «в ссылке нет порта»;
  - ошибка `Uri` → «не удалось разобрать ссылку».
- Ошибка показывается MessageBox + в статус-строке.
- Удаление ручного сервера: кнопка «Удалить» и правый клик по списку. Подписочные удалить нельзя — сообщение «удаляется вместе с подпиской».
- Битые записи (пустой host/port) вычищаются автоматически при обновлении списка.

---

## 7. xray

### Запуск

- Бинарник: `bin\xray.exe`, **официальный** XTLS/Xray-core (Windows-64). Не брать сборку из v2rayN: у неё манифест требует администратора и каждый запуск дергает UAC.
- Запуск **без ShellExecute**: `ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true }`. `Start-Process` в PowerShell 5.1 идёт через ShellExecute и для xray падает с «operation was canceled by the user».
- Остановка: `Stop-Process -Force`, пауза 400 мс.

### Конфиг `proxy\xray.json`

```json
{
  "log": { "loglevel": "warning" },
  "inbounds": [
    { "tag": "socks", "port": 10808, "listen": "127.0.0.1", "protocol": "socks",
      "settings": { "auth": "noauth", "udp": true } },
    { "tag": "http", "port": 10809, "listen": "127.0.0.1", "protocol": "http", "settings": {} }
  ],
  "outbounds": [ { ... } ]
}
```

### Outbound VLESS

- `protocol: "vless"`, `settings.vnext[0] = { address, port, users: [{ id, encryption: "none", flow }] }`.
- `streamSettings.network`: `tcp` | `ws` | `splithttp` (для `type=xhttp`) | `grpc`.
- `security`: `reality` → `realitySettings { serverName, fingerprint, publicKey, shortId }`;
  `tls` → `tlsSettings { serverName, fingerprint, alpn? }`.
- `ws` → `wsSettings { path, headers: { Host } }`; `splithttp` → `splithttpSettings { path, host }`.

### Outbound SOCKS/HTTP

- `protocol: "socks"` | `"http"`, `settings.servers = [{ address, port, users? }]`.

### Важно

- JSON писать **без BOM** (`new UTF8Encoding(false)`), иначе xray падает: `invalid character '\ufeff'`.
- Проверка соединения: `curl --proxy http://127.0.0.1:10809 https://claude.ai/cdn-cgi/trace`, парсить `ip=`/`loc=`.

---

## 8. PAC-сервер

- Собственный `TcpListener` на `127.0.0.1:18080` (**не** HttpListener: он требует URL ACL и админа).
- Отвечает на любой GET, но:
  - `GET /id` → возвращает папку установки (по нему приложение понимает, что порт занят своей/чужой копией);
  - иначе → PAC-скрипт.
- PAC генерируется **на каждый запрос** из config.json (правки применяются без перезапуска).

### Генератор условий

```js
function FindProxyForURL(url,host){
  if (dnsDomainIs(host,".claude.ai")||host=="claude.ai"|| ... ) {
    return "PROXY 127.0.0.1:10809; SOCKS5 127.0.0.1:10808; DIRECT";
  }
  return "DIRECT";
}
```

- `dnsDomainIs(host,".domain")` покрывает поддомены, `host=="domain"` — сам домен.
- Базовые домены: `claude.ai, claude.com, anthropic.com, claudeusercontent.com`.
- `sites` добавляются к базовым.
- `codex=true` добавляет: `openai.com, chatgpt.com, oaistatic.com, oaiusercontent.com, chatgpt.livekit.cloud`.
- `mode=vpn-all` добавляет медиа: `youtube.com, googlevideo.com, ytimg.com, ggpht.com, youtu.be, youtube-nocookie.com, discord.com, discord.gg, discordapp.com, discordapp.net, discord.media`.

### Установка системного PAC

```
HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings
  AutoConfigURL = http://127.0.0.1:18080/proxy.pac?v=<unix>
```

После записи — P/Invoke `InternetSetOption(NULL, 39, ...)` и `InternetSetOption(NULL, 37, ...)` (SETTINGS_CHANGED / REFRESH). Параметр `?v=` обязателен: иначе Chrome кэширует старый PAC.

Снятие: удалить `AutoConfigURL`, вызвать те же InternetSetOption.

---

## 9. Kill-switch (firewall)

### Идея

Claude (и его дочерние exe) не может выйти в интернет напрямую — только через локальный прокси. Loopback Windows не фильтрует, поэтому `127.0.0.1:10809` работает, а всё остальное режется.

### Правила

- Только **Outbound + Block + Program** (по одному правилу на exe).
- Имена правил: `ClaudeSplitGuard block N`, плюс `block package` по PackageFamilyName.
- Пакетное правило создавать, но **не полагаться** на него: для MSIX desktop-bridge оно применяется не всегда.

### Критично: поиск правил по программе, а не по имени

Проверка защиты должна перебирать все Outbound/Block правила и сравнивать `Get-NetFirewallApplicationFilter.Program` с текущими путями Claude. Иначе после смены версии/имени правила проверка врёт «правил нет».

### Критично: версия Claude меняется вместе с путём

```
C:\Program Files\WindowsApps\Claude_<version>_x64__pzs8sxrjxfjjc\app\claude.exe
```

После обновления или **отката** версии старые правила указывают в несуществующую папку. Нужен автохил:

- при старте и раз в 2 минуты: если `killSwitch=true` и текущие пути Claude не покрыты — пересоздать правила;
- приложение при автозапуске уже elevated, поэтому пересоздание идёт без UAC.

### Аудит (локальный, без сети)

1. Windows Firewall включён (все профили) — иначе FAIL.
2. Есть правила, блокирующие текущий claude.exe — иначе FAIL.
3. Путь найденного exe совпадает с установленным.
4. Нет Established-соединений Claude на не-loopback адреса — иначе FAIL с подсказкой «закрой и открой Claude: правила не рвут уже открытые соединения».
5. Прокси слушает 10809 — иначе WARN.
6. Вердикт: «Защита работает» / «Работает, но есть замечания» / «Защита НЕ работает».

---

## 10. zapret — самый сложный узел

### Что это

`zapret\` — сторонний проект Flowseal, скачивается с GitHub releases. Внутри `bin\winws.exe` (драйвер WinDivert), десятки пресетов `*.bat`.

### КРИТИЧНО: winws работает только из UAC-процесса

Проверено на практике:

- запуск из **планировщика** (`/rl HIGHEST`) → `windivert: error opening filter: Access is denied`;
- запуск из **демона**, поднятого через RunAs → тот же отказ;
- запуск из процесса, поднятого **UAC-подтверждением** → работает.

Поэтому схема:

1. `zapret-uac.ps1` запускается через `ProcessStartInfo { Verb = "runas" }`.
2. Он гасит старый `winws`, собирает `_run_current.bat` из выбранного пресета (удаляя `start "..." /min`, чтобы winws остался дочерним и процесс жил), запускает `cmd /c bat > zapret-run.log 2>&1` **в foreground**.
3. UAC-процесс живёт, пока работает winws.
4. Остановка — отдельный `zapret-kill.ps1` через UAC: `taskkill /PID <id> /T /F`.

Приложение только **запускает** эти процессы и ждёт появления `winws` (до 30×700 мс).

### Пресеты

- Список: `zapret\*.bat`, исключая `service.bat` и `_run_*`.
- Пресеты различаются по провайдерам: у одного работает `general.bat`, у другого только `general (ALT).bat`. У пользователя на момент написания работает `general (ALT).bat`; `general.bat` даёт YouTube 000.
- Дефолт — `general (ALT).bat`; если он не поднялся, попробовать `general.bat`.

### UI-логика кнопки

Одна кнопка «Применить»/«Завершить»:

- zapret остановлен → «Применить», запускает выбранный пресет;
- zapret работает и в списке выбран **тот же** пресет → «Завершить», останавливает;
- zapret работает, но выбран **другой** пресет → «Применить», перезапускает с новым.

Состояние обновляется таймером раз в 3 секунды; при смене пресета в списке кнопка меняется сразу.

### Обновление

- GitHub API `repos/Flowseal/zapret-discord-youtube/releases/latest`, сравнение с `zapret\version.json`.
- Скачать zip, распаковать, заменить папку, дописать в `lists\list-exclude-user.txt` домены Claude, чтобы zapret не трогал трафик туннеля.

### Бенчмарк (3–4 минуты)

Перебрать пресеты: запустить, подождать, проверить `https://www.youtube.com/` и `https://discord.com/` (score 2+2+1), выбрать лучший по score и avg ms, сохранить в конфиг.

---

## 11. Автозапуск

- **VBS-файл в Startup** (`%APPDATA%\...\Startup\ClaudeVPN.vbs`), запускает `start-all.ps1 -Minimized` скрыто.
- Приложение стартует **без прав администратора** — это обязательно: иначе некому показать UAC-запрос для zapret.
- `-Minimized`: окно скрыто; если соединения нет — окно показывается само.
- Задача планировщика для самого приложения **не используется** (ломает zapret).

---

## 12. Трей

- Иконка меняет цвет: зелёная — подключено, жёлтая — подключение, красная — нет соединения.
- Меню: «Статус: <текст>» (цветной), «Открыть окно», «Проверить связь», «Остановить всё и выйти».
- «Остановить всё и выйти»: Stop-Xray, Stop-Zapret (UAC kill), Stop-PacServer, Clear-SystemPac, затем выход.
- Крестик окна = свернуть в трей (не выход).

---

## 13. Вкладки UI

### VPN

- «Подписки»: ComboBox, «Обновить», «Удалить».
- Тип (Подписка/VLESS/SOCKS5/HTTP) + поле ввода + «Добавить», подсказка по формату.
- «Сервер»: ComboBox, **сгруппированный**: невыбираемые заголовки `── VLESS ──`, `── SOCKS5 ──`, `── HTTP ──`, затем заголовки подписок с их именами. Группа показывается только если в ней есть серверы. Клик по заголовку возвращает предыдущий выбор.
- Элемент списка: `• Имя — 160 мс` (без адреса; адрес показывается в статус-строке при выборе). `DropDownWidth` шире поля.
- Кнопки: «Подключить», «Пинг», «Удалить» (только для ручных).
- Статусы: `Claude: VPN, выход IP (локация)`, `YouTube: код`, `Discord: код`, режим.
- Поле «Сайты через VPN» (по одному в строке, автосохранение).
- Блок zapret: статус, пресет ComboBox, «Применить»/«Завершить», «Проверить обновление zapret», «Подобрать пресет».

### Claude

- Статус kill-switch, кнопки «Включить/Выключить защиту» и «Проверить защиту».
- Список правил и текст аудита.

### Настройки

- «Запускать при входе в Windows» (VBS),
- «Запускать zapret вместе с приложением»,
- «Проверять обновление zapret при старте»,
- «Codex / ChatGPT через VPN»,
- «Сохранить настройки», информационное поле.

---

## 14. Codex / ChatGPT

Галочка `codex` делает два действия:

1. PAC получает домены OpenAI (см. §8).
2. В **пользовательские** переменные окружения пишутся:
   - `HTTP_PROXY = http://127.0.0.1:10809`
   - `HTTPS_PROXY = http://127.0.0.1:10809`
   - `NO_PROXY = localhost,127.0.0.1,::1`

Выключение удаляет их **только если** текущее значение совпадает с нашим (не затирать чужой прокси).

CLI (Codex, node/npm) PAC не читает — только env. Браузер и ChatGPT Desktop используют PAC.

---

## 15. Производительность и отзывчивость (обязательные требования)

- Сетевые проверки (Claude/YouTube/Discord) **нельзя** делать в UI-потоке: на заблокированных сайтах curl висит до таймаута и окно «замерзает» на 20–25 секунд. Делать в фоне (Task/Job) с обновлением через таймер; таймаут 5 секунд.
- Запуск/остановка zapret — в отдельном процессе, UI не блокировать (UAC может висеть).
- Один экземпляр приложения: именованный мьютекс `Global\ClaudeVPN_SingleInstance`; второй экземпляр показывает/активирует окно первого (с ретраем поиска окна ~5 с) и выходит.
- Старт окна ≤ 2 секунд.

---

## 16. Файлы и гонки

- Логи писать с `append`; файл `zapret-run.log` может быть занят работающим winws — при ошибке удаления писать в `zapret-run-alt.log`.
- Никогда не запускать второй `winws` параллельно: перед стартом убить старый (`taskkill /T /F`) и подождать 1.5 с, иначе WinDivert отдаёт «Access is denied» / «A copy of winws is already running with the same filter».
- Защита от параллельных стартов: именованный мьютекс `Global\ClaudeSplitZapretLock`, плюс «если уже запущен тот же пресет — не перезапускать».

---

## 17. Требования к C#-реализации

- .NET 8, WinForms (или WPF) — визуально как сейчас, тёмная тема.
- Single-instance: `Mutex` + активация окна.
- Процессы: `ProcessStartInfo` c `UseShellExecute=false` для xray/PAC/логова; `UseShellExecute=true, Verb="runas"` для zapret и firewall.
- P/Invoke: `InternetSetOption`, `GetConsoleWindow`/`ShowWindow` (скрыть консоль), при желании `SetForegroundWindow`.
- HTTP: `HttpClient` для подписок и GitHub API; локальный PAC — `TcpListener`.
- JSON: `System.Text.Json`, запись UTF-8 **без BOM**, атомарная замена файла.
- Ping: `TcpClient.ConnectAsync` + `Stopwatch`.
- Firewall: `HNetCfg.FwPolicy2` COM или `netsh`/`New-NetFirewallRule` через PowerShell-хост; надёжнее — COM `INetFwPolicy2` (без внешних процессов).
- Все долгие операции — async, UI не блокировать.
- Конфиг/логи — в `%LOCALAPPDATA%\claude-split\` (или рядом с exe, как сейчас).

---

## 18. Приёмочные тесты

1. Чистая машина: первый запуск скачивает xray и zapret, окно открывается ≤ 5 с.
2. Добавление подписки: узлы появляются, сгруппированы, пинг виден полностью.
3. Добавление SOCKS5 с ошибкой в формате: понятное сообщение, ничего не добавляется.
4. Подключение: Claude выходит с IP сервера (`cdn-cgi/trace`), YouTube 200, Discord 200.
5. Смена сервера вручную — IP меняется; перезапуск приложения — сервер тот же.
6. Удаление ручного сервера — исчезает; попытка удалить подписочный — сообщение.
7. Kill-switch: включить → аудит «Защита работает»; после перезапуска Claude прямых соединений нет.
8. Обновление Claude (смена версии) → правила пересоздаются автоматически, аудит зелёный.
9. zapret: «Применить» → winws работает, YouTube 200; «Завершить» → winws 0; после перезагрузки — zapret поднимается сам после подтверждения UAC.
10. Codex: галочка → PAC содержит openai.com, env-переменные выставлены; выключение — убраны.
11. Выход из трея — не остаётся ни xray, ни winws, ни PAC, `AutoConfigURL` пуст.
