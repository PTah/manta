# Manta

Менеджер терминальных сессий **RDP / SSH / SFTP** для Windows (WPF, .NET 8).

## Стек

- UI: WPF + WPF-UI
- SSH/SFTP: SSH.NET
- Терминал: WebView2 + xterm.js
- RDP: системный MSTSC ActiveX (`mstscax.dll`) через WindowsFormsHost
- Секреты: DPAPI (`ProtectedData`)

Подробное ТЗ: [docs/TZ.md](docs/TZ.md).

## Требования

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- WebView2 Runtime (обычно уже есть в Windows 11)

## Сборка и запуск

```powershell
cd D:\Soft\Git\manta
dotnet restore
dotnet build -c Debug
dotnet run --project Manta
```

## Репозиторий

Эталон: https://git.kalinamall.ru/PapaTramp/manta

## Статус

Этап 0–1 (каркас): ТЗ + `ServerSession` (SSH/SFTP) + `RdpControl` (MSTSC AxHost).  
Дальше: профили/DPAPI, WebView2+xterm, вкладки сессий.

Заметки по интеграции: [docs/notes-ssh-rdp.md](docs/notes-ssh-rdp.md).
