namespace Manta.Views.Sessions;

/// <summary>Передать клавиатурный фокус в область сессии (терминал / RDP / VNC…).</summary>
public interface ISessionFocusTarget
{
    void FocusSession();
}
