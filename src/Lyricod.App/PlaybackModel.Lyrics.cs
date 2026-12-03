using System.ComponentModel;
using Lyricod.Core;
using Lyricod.Platform;

namespace Lyricod;

public sealed partial class PlaybackModel
{
    /// <summary>Searches again for this song, skipping the saved lyrics.</summary>
    public void SearchAgain()
    {
        if (Track is not { } t || !AutomaticLookupAllowed) return;
        _provider.ClearCache(t);
        LoadLyrics(t, ignoreCache: true);
    }

    /// <summary>The playing song as Choose Lyrics looks for it: a video in a browser is read for its song, each way it reads.</summary>
    public List<Track> SearchedSongs => Track is { } track
        ? new LyricsSearch(IsMusicPlayer, isBrowser: PlayerApp.IsBrowser(NowPlaying?.AppId ?? "")).Songs(track) : [];

    /// <summary>Searches by hand without changing the lyrics in use.</summary>
    public async Task<List<LyricsCandidate>> LyricsCandidates(string query)
    {
        if (SearchedSongs is not { Count: > 0 } songs) return [];
        LyricsSource[] preferred = PlayerName?.Contains("QQ", StringComparison.OrdinalIgnoreCase) == true
            ? [LyricsSource.Qq, LyricsSource.Netease, LyricsSource.Lrclib, LyricsSource.Amll]
            : [LyricsSource.Netease, LyricsSource.Qq, LyricsSource.Lrclib, LyricsSource.Amll];
        try { return await _provider.Candidates(query, songs, preferred); }
        catch (Exception e) { LastError = "candidates: " + e.Message; return []; }
    }

    /// <summary>Previews the source's lyrics without changing playback or the cache.</summary>
    public async Task<Lyrics?> PreviewLyrics(LyricsRef reference)
    {
        try { return (await _provider.Fetch(reference))?.Parse(); }
        catch (Exception e) { LastError = "preview: " + e.Message; return null; }
    }

    public void PinLyrics(LyricsRef reference)
    {
        if (Track is not { } track) return;
        var choice = _overrides[track];
        choice.Lyrics = reference;
        _overrides[track] = choice;
        LoadLyrics(track, ignoreCache: true);
    }

    /// <summary>Searches afresh so the cached manual choice cannot win again.</summary>
    public void UnpinLyrics()
    {
        if (Track is not { } track) return;
        var choice = _overrides[track];
        choice.Lyrics = null;
        _overrides[track] = choice;
        _provider.ClearCache(track);
        LoadLyrics(track, ignoreCache: true);
    }

    public void ClearSavedLyrics() => _provider.ClearAll();

    /// <summary>A lookup for what's playing: the player's kind, and whether lyrics are looked up for it.</summary>
    LyricsSearch Search => new(IsMusicPlayer, _settings.LookUpOtherPlayers, MusicPlayers.OwnSource(NowPlaying?.AppId), PlayerApp.IsBrowser(NowPlaying?.AppId ?? ""));

    void LoadLyrics(Track track, bool ignoreCache)
    {
        _loading?.Cancel();
        var cts = _loading = new CancellationTokenSource();
        _allLyrics = null;
        Lyrics = null;
        CurrentIndex = null;
        BestMatchScore = null;
        var search = Search;
        var pinned = _overrides[track].Lyrics;
        IsSearching = search.AutomaticLookupAllowed || pinned != null;
        Changed?.Invoke(Change.Lyrics | Change.Line);
        _ = Task.Run(async () =>
        {
            Lyrics? found = null, early = null;
            void ShowEarly(Lyrics available)
            {
                early = available;
                try { _romanizer.Fill(available); }
                catch (Exception e) { LastError = "pronunciation: " + e.Message; }
                var score = search.BestScore;
                Post(() =>
                {
                    if (cts.IsCancellationRequested || Track?.TrackId != track.TrackId) return;
                    IsSearching = false;
                    BestMatchScore = score;
                    _allLyrics = available;
                    ApplyDisplayFilters();
                });
            }
            try
            {
                found = await _provider.GetLyrics(track, ignoreCache, pinned, cts.Token, ShowEarly, search, onFirstSynced: ShowEarly);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { LastError = "lyrics: " + e.Message; }
            // The first copy is already showing, and the check found nothing better (or failed).
            if (early != null && (found == null || ReferenceEquals(found, early)))
            {
                Post(() =>
                {
                    if (cts.IsCancellationRequested || Track?.TrackId != track.TrackId) return;
                    if (BestMatchScore == search.BestScore) return;
                    BestMatchScore = search.BestScore;
                    Changed?.Invoke(Change.Diagnostics);
                });
                return;
            }
            // Pronunciation is extra: if working it out fails, the lyrics still show.
            if (found != null)
            {
                try { _romanizer.Fill(found); } // the analysers take a few ms a line
                catch (Exception e) { LastError = "pronunciation: " + e.GetType().Name + ": " + e.Message; }
            }
            Post(() =>
            {
                if (cts.IsCancellationRequested || Track?.TrackId != track.TrackId) return;
                IsSearching = false;
                BestMatchScore = search.BestScore;
                _allLyrics = found;
                ApplyDisplayFilters();
            });
        });
    }

    void ApplyDisplayFilters()
    {
        if (_allLyrics is not { } all) { Lyrics = null; CurrentIndex = null; Changed?.Invoke(Change.Lyrics | Change.Line); return; }
        var languages = _settings.PronunciationLanguages.ToHashSet();
        var lines = all.Lines.Where(l => _settings.ShowCredits || !l.IsCredit)
            .Select((l, i) => l with
            {
                Id = i, // ids are row indices
                Pronunciation = l.Pronunciation is { Language: { } lang } p && languages.Contains(lang) ? p : null,
            }).ToList();
        Lyrics = lines.Count == 0 ? null : new Lyrics(lines, all.Source, all.IsSynced)
            { Ref = all.Ref, TranslationRef = all.TranslationRef, MatchScore = all.MatchScore, Saved = all.Saved };
        CurrentIndex = null;
        Changed?.Invoke(Change.Lyrics);
        Tick();
    }

    void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        try
        {
            switch (e.PropertyName)
            {
                case nameof(Settings.ShowCredits) or nameof(Settings.PronunciationLanguages):
                    ApplyDisplayFilters();
                    break;
                case nameof(Settings.LookUpOtherPlayers):
                    if (Track is { } track) LoadLyrics(track, ignoreCache: false);
                    break;
                case nameof(Settings.RomajiByWord):
                    // Loaded again, so the source's romaji starts from how it came.
                    _romanizer.GroupJapaneseByWord = _settings.RomajiByWord;
                    if (Track is { } song) LoadLyrics(song, ignoreCache: false);
                    break;
                case nameof(Settings.SmoothSweep):
                    SweepPainter.Smooth = _settings.SmoothSweep;
                    ApplyOffset(); // the sweep re-plans
                    break;
                case nameof(Settings.Offset):
                    ApplyOffset();
                    break;
                case nameof(Settings.PlayerChoice):
                    _media.Choice = _settings.PlayerChoice;
                    break;
            }
        }
        catch (Exception error) { LastError = "settings: " + error.Message; }
    }
}
