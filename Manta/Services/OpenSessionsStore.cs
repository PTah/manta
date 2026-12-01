using System.Text.Json;

namespace Manta.Services;

/// <summary>
/// Список открытых вкладок сессий. Пишется сразу при open/close (атомарно),
/// чтобы пережить аварийное закрытие.
/// </summary>
public sealed class OpenSessionsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _gate = new();
    private State _state = new();

    public sealed class State
    {
        public List<Guid> ProfileIds { get; set; } = [];
        public Guid? SelectedProfileId { get; set; }
    }

    public OpenSessionsStore()
    {
        AppPaths.EnsureCreated();
        Reload();
    }

    public IReadOnlyList<Guid> ProfileIds
    {
        get
        {
            lock (_gate)
                return _state.ProfileIds.ToList();
        }
    }

    public Guid? SelectedProfileId
    {
        get
        {
            lock (_gate)
                return _state.SelectedProfileId;
        }
    }

    public void Reload()
    {
        lock (_gate)
        {
            if (!File.Exists(AppPaths.OpenSessionsFile))
            {
                _state = new State();
                return;
            }

            try
            {
                var json = File.ReadAllText(AppPaths.OpenSessionsFile);
                _state = JsonSerializer.Deserialize<State>(json, JsonOptions) ?? new State();
                _state.ProfileIds ??= [];
            }
            catch (Exception ex)
            {
                AppLog.Warn("OpenSessionsStore reload failed: " + ex.Message);
                _state = new State();
            }
        }
    }

    public void SetOpen(IEnumerable<Guid> profileIds, Guid? selectedProfileId)
    {
        lock (_gate)
        {
            _state.ProfileIds = profileIds
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();
            _state.SelectedProfileId = selectedProfileId is Guid s && _state.ProfileIds.Contains(s)
                ? s
                : _state.ProfileIds.LastOrDefault();
            if (_state.SelectedProfileId == Guid.Empty)
                _state.SelectedProfileId = null;
            PersistUnlocked();
        }
    }

    public void Remove(Guid profileId)
    {
        lock (_gate)
        {
            if (!_state.ProfileIds.Remove(profileId))
                return;
            if (_state.SelectedProfileId == profileId)
                _state.SelectedProfileId = _state.ProfileIds.LastOrDefault();
            if (_state.SelectedProfileId == Guid.Empty)
                _state.SelectedProfileId = null;
            PersistUnlocked();
        }
    }

    private void PersistUnlocked()
    {
        AppPaths.EnsureCreated();
        var json = JsonSerializer.Serialize(_state, JsonOptions);
        var path = AppPaths.OpenSessionsFile;
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Copy(tmp, path, overwrite: true);
        File.Delete(tmp);
    }
}
