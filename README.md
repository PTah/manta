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

## Возможности MVP (v0.6)

1. Профили SSH/RDP, CRUD, пароли в DPAPI (`%LocalAppData%\Manta`)
2. SSH-вкладка: xterm.js + resize
3. SFTP: список, upload/download, скрытие панели
4. RDP-вкладка: ActiveX, reconnect
5. known_hosts (SHA256), закрытие вкладок, reconnect

## Репозиторий

Эталон: https://git.kalinamall.ru/PapaTramp/manta
