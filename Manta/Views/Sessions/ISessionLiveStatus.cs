namespace Manta.Views.Sessions;

/// <summary>Состояние живой сессии для подсветки вкладки.</summary>
public interface ISessionLiveStatus
{
    bool IsLive { get; }
    event Action<bool>? ConnectionStateChanged;
}
