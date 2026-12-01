# Manta

Менеджер терминальных сессий **RDP / SSH / SFTP** для Windows (WPF, .NET 8).

## Стек

- UI: WPF
- SSH/SFTP: SSH.NET
- Терминал: WebView2 + xterm.js
- RDP: MSTSC ActiveX через WindowsFormsHost
- Секреты: DPAPI

## Документы

- [ТЗ](docs/TZ.md)
- [SSH/RDP](docs/notes-ssh-rdp.md)
- [Yami](docs/notes-yami-terminal.md)
- [update-config.example.json](docs/update-config.example.json)

## Сборка

```powershell
cd D:\Soft\Git\manta
dotnet build -c Release --no-restore
```

## Релиз (portable + install + setup)

```powershell
powershell -File scripts\Publish-MantaRelease.ps1
```

В Gitea появляются:

| Файл | Назначение |
|------|------------|
| `manta-X.Y.Z-windows-amd64-portable.zip` | Без установки; данные в `.\data` |
| `manta-X.Y.Z-windows-amd64-install.zip` | Пакет для самообновления установленной копии |
| `manta-X.Y.Z-windows-amd64-setup.exe` | Self-contained инсталлятор (один exe, LocalAppData\Programs\Manta + ярлык) |

Рядом с каждым — `.sha256` (для zip — хеш **Manta.exe** внутри; для setup — хеш самого setup.exe).

## Edition и обновления

Рядом с `Manta.exe` лежит флаг:

- `portable.flag` → portable (данные: `{app}\data`)
- `installed.flag` → install (данные: `%LocalAppData%\Manta`)

Кнопка **Проверить обновления** качает **только свою** edition.

Конфиг API: `%LocalAppData%\Manta\update-config.json` (для portable — `{app}\data\update-config.json`).

## Логи

`{data}\logs\manta-DDMMYYYY.log` (даты в логах: `DD/MM/YYYY HH:mm:ss.fff`)

## Репозиторий

https://git.kalinamall.ru/PapaTramp/manta
