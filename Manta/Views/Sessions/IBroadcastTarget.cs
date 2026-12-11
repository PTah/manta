namespace Manta.Views.Sessions;

public interface IBroadcastTarget
{
    bool CanBroadcast { get; }
    void BroadcastLine(string line);
}
