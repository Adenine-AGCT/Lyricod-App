namespace Lyricod.Core;

/// <summary>Acceptance and diagnostics for one automatic lookup.</summary>
/// <param name="playerSource">The playing app's own lyric source (NetEase Cloud Music's, QQ Music's): searched first.</param>
/// <param name="isBrowser">The title is a video's and the artist its channel: see <see cref="VideoTitle"/>.</param>
public sealed class LyricsSearch(bool isMusicPlayer, bool lookUpOtherPlayers = true, LyricsSource? playerSource = null, bool isBrowser = false)
{
    // An exact title and artist score 6; an exact title and length alone score 5.5.
    public const double ConfidentScore = 5.5;
    public bool IsMusicPlayer { get; } = isMusicPlayer;
    public LyricsSource? PlayerSource { get; } = playerSource;
    public bool IsBrowser { get; } = isBrowser;
    public bool AutomaticLookupAllowed { get; } = isMusicPlayer || lookUpOtherPlayers;
    public double? BestScore { get; private set; }

    /// <summary>Music sources keep their existing thresholds; other players need evidence.</summary>
    public bool Accepts(double? score, bool? titleMatched) =>
        IsMusicPlayer || score >= ConfidentScore && titleMatched == true;

    internal void Observe(double? score)
    {
        if (score is { } value && double.IsFinite(value) && (BestScore == null || value > BestScore)) BestScore = value;
    }

    internal List<LyricsCandidate> Observe(List<LyricsCandidate> candidates)
    {
        foreach (var candidate in candidates) Observe(candidate.Score);
        return candidates;
    }

    /// <summary>
    /// The songs to search for, in turn: a browser's video read up to three ways (<see cref="VideoTitle.Read"/>),
    /// and none for a video that says it has no vocals; anything else as <see cref="Prepare"/> leaves it.
    /// </summary>
    public List<Track> Readings(Track track) => !IsBrowser ? [Prepare(track)] : NoVocals(track) ? [] : Video(track);

    /// <summary>A browser's video that says it has no vocals: nothing is looked up for it.</summary>
    public bool NoVocals(Track track) => IsBrowser && TrackMatcher.Versions(track.Title).Contains("novocals");

    static List<Track> Video(Track track) => [.. VideoTitle.Read(track.Title, track.Artist).Select(r => track with
        {
            Title = r.Title, Artist = r.Artists.FirstOrDefault() ?? "", ArtistAliases = [.. r.Artists.Skip(1)],
            TitleAliases = r.TitleAliases, ArtistFromTitle = r.ArtistFromTitle, RawTitle = track.Title,
        })];

    /// <summary>What Choose Lyrics scores against: for a browser, each reading of the video; it searches for the first.</summary>
    public List<Track> Songs(Track track) => IsBrowser ? Video(track) : [track];

    /// <summary>A music video's artist prefix is not part of its song title.</summary>
    public Track Prepare(Track track)
    {
        if (IsMusicPlayer) return track;
        int dash = track.Title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash <= 0) return track;
        var prefix = TrackMatcher.Normalize(track.Title[..dash]);
        if (prefix.Length == 0 || prefix != TrackMatcher.Normalize(track.Artist)) return track;
        var title = track.Title[(dash + 3)..].Trim();
        return title.Length == 0 ? track : track with { Title = title };
    }
}
