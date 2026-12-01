# Идеи из [Yami Terminal](https://github.com/digkill/YamiTerminal)

Обзор: нативный терминал **macOS** (Swift / AppKit / SwiftTerm), MIT.  
Стек другой, чем у Manta (WPF + SSH.NET + WebView2/xterm + MSTSC). Брать **UX и модель данных**, не код.

## Что стоит перенять в Manta

| Идея | Зачем нам | Этап |
|------|-----------|------|
| Вкладка SSH = терминал + проводник, тумблер панели, запоминать ширину | Уже в ТЗ (MobaXterm-like) | 2–3 |
| Профили: имя, категория/папка, host, port, ключ; быстрый `user@host` | UX списка хостов | 1 |
| Jump host / цепочка ProxyJump (профиль → профиль) | Частый прод-сценарий | 1.1 / после MVP |
| Секреты вне JSON: пароль и passphrase **раздельно** (у них Keychain → у нас DPAPI) | Уже в ТЗ | 1 |
| Кнопка «Reconnect» = shell + SFTP заново | Меньше ручных переподключений | 3–5 |
| Прогресс передачи внизу вкладки (имя, пути, байты, %) | Понятный UX upload/download | 3 |
| Upload через `.part` → rename (атомарность); политика конфликта имён | Меньше битых файлов | 3 |
| После обрыва вывод терминала **остаётся** во вкладке | Можно скопировать лог ошибки | 2 |
| Status bar: cols×rows (и cwd, если узнаём) | Отладка PTY/resize | 2 |
| Темы терминала (Catppuccin и т.п.) + шрифт | Полировка | 5 |
| Иконки типов файлов (Seti / аналог) | Проводник читабельнее | 5 |
| Импорт алиасов из `~/.ssh/config` | Быстрый старт для админов | 1.1 |
| Меню профилей по категориям | Масштаб списка | 1 |

## Что не копировать как есть

| У них | Почему не для Manta |
|-------|---------------------|
| Локальный PTY / login shell | Не цель MVP (мы RDP/SSH менеджер) |
| OpenSSH `ControlMaster` + внешний `/usr/bin/ssh` | Windows; у нас in-process SSH.NET |
| Свой бинарный SFTP поверх `-s sftp` | Уже есть `SftpClient` |
| SwiftTerm / Kitty graphics | xterm.js в WebView2 |
| AppKit / Keychain | WPF + DPAPI |

## Архитектурный нюанс

Yami держит **один** SSH master и открывает SFTP как subsystem-канал на том же multiplex.

У нас сейчас в `ServerSession` — **два** TCP (`SshClient` + `SftpClient`). Для MVP ок; позже имеет смысл снизить число сессий (лимиты `MaxSessions` на сервере), если SSH.NET позволит канал SFTP на том же соединении.

## Файлы у них (ориентиры по смыслу)

- `SSHProfile.swift` / `SSHProfiles` — модель профиля, категории, jump, Keychain  
- `SSHSession.swift` — сессия, reconnect route, askpass  
- `SFTPClient.swift` / `SFTPService` — list/up/down/rename/delete + progress  
- `FolderExplorer.swift` / `ExplorerFileActions.swift` — UX проводника  
- `UserSettings.swift` — `settings.json` (ширина explorer, тема)  

Лицензия MIT — идеи и подходы свободны; **не** копировать крупные куски исходников без сохранения notices, если вдруг понадобится прямой порт (мы не планируем).
