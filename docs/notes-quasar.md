# Идеи из [QUASAR Terminal](https://github.com/qzartec/quasar)

Обзор: native Rust (`egui`), SSH/SFTP/RDP/VNC + FM + сеть + opt-in AI. Apache-2.0.  
Стек другой, чем у Manta (WPF + SSH.NET + WebView2/xterm + MSTSC). Брать **UX и политику**, не код.

## Берём в Manta

| Идея | Приоритет |
|------|-----------|
| SSH keepalive ~20 с + авто-reconnect | P0 |
| SFTP mkdir/rename/delete, прогресс, `.part`→rename | P0 |
| Explorer следует за cwd терминала (OSC 7) и наоборот | P0 |
| Jump/Proxy, SOCKS; один TCP shell+SFTP | P1 |
| Вставка пароля из vault; поиск; error log | P1 |
| Broadcast, макросы, port-forward, local shell | P2 |
| Opt-in AI с confirm и redaction | после P0 — см. `docs/TZ.md` §16 |
| VNC, `.rdp` import | P3 |

## Не копируем

Dual-pane FM (FTP/SMB/NFS/S3), 3D topology, встроенные серверы, Serial/WinRM, переписывание на Rust, весь AI-cloud зоопарк провайдеров.
