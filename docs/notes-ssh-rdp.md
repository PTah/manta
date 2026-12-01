# Заметки по реализации SSH/SFTP и RDP

Краткие правила из принятого стека (см. также [TZ.md](TZ.md)).

## SSH + SFTP

- Один `ServerSession` держит **два** клиента: `SshClient` (shell) и `SftpClient`.
- Для каждого клиента — **свой** `ConnectionInfo` (не шарить один объект).
- Терминал: `CreateShellStream("xterm-256color", ...)`.
- В UI отдавать **сырые байты** (`TerminalDataReceived`), не `Encoding.UTF8.GetString` в TextBox (ANSI/UTF-8 boundary).
- Обновление UI из фона — только через `Dispatcher`.
- Ключ: `PrivateKeyAuthenticationMethod` + `PrivateKeyFile`.

Код: `Manta/Infrastructure/Ssh/ServerSession.cs`.

## RDP

- `UseWindowsForms=true`.
- Контрол: `AxHost` с CLSID MsRdpClient9 (`RdpControl`), свойства через **late binding** (`dynamic`) —
  так `dotnet build` не требует `ResolveComReference` / tlbimp (MSB4803 на Core MSBuild).
- В WPF: `WindowsFormsHost.Child = rdpControl`.
- `Connect()` — только после отрисовки (Loaded / активная вкладка), иначе E_UNEXPECTED.
- DPI: логические размеры WPF × `DpiScale` перед `UpdateSessionDisplaySettings`.
- События MVP: опрос `Connected` (полные `IMsTscAxEvents` — позже через interop/dscom).
- Airspace: меню поверх ActiveX перекрываются — учитывать в UX вкладок.

Код: `Manta/Infrastructure/Rdp/RdpControl.cs`.
