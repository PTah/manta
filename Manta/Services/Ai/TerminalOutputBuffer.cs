using System.Text;

namespace Manta.Services.Ai;

/// <summary>Кольцевой буфер вывода терминала для контекста ИИ.</summary>
public sealed class TerminalOutputBuffer
{
    private readonly StringBuilder _sb = new();
    private readonly object _gate = new();
    private int _maxChars = 8000;

    public void SetMaxChars(int max) => _maxChars = Math.Clamp(max, 1000, 100_000);

    public void AppendUtf8(byte[] data)
    {
        if (data.Length == 0)
            return;
        var text = Encoding.UTF8.GetString(data);
        lock (_gate)
        {
            _sb.Append(text);
            if (_sb.Length > _maxChars)
                _sb.Remove(0, _sb.Length - _maxChars);
        }
    }

    public string Snapshot()
    {
        lock (_gate)
            return _sb.ToString();
    }

    public void Clear()
    {
        lock (_gate)
            _sb.Clear();
    }
}
