# Техническое задание: Manta

Менеджер терминальных сессий RDP / SSH / SFTP для Windows.

Версия документа: 0.2.0  
Дата: 2026-12-01  
Платформа: Windows 10/11, .NET 8/9, C#, WPF  
Статус MVP: этапы 0–5 реализованы в коде (v0.6.0)

---

## 1. Цель продукта

Десктопное приложение **Manta** для одновременной работы с удалёнными хостами:

- **RDP** — через встроенный Microsoft RDP Client Control (MSTSC / `mstscax.dll`);
- **SSH** — интерактивная консоль с полноценным эмулятором терминала;
- **SFTP** — файловый менеджер в той же сессии, что и SSH (раскладка как в MobaXterm: слева файлы, справа терминал).

Целевая ОС — **только Windows**. Кроссплатформенность (Avalonia и т.п.) **не требуется**.

---

## 2. Границы и решения по архитектуре

### 2.1. Принято

| Область | Решение |
|--------|---------|
| UI | **WPF** (.NET 8/9) |
| Дизайн | **WPF-UI** (lepoco) или MahApps.Metro — тёмная тема, вкладки сессий |
| SSH / SFTP | **SSH.NET** (актуальный пакет 2024+, современные алгоритмы) |
| Терминал | **WebView2 + xterm.js** (байты `ShellStream` ↔ xterm) |
| RDP | COM **MSTSCLib** (`mstscax.dll`) внутри **WindowsFormsHost** |
| Секреты | **DPAPI** (`ProtectedData`, Scope = CurrentUser) |
| Язык кода | C# |

### 2.2. Отклонено для основной линии

| Подход | Почему |
|--------|--------|
| Avalonia + RDP | Нестабильная интеграция с системным RDP ActiveX |
| Встраивание **PuTTY.exe** через `SetParent` | Чужой `.exe`, хрупкий WinAPI-мост, дублирование SSH-стека |
| Хранение паролей в открытом JSON/XML | Неприемлемо по безопасности |
| Отдельный сторонний терминал как процесс | Теряется единый UX вкладок и фокуса |

> Историческая идея «PuTTY + SetParent» **не входит в MVP и не является целевой архитектурой**. При необходимости может рассматриваться только как экспериментальный плагин вне основной ветки.

---

## 3. Пользовательские сценарии (MVP)

1. Создать профиль подключения (RDP или SSH) с хостом, портом, логином, паролем/ключом.
2. Открыть сессию во вкладке; несколько вкладок одновременно.
3. **SSH**: полноценный терминал (`vim`, `htop`, `mc`, 256 цветов, resize).
4. **SFTP** в той же SSH-сессии: дерево/таблица файлов, upload/download, навигация.
5. **RDP**: полноэкранный/оконный remote desktop во вкладке, disconnect/reconnect.
6. Сохранить профили локально; пароли только в зашифрованном виде (DPAPI).
7. Быстрый поиск по списку хостов / избранное.

---

## 4. Функциональные требования

### 4.1. Общие

- FR-01. Вкладки сессий (закрытие, переименование, индикатор состояния: connecting / online / error / closed).
- FR-02. Единый список профилей (группы/папки опционально в v1.1).
- FR-03. Журнал последних ошибок подключения (без паролей).
- FR-04. Локализация UI: русский (по умолчанию); английский — позже.

### 4.2. SSH

- FR-SSH-01. Подключение по паролю и по private key (OpenSSH PEM/ppk через конвертацию или нативный формат SSH.NET).
- FR-SSH-02. `CreateShellStream("xterm-256color", cols, rows, width, height, bufferSize)`.
- FR-SSH-03. Двунаправленный обмен байтами с xterm.js; обработка resize (PTY cols/rows).
- FR-SSH-04. Keep-alive / reconnect (настраиваемо).
- FR-SSH-05. Копирование/вставка через буфер обмена Windows.

### 4.3. SFTP

- FR-SFTP-01. Параллельный `SftpClient` с теми же credentials, что у `SshClient`.
- FR-SFTP-02. `ListDirectory`, переход по каталогам, refresh.
- FR-SFTP-03. Асинхронные `DownloadFile` / `UploadFile` с прогрессом.
- FR-SFTP-04. Создание каталога, удаление, переименование (минимум для MVP).
- FR-SFTP-05. Drag-and-drop с локального Explorer — желательно в v1.1.

### 4.4. RDP

- FR-RDP-01. Хост, порт, пользователь, пароль, домен; опции: полноэкран / размер / clipboard / redirect drives (по возможности MSTSC).
- FR-RDP-02. Встраивание ActiveX через `WindowsFormsHost`.
- FR-RDP-03. Disconnect / reconnect без уничтожения вкладки профиля.
- FR-RDP-04. Учёт **airspace issue**: меню/диалоги не должны «прятаться» под RDP; модалки — вне области ActiveX или с временным скрытием host.

### 4.5. Безопасность

- FR-SEC-01. Пароли и passphrase ключей — только DPAPI (`ProtectedData`).
- FR-SEC-02. В логах и crash-dump нет plaintext-секретов.
- FR-SEC-03. Файлы профилей в `%LocalAppData%\Manta\` (или аналог), не в git.
- FR-SEC-04. SSH host key verification: known_hosts + предупреждение при смене ключа.

---

## 5. Нефункциональные требования

- NFR-01. Старт UI &lt; 3 с на типичном ПК (холодный старт без сессий).
- NFR-02. Терминал: без заметных лагов при обычном выводе; псевдографика корректна.
- NFR-03. Сборка: один `.sln`, CI позже; целевой RID `win-x64`.
- NFR-04. Код: async/await, отмена через `CancellationToken`, без блокировки UI-потока.
- NFR-05. Архитектура: слои UI / Application / Infrastructure; без бизнес-логики в code-behind сверх минимума.

---

## 6. Стек технологий (NuGet / системные)

| Компонент | Пакет / компонент |
|-----------|-------------------|
| UI | WPF, WPF-UI |
| Мост WinForms | `UseWindowsForms=true`, `WindowsFormsIntegration` |
| RDP | MSTSCLib / `mstscax.dll` (системный) |
| SSH/SFTP | SSH.NET 2024+ |
| Терминал | Microsoft.Web.WebView2 + локальный xterm.js |
| Секреты | System.Security.Cryptography.ProtectedData |
| Runtime | .NET 8 (LTS) или .NET 9 |

---

## 7. Архитектура

### 7.1. Слои

```
Manta.App (WPF)
  ├─ Views / ViewModels (вкладки, профили, SFTP pane)
  ├─ Services (SessionManager, CredentialStore, Theme)
  └─ Infrastructure
       ├─ Ssh/ (SshClient, ShellStream bridge, SftpClient)
       ├─ Rdp/ (MsRdpClient host wrapper)
       └─ Terminal/ (WebView2 + xterm.js host page)
```

### 7.2. ServerSession (SSH + SFTP)

Класс `ServerSession` владеет двумя клиентами:

1. **Терминал** — `SshClient` → `ShellStream`  
   - фон: чтение байтов → UI/xterm;  
   - ввод: xterm → `shellStream.Write(...)`.
2. **Файлы** — `SftpClient` с теми же учётными данными  
   - `ListDirectory(currentPath)` → DataGrid/TreeView;  
   - download/upload асинхронно.

Жизненный цикл: `ConnectAsync` → оба клиента; при обрыве SSH — политика reconnect для SFTP согласована с терминалом; `Dispose` закрывает оба.

### 7.3. RdpSession

Обёртка над ActiveX RDP в `WindowsFormsHost`. Не смешивается с `ServerSession`. Общий UI — только через вкладки `ISessionTab`.

### 7.4. Схема потоков данных (SSH)

```
Клавиатура/мышь (xterm.js)
        │
        ▼
   WebView2 (JS ↔ C#)
        │
        ▼
   ShellStream.Write / Read
        │
        ▼
   SshClient  ──────────────►  удалённый shell
   SftpClient ──────────────►  удалённая ФС
```

---

## 8. UI (кратко)

- Слева: список профилей / дерево.
- Справа: вкладки сессий.
- SSH-вкладка: слева SFTP-панель, справа терминал (разделитель).
- RDP-вкладка: область ActiveX на всю клиентскую зону вкладки.
- Тёмная тема по умолчанию.

Учитывать airspace: выпадающие меню глобального chrome — вне RDP-host; для RDP-вкладки — упрощённый chrome или отложенный показ popup.

---

## 9. Хранение данных

```
%LocalAppData%\Manta\
  profiles.json          # без plaintext-паролей
  secrets.bin / per-id   # DPAPI blobs
  known_hosts
  logs\
```

Формат профиля (логический): id, name, type (ssh|rdp), host, port, username, auth (password|key), keyPath, options.

---

## 10. Подводные камни (обязательно учесть)

1. **Airspace / HWND**: WinFormsHost поверх WPF — меню «под» RDP не видны.
2. **Фокус клавиатуры** в RDP и WebView2 — явная передача фокуса при смене вкладки.
3. **Кодировки**: в терминал идут сырые байты; локаль сервера не перекодировать «на глаз».
4. **Resize PTY**: при изменении размера WebView2 слать новые cols/rows в SSH.NET.
5. **Два TCP на один хост**: SSH + SFTP; лимиты MaxSessions на сервере.
6. **COM RDP**: версия контрола зависит от Windows (10/11); тестировать на обеих.
7. **WebView2 Runtime**: зависимость от установленного Evergreen WebView2.

---

## 11. Этапы реализации

| Этап | Содержание | Критерий готовности |
|------|------------|---------------------|
| **0** | Каркас WPF + WPF-UI, вкладки-заглушки, ТЗ в репо | Решение собирается |
| **1** | CredentialStore (DPAPI) + CRUD профилей | Пароли не в plaintext |
| **2** | SSH.NET + WebView2/xterm — интерактивный shell | vim/htop работают |
| **3** | SftpClient + панель файлов в ServerSession | list/up/down |
| **4** | RDP ActiveX в WindowsFormsHost | вход на Windows-хост |
| **5** | Полировка UX, reconnect, known_hosts, установщик | MVP usable |

---

## 12. Критерии приёмки MVP

- [ ] SSH-сессия с xterm-256color и resize
- [ ] SFTP list + upload + download в той же сессии
- [ ] RDP-сессия через системный MSTSC ActiveX
- [ ] Несколько вкладок разных типов
- [ ] Пароли только через DPAPI
- [ ] Нет зависимости от PuTTY.exe в основном сценарии
- [ ] Сборка Release win-x64 без ручных COM-регистраций (кроме системного RDP)

---

## 13. Вне объёма MVP

- Telnet, Serial, VNC
- Встраивание сторонних `.exe` (PuTTY, WinSCP UI)
- Синхронизация профилей в облако
- Linux/macOS клиент
- Jump-host / ProxyJump UI (можно заложить в модель позже)
- Запись сессий / playback

---

## 14. Репозиторий и поставка

- Эталонный remote: `https://git.kalinamall.ru/PapaTramp/manta`
- Язык docs и UI-строк: русский
- Версионирование: SemVer; patch +0.0.1 при осмысленных изменениях

---

## 15. Старт практической реализации

Рекомендуемый порядок после утверждения ТЗ:

1. Каркас UI (вкладки + тема).
2. SSH.NET + SFTP (`ServerSession`) без красивого терминала (лог в TextBox) — проверка связности.
3. WebView2 + xterm.js bridge.
4. RDP WindowsFormsHost.
5. DPAPI store и профили.

Альтернативно можно начать с RDP-host или с xterm — но связка SSH+SFTP даёт быстрый вертикальный срез продукта.
