using LiveryCatalog.Core.Contract;

namespace LiveryCatalog.Core.Services;

public sealed class StoredFavorites { public List<AddonCard> Items { get; set; } = new(); }

/// <summary>Избранное хранится локально вместе с карточками, чтобы показывать его без сети.</summary>
public sealed class FavoritesService
{
    private readonly JsonStore<StoredFavorites> _store;
    private readonly object _gate = new();
    private StoredFavorites _f;

    public FavoritesService(JsonStore<StoredFavorites> store) { _store = store; _f = store.Load(); }

    public AddonCard[] List() { lock (_gate) return _f.Items.ToArray(); } // новые сверху

    public bool Contains(string id) { lock (_gate) return _f.Items.Any(c => c.Id == id); }

    public void Toggle(string id, bool favorite, AddonCard card)
    {
        lock (_gate)
        {
            _f.Items.RemoveAll(c => c.Id == id);
            if (favorite) _f.Items.Insert(0, card with { Id = id });
            _store.Save(_f);
        }
    }
}
