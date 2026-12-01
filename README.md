# Manta

Менеджер терминальных сессий **RDP / SSH / SFTP** для Windows (WPF, .NET 8).

## Стек

- UI: WPF
- SSH/SFTP: SSH.NET
- Терминал: WebView2 + xterm.js
- RDP: системный MSTSC ActiveX (`mstscax.dll`) через WindowsFormsHost
- Секреты: DPAPI (`ProtectedData`)

## Документы

- [ТЗ](docs/TZ.md)
- [Заметки SSH/RDP](docs/notes-ssh-rdp.md)
- [Идеи из Yami Terminal](docs/notes-yami-terminal.md)

## Требования

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- WebView2 Runtime

## Сборка и запуск

```powershell
cd D:\Soft\Git\manta
dotnet restore
dotnet build -c Debug
dotnet run --project Manta
```

## Возможности (v0.7)

1. Профили SSH/RDP, CRUD, пароли в DPAPI (`%LocalAppData%\Manta`)
2. SSH-вкладка: xterm.js + resize
3. SFTP: список, upload/download, скрытие панели
4. RDP-вкладка: ActiveX, reconnect
5. known_hosts, закрытие вкладок, reconnect
6. Логи: `%LocalAppData%\Manta\logs\`
7. Самообновление из релизов Gitea (как NotCursor: zip + `.sha256` хеш exe)

## Обновления

1. Скопируйте [docs/update-config.example.json](docs/update-config.example.json) → `%LocalAppData%\Manta\update-config.json` и укажите доступ к API.
2. В приложении: **Проверить обновления**.
3. Публикация релиза: `powershell -File scripts\Publish-MantaRelease.ps1`

## Репозиторий

Эталон: https://git.kalinamall.ru/PapaTramp/manta
