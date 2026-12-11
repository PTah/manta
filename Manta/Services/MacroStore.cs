using System.Text.Json;

namespace Manta.Services;

public sealed class MacroEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MacroStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly object _gate = new();
    private List<MacroEntry> _items = [];

    public IReadOnlyList<MacroEntry> All
    {
        get
        {
            lock (_gate)
                return _items.Select(Clone).ToList();
        }
    }

    public MacroStore() => Reload();

    public void Reload()
    {
        lock (_gate)
        {
            AppPaths.EnsureCreated();
            if (!File.Exists(AppPaths.MacrosFile))
            {
                _items = [];
                return;
            }

            try
            {
                var json = File.ReadAllText(AppPaths.MacrosFile);
                _items = JsonSerializer.Deserialize<List<MacroEntry>>(json) ?? [];
            }
            catch
            {
                _items = [];
            }
        }
    }

    public MacroEntry Upsert(MacroEntry draft)
    {
        lock (_gate)
        {
            var item = new MacroEntry
            {
                Id = draft.Id == Guid.Empty ? Guid.NewGuid() : draft.Id,
                Name = draft.Name.Trim(),
                Body = draft.Body,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            if (string.IsNullOrWhiteSpace(item.Name))
                item.Name = "Макрос";

            var idx = _items.FindIndex(x => x.Id == item.Id);
            if (idx < 0)
                _items.Add(item);
            else
                _items[idx] = item;

            PersistUnlocked();
            return Clone(item);
        }
    }

    public bool Delete(Guid id)
    {
        lock (_gate)
        {
            var n = _items.RemoveAll(x => x.Id == id);
            if (n > 0)
                PersistUnlocked();
            return n > 0;
        }
    }

    private void PersistUnlocked()
    {
        AppPaths.EnsureCreated();
        File.WriteAllText(AppPaths.MacrosFile, JsonSerializer.Serialize(_items, JsonOpts));
    }

    private static MacroEntry Clone(MacroEntry e) => new()
    {
        Id = e.Id,
        Name = e.Name,
        Body = e.Body,
        UpdatedAt = e.UpdatedAt
    };
}
