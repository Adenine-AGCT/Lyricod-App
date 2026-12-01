using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lyricod.Core;

/// <summary>Per-song choices the user made: hand-picked lyrics and a timing offset.</summary>
public sealed class TrackOverride
{
    [JsonPropertyName("pinned")] public LyricsRef? Pinned { get; set; }
    /// <summary>
    /// A pinned AMLL TTML DB file. Kept out of <see cref="Pinned"/>: 0.8.2 and earlier can't read that
    /// source there, and would drop every song's choices on their next save.
    /// </summary>
    [JsonPropertyName("pinnedAmll"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PinnedAmll { get; set; }
    /// <summary>Older macOS files stored only a NetEase id.</summary>
    [JsonPropertyName("neteaseID")] public long? NeteaseId { get; set; }
    [JsonPropertyName("offset")] public double? Offset { get; set; }

    [JsonIgnore]
    public LyricsRef? Lyrics
    {
        get => Pinned ?? (PinnedAmll is { } file ? new LyricsRef(LyricsSource.Amll, file) : NeteaseId is { } id ? LyricsRef.Netease(id) : null);
        set
        {
            bool amll = value?.Source == LyricsSource.Amll;
            Pinned = amll ? null : value;
            PinnedAmll = amll ? value!.Id : null;
            NeteaseId = null;
        }
    }

    [JsonIgnore] public bool IsEmpty => Lyrics == null && (Offset ?? 0) == 0;
}

/// <summary>
/// The user's per-song choices, kept outside the lyrics cache so clearing the cache keeps them.
/// Not thread-safe: use from the UI thread.
/// </summary>
public sealed class TrackOverrides
{
    readonly string _file;
    readonly Dictionary<string, TrackOverride> _map;

    public TrackOverrides(string file)
    {
        _file = file;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try { _map = JsonSerializer.Deserialize<Dictionary<string, TrackOverride>>(File.ReadAllText(file)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { _map = []; }
    }

    public TrackOverride this[Track track]
    {
        get => _map.TryGetValue(LyricsProvider.CacheKey(track), out var o) ? o : new TrackOverride();
        set
        {
            var key = LyricsProvider.CacheKey(track);
            if (value.IsEmpty) _map.Remove(key); else _map[key] = value;
            Save();
        }
    }

    /// <summary>Fill missing choices at the corrected key, then forget the old key.</summary>
    public void Move(Track from, Track to)
    {
        var oldKey = LyricsProvider.CacheKey(from);
        var newKey = LyricsProvider.CacheKey(to);
        if (oldKey == newKey || !_map.Remove(oldKey, out var old)) return;
        var choice = _map.GetValueOrDefault(newKey) ?? new TrackOverride();
        if (choice.Lyrics == null) choice.Lyrics = old.Lyrics;
        choice.Offset ??= old.Offset;
        if (!choice.IsEmpty) _map[newKey] = choice;
        Save();
    }

    void Save()
    {
        var tmp = _file + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(_map));
            File.Move(tmp, _file, overwrite: true);
        }
        // Saved from click and shortcut handlers: the choice still applies, and the next save writes it.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
