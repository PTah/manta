# Техническое задание: Manta

Менеджер терминальных сессий RDP / SSH / SFTP для Windows.

Версия документа: 0.4.2  
Дата: 2026-12-11  
Платформа: Windows 10/11, .NET 8, C#, WPF  
Статус: MVP; P0–P3 (v0.4.2); один TCP SFTP — ждёт API SSH.NET

---

## 1. Цель продукта

Десктопное приложение **Manta** для одновременной работы с удалёнными хостами:

- **RDP** — через встроенный Microsoft RDP Client Control (MSTSC / `mstscax.dll`);
- **SSH** — интерактивная консоль с полноценным эмулятором терминала;
- **SFTP** — dual-pane FM (локальный диск | SFTP) + терминал справа;
- **FTP / SMB / S3** — dual-pane FM-вкладка (локально | удалённо);
- **Telnet / Serial** — консоль коммутаторов (TCP:23 / COM-UART);
- **VNC** — нативный RFB-клиент во вкладке.

Целевая ОС — **только Windows**. Кроссплатформенность (Avalonia и т.п.) **не требуется**.

Ориентиры UX (идеи, не код): MobaXterm, Yami Terminal, QUASAR Terminal — см. `docs/notes-yami-terminal.md`, `docs/notes-quasar.md`.

---

## 2. Границы и решения по архитектуре

### 2.1. Принято

| Область | Решение |
|--------|---------|
| UI | **WPF** (.NET 8) |
| Дизайн | Кастомные темы (`ThemeService`); тёмная/светлая/системная |
| SSH / SFTP | **SSH.NET** (актуальный пакет, современные алгоритмы) |
| Терминал | **WebView2 + xterm.js** (байты `ShellStream` ↔ xterm) |
| RDP | COM **MSTSCLib** (`mstscax.dll`) внутри **WindowsFormsHost** |
| Секреты | **DPAPI** (`ProtectedData`, Scope = CurrentUser) + vault |
| Язык кода | C# |

### 2.2. Отклонено для основной линии

| Подход | Почему |
|--------|--------|
| Avalonia + RDP | Нестабильная интеграция с системным RDP ActiveX |
| Встраивание **PuTTY.exe** через `SetParent` | Чужой `.exe`, хрупкий WinAPI-мост |
| Хранение паролей в открытом JSON/XML | Неприемлемо по безопасности |
| Отдельный сторонний терминал как процесс | Теряется единый UX вкладок |
| Переписывание на Rust/egui «как Quasar» | Стек Manta — WPF; берём UX-идеи, не runtime |

---

## 3. Пользовательские сценарии

### 3.1. MVP (реализовано)

1. Профиль подключения (RDP или SSH): хост, порт, логин, пароль/ключ / vault.
2. Несколько вкладок сессий одновременно.
3. **SSH**: терминал (`vim`, `htop`, `mc`, 256 цветов, resize).
4. **SFTP** в той же сессии: список, upload/download, DnD файлов.
5. **RDP** во вкладке; disconnect/reconnect.
6. Пароли только DPAPI; known_hosts с предупреждением при смене ключа.
7. Группы профилей, темы, импорт `~/.ssh/config` и MobaXterm, самообновление.

### 3.2. Post-MVP P0 (v0.11)

8. SSH keepalive и опциональный авто-reconnect после обрыва.
9. SFTP: mkdir, rename, delete; прогресс передачи; upload через `.part` → rename.
10. Синхронизация cwd: проводник ↔ терминал (OSC 7 + `cd` при навигации в SFTP).

### 3.3. P1 (v0.12)

11. Jump-хост (профиль SSH) и SOCKS5/HTTP proxy.
12. Вставка пароля из vault в терминал; поиск профилей; журнал ошибок подключений.

### 3.4. P2 (v0.13)

13. Broadcast на все SSH; макросы (запись/replay); local port-forward; локальная оболочка; импорт `.rdp`.

### 3.5. AI (v0.14)

14. **AI-панель** во вкладке SSH (§16): opt-in, confirm, redaction, OpenAI-compatible.

### 3.6. P3 (v0.4.1–0.4.2)

15. **Telnet** и **Serial** (COM) для настройки оборудования по консоли.
16. **VNC** во вкладке (VncLib).
17. **Dual-pane FM**: локальный диск | SFTP (в SSH), плюс профили **FTP / SMB / S3** (отдельная FM-вкладка).
18. **AI без confirm**: глобальный флаг `AutoExecuteCommands` (default off; consent на вкладке обязателен).

### 3.7. Отложено

19. Один TCP: SFTP на том же `SshClient` — в SSH.NET 2026 `ISession`/`CreateSftpSession` не public; остаются два клиента.

---

## 4. Функциональные требования

### 4.1. Общие

- FR-01. Вкладки сессий (закрытие, переименование, индикатор: connecting / online / error / closed).
- FR-02. Список профилей с группами.
- FR-03. Журнал ошибок подключения (без паролей) — v0.12.
- FR-04. Локализация UI: русский (по умолчанию); английский — позже.

### 4.2. SSH

- FR-SSH-01. Пароль и private key (OpenSSH / SSH.NET).
- FR-SSH-02. `CreateShellStream("xterm-256color", …)`.
- FR-SSH-03. Байты ↔ xterm.js; resize PTY.
- FR-SSH-04. **Keep-alive** (по умолчанию 20 с, настраиваемо) и **Reconnect** (кнопка + опция авто).
- FR-SSH-05. Буфер обмена Windows.
- FR-SSH-06. (P0) Сообщать UI о смене cwd через OSC 7 (`file://…`).

### 4.3. SFTP

- FR-SFTP-01. Параллельный `SftpClient` с теми же credentials (один TCP — когда SSH.NET позволит).
- FR-SSH-07. (P1) SOCKS5/HTTP proxy; Jump через другой SSH-профиль (`ForwardedPortLocal`).
- FR-SSH-08. (P1) Вставка пароля vault/профиля в терминал.
- FR-01b. (P1) Поиск по списку профилей.
- FR-SFTP-02. `ListDirectory`, навигация, refresh.
- FR-SFTP-03. `Download` / `Upload` с прогрессом в статусной строке.
- FR-SFTP-04. **mkdir, rename, delete** (файл и пустой/непустой каталог по возможности).
- FR-SFTP-05. DnD с локального Explorer (файлы; папки — позже).
- FR-SFTP-06. (P0) Upload: писать `name.part`, затем rename в `name`.
- FR-SFTP-07. (P0) Опция sync: смена каталога в проводнике → `cd` в shell; OSC 7 → обновление проводника.

### 4.4. RDP

- FR-RDP-01. Хост, порт, пользователь, пароль, домен; clipboard / drives.
- FR-RDP-02. ActiveX через `WindowsFormsHost`.
- FR-RDP-03. Disconnect / reconnect без уничтожения вкладки.
- FR-RDP-04. Airspace: модалки вне ActiveX или временное скрытие host.

### 4.5. Безопасность

- FR-SEC-01. Пароли и passphrase — только DPAPI.
- FR-SEC-02. В логах нет plaintext-секретов.
- FR-SEC-03. Данные в `%LocalAppData%\Manta\` или `{app}\data` (portable).
- FR-SEC-04. known_hosts + предупреждение при смене ключа.
- FR-SEC-05. (AI) Секреты не уходят в промпт; см. §16.

---

## 5. Нефункциональные требования

- NFR-01. Старт UI &lt; 3 с (холодный старт без сессий).
- NFR-02. Терминал без заметных лагов; псевдографика корректна.
- NFR-03. Сборка: один `.sln`; RID `win-x64`.
- NFR-04. async/await, `CancellationToken`, UI-поток не блокировать.
- NFR-05. Слои UI / Services / Infrastructure.

---

## 6. Стек

| Компонент | Пакет / компонент |
|-----------|-------------------|
| UI | WPF |
| Мост WinForms | `UseWindowsForms=true` |
| RDP | `mstscax.dll` |
| SSH/SFTP | SSH.NET |
| Терминал | WebView2 + xterm.js |
| Секреты | ProtectedData |
| Runtime | .NET 8 LTS |

---

## 7. Архитектура

### 7.1. Слои

```
Manta (WPF)
  ├─ Views / Sessions / Terminal
  ├─ Services (profiles, vault, update, theme, settings)
  └─ Infrastructure
       ├─ Ssh/ServerSession
       ├─ Rdp/RdpControl
       └─ (позже) Ai/ — клиент OpenAI-compatible
```

### 7.2. ServerSession

1. `SshClient` → `ShellStream` + keepalive на `ConnectionInfo`.
2. `SftpClient` — list / up / down / mkdir / rename / delete.
3. События: `TerminalDataReceived`, `TerminalError`, `SessionEnded`, (P0) прогресс передачи.

### 7.3. Cwd sync (P0)

```
Shell (PROMPT/OSC 7) → xterm.js OscHandler(7) → WebMessage {type:cwd}
        → SshSessionView обновляет _remotePath + RefreshFiles

SFTP navigate → опционально SendToTerminal("cd '…'\n")
```

После connect можно один раз подсказать bash/zsh выставлять OSC 7 (необязательно; многие shell-integration уже шлют).

---

## 8. UI

- Слева: дерево профилей/групп.
- Справа: вкладки.
- SSH: SFTP | сплиттер | xterm; тулбар пути + операции файлов.
- RDP: ActiveX на вкладку.
- Настройки: тема, импорты, vault, обновления, **SSH keepalive / auto-reconnect / sync cwd**.

---

## 9. Хранение данных

```
{data}/
  profiles.json
  vault/ + secrets (DPAPI)
  known_hosts
  settings.json
  themes/
  logs/
  update-config.json
```

Portable: `{app}\data`. Install: `%LocalAppData%\Manta`.

---

## 10. Подводные камни

1. Airspace / HWND (RDP).
2. Фокус: RDP vs WebView2.
3. Сырые байты терминала — не перекодировать.
4. Resize PTY.
5. Два TCP (SSH+SFTP) → лимиты MaxSessions; цель P1 — один TCP.
6. COM RDP зависит от версии Windows.
7. WebView2 Runtime.
8. OSC 7 может отсутствовать без shell-integration — sync cwd тогда только SFTP→shell.

---

## 11. Этапы

| Этап | Содержание | Статус |
|------|------------|--------|
| 0–5 | MVP: UI, DPAPI, SSH/xterm, SFTP list/up/down, RDP, reconnect, installer | ✓ |
| **P0** | Keepalive, SFTP mkdir/rename/delete + progress + .part, cwd sync | v0.11 |
| **P1** | Jump/proxy, vault→terminal, поиск, error log | v0.12 |
| **P2** | Broadcast, макросы, tunnels, local shell, .rdp import | v0.13 |
| **AI** | Opt-in панель у SSH (§16) | v0.14 |
| **P3** | Telnet/Serial, VNC, dual-pane, AI auto-run | v0.4.1 |
| **P3 FM** | FTP / SMB / S3 dual-pane | v0.4.2 |
| Один TCP SFTP | Ждёт public API SSH.NET | отложено |

---

## 12. Критерии приёмки MVP

- [x] SSH + xterm-256color + resize
- [x] SFTP list + upload + download
- [x] RDP ActiveX
- [x] Несколько вкладок
- [x] Пароли через DPAPI
- [x] Без PuTTY.exe в основном сценарии

### P0 (v0.11)

- [x] Keepalive по умолчанию 20 с
- [x] mkdir / rename / delete в SFTP UI
- [x] Прогресс upload/download в статусбаре
- [x] Upload через `.part` → rename
- [x] Sync cwd (настройка включена по умолчанию)

---

## 13. Вне объёма (пока)

- 3D topology / встроенные серверы
- Linux/macOS клиент
- Облачная синхронизация профилей
- EN-локализация UI

---

## 14. Репозиторий и поставка

- Эталон: `https://git.kalinamall.ru/PapaTramp/manta`
- Зеркала: home, github (sanitize)
- UI/docs: русский
- Версии: см. `docs/versioning.md` — с 0.4.0 схема `0.N.0` / `0.N.1…0.N.9` → `0.(N+1).1`
- Релиз: portable zip + install zip + setup.exe + `.sha256`

---

## 15. Источники идей

| Источник | Что берём |
|----------|-----------|
| Yami | SFTP+терминал, reconnect, прогресс, OSC/cwd, темы |
| Quasar | Keepalive, cwd follow, vault passwords insert, AI opt-in model, tunnels (позже) |

Код чужих репозиториев не копируем крупными кусками; лицензии учитывать при прямом порте.

---

## 16. AI-панель (SSH) — ТЗ

**Цель:** помощник во вкладке SSH для разбора вывода и предложения команд. Не автопилот.

### 16.1. Принципы безопасности

| Правило | Деталь |
|---------|--------|
| Default OFF | Панель скрыта; сеть не дергается |
| Per-tab consent | Включение только для текущей SSH-вкладки; сброс при close/reconnect |
| Confirm | По умолчанию каждая команда — Run / Skip |
| Auto-run | Опция `AutoExecuteCommands` (Настройки → ИИ): сразу в терминал; consent на вкладке всё равно нужен |
| Redaction | Пароли, ключи, токены маскируются до отправки в модель |
| Local first | Ollama / LM Studio / любой OpenAI-compatible; облако — опция |
| Stop | Отмена стрима ответа и «длинной» команды |

### 16.2. UX

- Кнопка «ИИ» на тулбаре SSH-вкладки → боковая/нижняя панель чата.
- Контекст: последние N строк буфера терминала (настраиваемо, потолок по символам).
- Ответ модели: текст + блоки «команда» с кнопками.
- Run → запись в `ShellStream` (как ввод пользователя) только после confirm.

### 16.3. Конфиг (`settings` / отдельный `ai-config.json`)

- `EnabledGlobally` (default false)
- `Endpoint`, `ApiKey` (DPAPI), `Model`
- `MaxContextChars`, `Temperature`
- Без телеметрии Manta.

### 16.4. Вне объёма AI v1

- Установка агента на удалённый сервер
- Облачные «спец»-провайдеры сверх OpenAI-compatible HTTP
- Полностью автономный агент без per-tab consent

### 16.5. Этап внедрения

Реализовано в **v0.14.0**: кнопка «ИИ» на SSH-вкладке, глобальный флаг в Настройках, consent на вкладку, Run/Skip, Stop, redaction.  
**v0.4.1**: опциональный auto-run команд без Run/Skip.
