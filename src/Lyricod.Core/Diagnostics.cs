using System.Globalization;

namespace Lyricod.Core;

/// <summary>Deliberately English, numbers and source names included, so bug reports read the same everywhere.</summary>
public static class Diagnostics
{
    public static string Text(string version, string system, string architecture,
        string? playerName, string? playerId, bool isPlaying, Track? track, Lyrics? lyrics,
        bool searching, bool pinned, double songOffset, double offset, string? lastError = null, string? userProfile = null,
        bool? playerTimeline = null, (int Width, int Height)? cover = null, string? font = null, InstallKind? installKind = null,
        bool? musicPlayer = null, double? bestMatchScore = null, bool? automaticLookupAllowed = null,
        long? coverBytes = null, bool? coverWhole = null, string? glass = null, IReadOnlyList<string>? experimental = null,
        bool? browser = null, bool noVocals = false, LyricsRef? picked = null, TimeSpan? lastErrorAge = null)
    {
        // Error messages and some player ids carry paths with the user's name in them.
        playerId = Redact(playerId, userProfile);
        lastError = Redact(lastError, userProfile);

        List<string> app = [$"Lyricod {version} on {system}, {architecture}"];
        if (installKind is { } installation) app.Add($"Install: {installation.ToString().ToLowerInvariant()}");
        if (font != null) app.Add($"Font: {Redact(font, userProfile)}");
        if (glass != null) app.Add($"Glass capture: {glass}");
        // A report about something that's still being tried out should say it was on.
        if (experimental is { Count: > 0 }) app.Add($"Experimental: {string.Join(", ", experimental)}");

        List<string> player = [];
        if (playerId != null)
        {
            // A browser's title is a video's, read for the song in it; another app's is taken as it is.
            string kind = musicPlayer switch { true => ", music player", false => browser == true ? ", browser" : ", other app", null => "" };
            string line = $"Player: {playerName ?? playerId} ({playerId}){kind}, {(isPlaying ? "playing" : "paused")}";
            // Without the player's position, Lyricod times the song itself, and seeking can put it out of step.
            if (playerTimeline is { } timeline) line += timeline ? ", position from the player" : ", no position from the player";
            if (automaticLookupAllowed == false) line += ", lyric lookup off";
            player.Add(line);
        }

        List<string> song = [];
        if (track != null)
        {
            var details = new List<string>();
            if (double.IsFinite(track.Duration) && track.Duration > 0 && track.Duration < int.MaxValue)
            {
                int seconds = (int)Math.Round(track.Duration);
                details.Add(FormattableString.Invariant($"{seconds / 60}:{seconds % 60:00}"));
            }
            if ((track.QqSongMid ?? track.QqSongId?.ToString(CultureInfo.InvariantCulture)) is { } qq) details.Add($"QQ {qq}");
            song.Add($"Song: {track.Title} — {track.Artist}" + (details.Count > 0 ? $" ({string.Join(", ", details)})" : ""));
        }
        if (cover is { } c)
        {
            // Size of the cover the player handed over, and whether it came whole (see ArtworkCheck).
            string size = coverBytes is not { } n ? "" : n < 1024 * 1024 ? FormattableString.Invariant($", {Math.Max(1, n / 1024)} KB")
                : FormattableString.Invariant($", {n / (1024.0 * 1024):0.0} MB");
            string whole = coverWhole is not { } w ? "" : w ? ", whole" : ", cut short";
            song.Add(FormattableString.Invariant($"Cover: {c.Width}×{c.Height} px{size}{whole}"));
        }

        List<string> words = [];
        if (lyrics != null)
        {
            string Name(LyricsSource? s) => s switch
            {
                LyricsSource.Qq => "QQ Music", LyricsSource.Netease => "NetEase", LyricsSource.Lrclib => "LRCLIB",
                LyricsSource.Amll => "AMLL TTML DB", _ => lyrics.Source,
            };
            string source = Name(lyrics.Ref?.Source);
            string kind = !lyrics.IsSynced ? "unsynced" : lyrics.IsWordSynced ? "word by word" : "line by line";
            string line = $"Lyrics: {source}, {kind}, {lyrics.Lines.Count} line{(lyrics.Lines.Count == 1 ? "" : "s")}";
            if (lyrics.Ref is { } reference) line += $" ({Id(reference)})";
            // The score of the copy that's showing. A saved copy passed when it was saved: Search again looks afresh.
            if (lyrics.MatchScore is { } match) line += FormattableString.Invariant($", match {match:0.##}");
            if (lyrics.Saved) line += ", saved copy";
            words.Add(line);
            int count = lyrics.Lines.Count;
            int translated = lyrics.Lines.Count(l => !string.IsNullOrWhiteSpace(l.Translation));
            // The player's platform's translation over another platform's word-by-word lines.
            string from = lyrics.TranslationRef is { } tr && tr != lyrics.Ref ? $", from {Name(tr.Source)} ({Id(tr)})" : "";
            if (translated > 0) words.Add($"Translation: {translated} of {count} lines{from}");
            // Where each pronunciation came from: the source as given, the source grouped by word, or Lyricod's own.
            var said = lyrics.Lines.Select(l => l.Pronunciation).OfType<Pronunciation>().Where(p => !string.IsNullOrWhiteSpace(p.Text)).ToList();
            if (said.Count > 0)
            {
                var origins = new[] { (PronunciationOrigin.Source, "source's as given"), (PronunciationOrigin.SourceByWord, "source's by word"), (PronunciationOrigin.Lyricod, "Lyricod's") }
                    .Select(o => (o.Item2, Lines: said.Count(p => p.Origin == o.Item1))).Where(o => o.Lines > 0).Select(o => $"{o.Item1} {o.Lines}");
                words.Add($"Pronunciation: {said.Count} of {count} lines ({string.Join(", ", origins)})");
            }
            words.Add($"Picked by hand: {(pinned ? "yes" : "no")}");
        }
        else if (track != null)
        {
            // Why there are none, in the order the lookup gives up.
            string why = pinned ? "the one picked by hand didn't load" + (picked is { } pick ? $": {Id(pick)}" : "")
                : noVocals ? "the video says it has no vocals, so none were looked up"
                : automaticLookupAllowed == false ? "lookup is off for this app"
                : bestMatchScore is not { } best ? "nothing found"
                // The best is the best any result scored. One that scored enough can still go unused: its title
                // didn't match, a music player's source wanted more, or it had no lyrics to show.
                : musicPlayer == false && best < LyricsSearch.ConfidentScore
                    ? FormattableString.Invariant($"no result good enough: best {best:0.##}, needs {LyricsSearch.ConfidentScore:0.##} and a matching title")
                : FormattableString.Invariant($"no result could be used: best match {best:0.##}");
            words.Add(searching ? "Lyrics: searching" : $"Lyrics: none ({why})");
        }
        string songTiming = track == null ? "" : $"this song {Seconds(songOffset)}, ";
        words.Add($"Timing: {songTiming}all songs {Seconds(offset)}");

        // It stays until the next one: its age says whether it belongs to what's being reported.
        List<string> error = string.IsNullOrEmpty(lastError) ? [] : [$"Last error{Ago(lastErrorAge)}: {lastError}"];
        return string.Join("\n\n", new[] { app, player, song, words, error }.Where(g => g.Count > 0).Select(g => string.Join("\n", g)));
    }

    static string? Redact(string? text, string? userProfile) =>
        text == null || string.IsNullOrEmpty(userProfile) ? text
        : text.Replace(userProfile.TrimEnd('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);

    static string Id(LyricsRef reference) => $"{reference.Source.ToString().ToLowerInvariant()}:{reference.Id}";

    static string Ago(TimeSpan? age) => age is not { } a ? ""
        : a.TotalMinutes < 1 ? " (just now)"
        : a.TotalHours < 1 ? FormattableString.Invariant($" ({(int)a.TotalMinutes} min ago)")
        : a.TotalDays < 2 ? FormattableString.Invariant($" ({(int)a.TotalHours} h ago)")
        : FormattableString.Invariant($" ({(int)a.TotalDays} d ago)");

    static string Seconds(double value) => value.ToString("+0.00;−0.00;+0.00", CultureInfo.InvariantCulture) + " s";
}
