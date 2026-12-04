using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace Lyricod.Core.Tests;

public class LyricsProviderTests
{
    const string LineJson = """{"lyric":"[00:01.00]Hello"}""";
    const string LegacyJson = """{"data":{"song":{"list":[{"songmid":"qq-song","songid":42,"songname":"Hello","singer":[{"name":"Singer"}],"interval":120}]}}}""";
    const string ModernJson = """{"req":{"data":{"body":{"song":{"list":[{"mid":"wrong-song","id":43,"name":"Hello","singer":[{"name":"Singer"}],"interval":120}]}}}}}""";
    static Track Track() => new() { TrackId = "test", Title = "Hello", Artist = "Singer", Duration = 120, QqSongMid = "qq-song", QqSongId = 42 };

    [Fact]
    public async Task FreshLinesAreVisibleBeforeRequestingWordTiming()
    {
        var events = new List<string>();
        using var fixture = new Fixture(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host == "u.y.qq.com") events.Add("word check");
            return Response(uri.AbsolutePath.Contains("cloudsearch") ? NeteaseSong
                : uri.AbsolutePath.Contains("lyric/v1") ? NeteaseLyrics : "{}");
        });
        Lyrics? shown = null;
        var lyrics = await fixture.Provider.GetLyrics(new Track { Title = "Hello", Artist = "Singer", Duration = 120 },
            ct: TestContext.Current.CancellationToken, onFirstSynced: lines => { shown = lines; events.Add("first display"); });
        Assert.Equal("first display", events.First());
        Assert.Contains("word check", events);
        Assert.Same(shown, lyrics);
    }

    [Fact]
    public async Task QqLinesDoNotRepeatTheSameNeteaseSearch()
    {
        var queries = new List<string>();
        using var fixture = new Fixture(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.Contains("cloudsearch") && uri.Query.Contains("type=1&"))
                queries.Add(Uri.UnescapeDataString(uri.Query));
            return Response(uri.AbsolutePath.Contains("fcg_query_lyric") ? LineJson : "{}");
        });

        var lyrics = await fixture.Provider.GetLyrics(Track(), ct: TestContext.Current.CancellationToken);
        Assert.Equal("QQ Music", lyrics?.Source);
        Assert.NotEmpty(queries);
        Assert.Equal(queries.Distinct(), queries);
    }

    [Fact]
    public async Task FailedWordCheckShowsCacheFirstAndIsRetriedNextDay()
    {
        var events = new ConcurrentQueue<string>();
        using var fixture = new Fixture(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            events.Enqueue(path);
            if (path.Contains("lyric_download")) return Response("unavailable", HttpStatusCode.ServiceUnavailable);
            return Response(path.Contains("fcg_query_lyric") ? LineJson : "{}");
        });
        var track = Track();
        var file = fixture.Seed(track);
        var original = File.ReadAllBytes(file);
        // Due (saved two days ago), then not (just tried), then due again the next day.
        foreach (var daysAgo in new[] { 2, 0, 2 })
        {
            if (daysAgo > 0) Fixture.Age(file, daysAgo);
            Lyrics? shown = null;
            var result = await fixture.Provider.GetLyrics(track, ct: TestContext.Current.CancellationToken, onCached: cached =>
            {
                Assert.Equal("Hello", cached.Lines[0].Text);
                shown = cached;
                events.Enqueue("cached");
            });
            Assert.Equal("NetEase", result?.Source);
            Assert.False(result?.IsWordSynced);
            // Unchanged: the very lyrics already shown, so the app needn't show them again.
            if (shown != null) Assert.Same(shown, result);
            Assert.Equal(original, File.ReadAllBytes(file));
        }
        Assert.Equal("cached", events.First());
        Assert.Equal(2, events.Count(e => e.Contains("lyric_download")));
        Assert.Equal(2, events.Count(e => e == "cached"));
    }

    [Fact]
    public async Task RecentlyCheckedCacheSkipsNetwork()
    {
        var requests = 0;
        using var fixture = new Fixture(_ => { requests++; return Response("{}"); });
        var track = Track();
        fixture.Seed(track);
        var callbacks = 0;
        var result = await fixture.Provider.GetLyrics(track, ct: TestContext.Current.CancellationToken, onCached: _ => callbacks++);
        Assert.Equal("Hello", result?.Lines[0].Text);
        Assert.Equal(0, requests);
        Assert.Equal(0, callbacks);
    }

    [Fact]
    public async Task CancellationAfterCachedCallbackDoesNotRequestOrMutateCache()
    {
        var requests = 0;
        using var fixture = new Fixture(_ => { requests++; return Response("{}"); });
        using var cancellation = new CancellationTokenSource();
        var track = Track();
        var file = fixture.Seed(track);
        var original = File.ReadAllBytes(file);
        var savedAt = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, savedAt);
        var callbacks = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Provider.GetLyrics(track, ct: cancellation.Token,
            onCached: _ => { callbacks++; cancellation.Cancel(); }));
        Assert.Equal(1, callbacks);
        Assert.Equal(0, requests);
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Equal(savedAt, File.GetLastWriteTimeUtc(file));
    }

    [Fact]
    public async Task CancellationDuringFetchDoesNotCreateCache()
    {
        using var cancellation = new CancellationTokenSource();
        using var fixture = new Fixture(_ => { cancellation.Cancel(); return Response(LineJson); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Provider.GetLyrics(Track(),
            pinned: new LyricsRef(LyricsSource.Qq, "qq-song"), ct: cancellation.Token));
        Assert.Equal(0, fixture.Provider.CachedCount());
    }

    [Fact]
    public async Task OddNeteaseReplyFallsThroughToTheNextSource()
    {
        using var fixture = new Fixture(request => Response(
            request.RequestUri!.Host.EndsWith("163.com") ? """{"result":42}"""
            : request.RequestUri.AbsolutePath.Contains("fcg_query_lyric") ? LineJson : "{}"));
        var result = await fixture.Provider.GetLyrics(Track(), ct: TestContext.Current.CancellationToken);
        Assert.Equal("QQ Music", result?.Source);
    }

    [Theory]
    [InlineData("{\"req\":0}")]
    [InlineData("{\"req\":{\"data\":{\"body\":{\"song\":{\"list\":[0]}}}}}")]
    [InlineData("not-json")]
    public async Task MalformedQqSearchFallsBackToLegacy(string malformed)
    {
        var hosts = new List<string>();
        using var fixture = new Fixture(request =>
        {
            hosts.Add(request.RequestUri!.Host);
            return Response(request.RequestUri.Host == "u.y.qq.com" ? malformed : LegacyJson);
        });
        var results = await fixture.Provider.QqCandidates("Hello Singer", Track(), TestContext.Current.CancellationToken);
        Assert.Equal("qq-song", Assert.Single(results).Id.Id);
        Assert.Equal(["u.y.qq.com", "shc.y.qq.com"], hosts);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "wrong-song")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "qq-song")]
    public async Task QqSearchStatusControlsWhetherItsJsonIsAccepted(HttpStatusCode status, string expected)
    {
        using var fixture = new Fixture(request => request.RequestUri!.Host == "u.y.qq.com"
            ? Response(ModernJson, status) : Response(LegacyJson));
        var results = await fixture.Provider.QqCandidates("Hello Singer", Track(), TestContext.Current.CancellationToken);
        Assert.Equal(expected, Assert.Single(results).Id.Id);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task TitleOnlyQqMatchDependsOnThePlayer(bool musicPlayer, bool accepted)
    {
        using var fixture = new Fixture(request => Response(
            request.RequestUri!.Host == "u.y.qq.com" ? ModernJson
            : request.RequestUri.AbsolutePath.Contains("fcg_query_lyric") ? LineJson : "{}"));
        var search = new LyricsSearch(musicPlayer);
        var result = await fixture.Provider.GetLyrics(new Track { Title = "Hello" }, search: search, ct: TestContext.Current.CancellationToken);
        Assert.Equal(accepted, result != null);
        Assert.Equal(accepted ? 1 : 0, fixture.Provider.CachedCount());
        Assert.Equal(3, search.BestScore);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(3.0, true)]
    [InlineData(5.5, false)]
    [InlineData(8.5, null)]
    public async Task UnverifiedOrWeakCacheIsNeverShownInABrowser(double? score, bool? titleMatched)
    {
        int requests = 0, callbacks = 0;
        using var fixture = new Fixture(_ => { requests++; return Response("{}"); });
        var track = Track();
        var file = fixture.Seed(track, score, titleMatched);
        var original = File.ReadAllText(file);
        var result = await fixture.Provider.GetLyrics(track, search: new LyricsSearch(false),
            onCached: _ => callbacks++, ct: TestContext.Current.CancellationToken);
        Assert.Null(result);
        Assert.True(requests > 0);
        Assert.Equal(0, callbacks);
        Assert.Equal(original, File.ReadAllText(file));
    }

    [Fact]
    public async Task ConfidentCacheSkipsNetworkAndReportsItsScore()
    {
        using var fixture = new Fixture(_ => throw new InvalidOperationException("Unexpected request"));
        var track = Track();
        fixture.Seed(track, 6, true);
        var search = new LyricsSearch(false);
        var saved = await fixture.Provider.GetLyrics(track, search: search, ct: TestContext.Current.CancellationToken);
        Assert.Equal(6, search.BestScore);
        // Diagnostics say so: it passed when it was saved, and carries the score it was saved with.
        Assert.True(saved!.Saved);
        Assert.Equal(6, saved.MatchScore);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PinnedLyricsBypassTheBrowserBar(bool cached)
    {
        int requests = 0;
        using var fixture = new Fixture(_ => { requests++; return Response("""{"lrc":{"lyric":"[00:01.00]Chosen"}}"""); });
        var track = Track();
        if (cached) fixture.Seed(track);
        var result = await fixture.Provider.GetLyrics(track, pinned: LyricsRef.Netease(7), search: new LyricsSearch(false),
            ct: TestContext.Current.CancellationToken);
        Assert.Equal(cached ? "Hello" : "Chosen", result?.Lines[0].Text);
        Assert.Equal(cached ? 0 : 1, requests);
    }

    const string NeteaseSong = """{"result":{"songs":[{"id":7,"name":"Hello","ar":[{"name":"Singer"}],"dt":120000}]}}""";
    const string NeteaseLyrics = """{"lrc":{"lyric":"[00:01.00]Hello"}}""";
    const string LrclibSong = """{"id":9,"trackName":"Hello","artistName":"Singer","duration":120,"syncedLyrics":"[00:01.00]Hello"}""";

    /// <summary>Only this one source knows Hello; every other request gets an empty reply.</summary>
    static Fixture OnlyFrom(string source, Action? onRequest = null) => new(request =>
    {
        onRequest?.Invoke();
        var uri = request.RequestUri!;
        return Response(source switch
        {
            "netease" when uri.AbsolutePath.Contains("cloudsearch") && uri.Query.Contains("type=1&") => NeteaseSong,
            "netease" when uri.AbsolutePath.Contains("lyric/v1") => NeteaseLyrics,
            "qq" when uri.Host == "u.y.qq.com" => ModernJson,
            "qq" when uri.AbsolutePath.Contains("fcg_query_lyric") => LineJson,
            "lrclib-exact" when uri.Host == "lrclib.net" && uri.AbsolutePath == "/api/get" => LrclibSong,
            "lrclib-search" when uri.Host == "lrclib.net" && uri.AbsolutePath == "/api/search" => "[" + LrclibSong + "]",
            _ => "{}",
        });
    });

    [Theory]
    [InlineData("netease")]
    [InlineData("qq")]
    [InlineData("lrclib-exact")]
    [InlineData("lrclib-search")]
    public async Task ConfidentMusicVideoIsScoredCachedAndReused(string source)
    {
        int requests = 0;
        using var fixture = OnlyFrom(source, () => requests++);
        var track = new Track { Title = "Singer - Hello (Official Video)", Artist = "Singer", Duration = 120 };
        // Even an old, unscored entry is searched again and replaced with evidence.
        var file = fixture.Seed(track);
        var search = new LyricsSearch(false);
        var result = await fixture.Provider.GetLyrics(track, search: search, ct: TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.Equal(8.5, search.BestScore);
        Assert.False(result.Saved);
        Assert.Equal(8.5, result.MatchScore);
        var raw = JsonSerializer.Deserialize<RawLyrics>(File.ReadAllText(file))!;
        Assert.Equal(8.5, raw.MatchScore);
        Assert.True(raw.TitleMatched);
        var count = requests;
        Assert.NotNull(await fixture.Provider.GetLyrics(track, search: new LyricsSearch(false), ct: TestContext.Current.CancellationToken));
        Assert.Equal(count, requests);
    }

    [Theory]
    [InlineData("泡沫 (G.E.M.重生版)", 2)]
    [InlineData("泡沫", 1)]
    public async Task OfEquallyGoodResultsTheOneTitledInFullIsTaken(string title, long expected)
    {
        // A re-recording a second shorter, listed after the original or before it.
        const string first = """{"id":1,"name":"泡沫","ar":[{"name":"G.E.M.邓紫棋"}],"dt":259000}""", second = """{"id":2,"name":"泡沫 (G.E.M.重生版)","ar":[{"name":"G.E.M.邓紫棋"}],"dt":258000}""";
        var songs = "{\"result\":{\"songs\":[" + (expected == 2 ? first + "," + second : second + "," + first) + "]}}";
        using var fixture = new Fixture(request => Response(request.RequestUri!.AbsolutePath.Contains("cloudsearch") && request.RequestUri.Query.Contains("type=1&") ? songs
            : request.RequestUri.AbsolutePath.Contains("lyric/v1") ? NeteaseLyrics : "{}"));
        var lyrics = await fixture.Provider.GetLyrics(new Track { Title = title, Artist = "G.E.M.邓紫棋", Duration = 258.5 }, ct: TestContext.Current.CancellationToken);
        Assert.Equal(LyricsRef.Netease(expected), lyrics?.Ref);
        Assert.Equal(8.5, lyrics!.MatchScore);
    }

    [Theory]
    [InlineData("netease")]
    [InlineData("lrclib-exact")]
    [InlineData("lrclib-search")]
    public async Task TitleOnlyMatchesAreNotCachedForBrowsers(string source)
    {
        using var fixture = OnlyFrom(source);
        var search = new LyricsSearch(false);
        Assert.Null(await fixture.Provider.GetLyrics(new Track { Title = "Hello" }, search: search, ct: TestContext.Current.CancellationToken));
        Assert.Equal(3, search.BestScore);
        Assert.Equal(0, fixture.Provider.CachedCount());
    }

    [Fact]
    public async Task BrowserWordUpgradeCannotUseAnUnscoredQqId()
    {
        var paths = new List<string>();
        using var fixture = new Fixture(request => { paths.Add(request.RequestUri!.AbsolutePath); return Response(ModernJson); });
        var track = Track() with { Title = "Other" };
        var file = fixture.Seed(track, 8.5, true);
        Fixture.Age(file, 2);
        // The search reply has the wrong title, despite a tempting direct QQ id on the track.
        var result = await fixture.Provider.GetLyrics(track, search: new LyricsSearch(false), ct: TestContext.Current.CancellationToken);
        Assert.Equal("NetEase", result?.Source);
        Assert.Equal(8.5, JsonSerializer.Deserialize<RawLyrics>(File.ReadAllText(file))!.MatchScore);
        Assert.DoesNotContain(paths, p => p.Contains("lyric_download") || p.Contains("fcg_query_lyric"));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task NeteaseFallbackCannotDropBelowTheBrowserBar(bool musicPlayer, bool accepted)
    {
        const string songs = """{"result":{"songs":[{"id":7,"name":"Hello","ar":[{"name":"Singer"}]},{"id":8,"name":"Hello there","ar":[{"name":"Singer"}]}]}}""";
        using var fixture = new Fixture(request =>
        {
            var uri = request.RequestUri!;
            return Response(uri.AbsolutePath.Contains("cloudsearch") ? songs
                : uri.AbsolutePath.Contains("lyric/v1") && uri.Query.Contains("id=8&") ? NeteaseLyrics : "{}");
        });
        var search = new LyricsSearch(musicPlayer);
        var result = await fixture.Provider.GetLyrics(new Track { Title = "Hello", Artist = "Singer" }, search: search,
            ct: TestContext.Current.CancellationToken);
        Assert.Equal(accepted, result != null);
        Assert.Equal(6, search.BestScore);
        Assert.Equal(accepted ? 1 : 0, fixture.Provider.CachedCount());
    }

    [Fact]
    public async Task BrowserDoesNotTrustAnArtistGuessFromAnEarlierMusicSearch()
    {
        const string artists = """{"result":{"artists":[{"name":"歌手"}]}}""";
        using var fixture = new Fixture(_ => Response(artists));
        var track = new Track { Artist = "Vlog channel" };
        var guessed = await fixture.Provider.WithAliases(track, TestContext.Current.CancellationToken);
        Assert.Contains("歌手", guessed.ArtistAliases);
        var verified = await fixture.Provider.WithAliases(track, TestContext.Current.CancellationToken, allowGuess: false);
        Assert.Empty(verified.ArtistAliases);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ArtistAndDurationWithoutTitleOnlyWorkForMusicPlayers(bool musicPlayer)
    {
        using var fixture = new Fixture(request => Response(request.RequestUri!.Host == "u.y.qq.com" ? ModernJson
            : request.RequestUri.AbsolutePath.Contains("fcg_query_lyric") ? LineJson : "{}"));
        var search = new LyricsSearch(musicPlayer);
        var track = new Track { Title = "Unrelated", Artist = "Singer", Duration = 120 };
        var result = await fixture.Provider.GetLyrics(track, search: search, ct: TestContext.Current.CancellationToken);
        Assert.Equal(musicPlayer, result != null);
        Assert.Equal(5.5, search.BestScore);
        Assert.Equal(musicPlayer ? 1 : 0, fixture.Provider.CachedCount());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WordUpgradeKeepsItsSevenPointBar(bool cached)
    {
        var paths = new List<string>();
        using var fixture = new Fixture(request =>
        {
            var uri = request.RequestUri!;
            paths.Add(uri.AbsolutePath);
            return Response(uri.AbsolutePath.Contains("cloudsearch") ? NeteaseSong
                : uri.AbsolutePath.Contains("lyric/v1") ? NeteaseLyrics
                : uri.Host == "u.y.qq.com" ? ModernJson : "{}");
        });
        var track = new Track { Title = "Hello", Artist = "Singer" };
        if (cached) Fixture.Age(fixture.Seed(track, 6, true), 2);
        var result = await fixture.Provider.GetLyrics(track, search: new LyricsSearch(false), ct: TestContext.Current.CancellationToken);
        Assert.Equal("NetEase", result?.Source);
        Assert.DoesNotContain(paths, p => p.Contains("lyric_download") || p.Contains("fcg_query_lyric"));
    }

    [Fact]
    public async Task DirectQqIdDoesNotBypassBrowserChecks()
    {
        using var fixture = new Fixture(request => Response(request.RequestUri!.AbsolutePath.Contains("fcg_query_lyric") ? LineJson : "{}"));
        Assert.Null(await fixture.Provider.GetLyrics(Track(), search: new LyricsSearch(false), ct: TestContext.Current.CancellationToken));
        Assert.Equal(0, fixture.Provider.CachedCount());
    }

    [Fact]
    public async Task LrclibExactReplyWithoutMetadataIsUnverified()
    {
        using var fixture = new Fixture(request => Response(request.RequestUri!.Host == "lrclib.net"
            ? """{"id":9,"syncedLyrics":"[00:01.00]Hello"}""" : "{}"));
        var search = new LyricsSearch(false);
        Assert.Null(await fixture.Provider.GetLyrics(Track(), search: search, ct: TestContext.Current.CancellationToken));
        Assert.Null(search.BestScore);
        Assert.Equal(0, fixture.Provider.CachedCount());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DurationCorrectionKeepsManualLyricsAndTiming(bool existingChoice)
    {
        using var fixture = new Fixture(_ => throw new Exception("Manual cache should avoid the network"));
        var stale = Track() with { Duration = 0 };
        var corrected = stale with { Duration = 120 };
        var oldFile = fixture.Seed(stale);
        var overrideFile = Path.Combine(Path.GetDirectoryName(oldFile)!, "overrides");
        var overrides = new TrackOverrides(overrideFile);
        overrides[stale] = new TrackOverride { Lyrics = LyricsRef.Netease(7), Offset = 1.5 };
        if (existingChoice)
        {
            var newFile = fixture.Seed(corrected);
            File.WriteAllText(newFile, File.ReadAllText(newFile).Replace("Hello", "Correct recording").Replace("\"7\"", "\"8\""));
            overrides[corrected] = new TrackOverride { Lyrics = LyricsRef.Netease(8), Offset = 0.25 };
        }
        var transition = fixture.Provider.CorrectDuration(stale, 120, overrides);
        var saved = new TrackOverrides(overrideFile);
        var lyrics = await fixture.Provider.GetLyrics(transition, pinned: saved[transition].Lyrics, ct: TestContext.Current.CancellationToken);
        Assert.Equal(stale.TrackId, transition.TrackId);
        Assert.Equal(existingChoice ? "Correct recording" : "Hello", lyrics?.Lines[0].Text);
        Assert.Equal(LyricsRef.Netease(existingChoice ? 8 : 7), lyrics?.Ref);
        Assert.Equal(existingChoice ? 0.25 : 1.5, saved[transition].Offset);
        Assert.True(saved[stale].IsEmpty);
        Assert.False(File.Exists(oldFile));
    }

    public static IEnumerable<object[]> LookupCases()
    {
        foreach (bool music in new[] { false, true })
        foreach (bool setting in new[] { false, true })
        foreach (bool cached in new[] { false, true })
        foreach (bool pinned in new[] { false, true })
            // A music player looks lyrics up whatever the setting says: one set of those is enough.
            if (!(music && setting)) yield return [music, setting, cached, pinned];
    }

    [Theory]
    [MemberData(nameof(LookupCases))]
    public async Task AutomaticLookupRespectsPlayerSettingAndLocalChoices(bool music, bool setting, bool cached, bool pinned)
    {
        var requests = new List<string>();
        using var fixture = new Fixture(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            return Response(path.Contains("lyric/v1") ? NeteaseLyrics : "{}");
        });
        var track = Track();
        if (cached) Fixture.Age(fixture.Seed(track, 6, true), 2); // a word upgrade would normally be due
        var search = new LyricsSearch(MusicPlayers.IsMusicPlayer(music ? "Spotify.exe" : "MSEdge"), setting);
        Assert.Equal(music || setting, search.AutomaticLookupAllowed);
        var result = await fixture.Provider.GetLyrics(track, search: search,
            pinned: pinned ? LyricsRef.Netease(7) : null, ct: TestContext.Current.CancellationToken);
        bool expectedRequests = pinned ? !cached : music || setting;
        Assert.Equal(expectedRequests, requests.Count > 0);
        Assert.Equal(cached || pinned, result != null);
        if (pinned) Assert.All(requests, path => Assert.Contains("lyric/v1", path));
    }

    [Fact]
    public async Task OptOutKeepsUnverifiedLocalLyricsWithoutUpgradingThem()
    {
        using var fixture = new Fixture(_ => throw new Exception("Opt-out must not request the network"));
        Fixture.Age(fixture.Seed(Track()), 2);
        var result = await fixture.Provider.GetLyrics(Track(), search: new LyricsSearch(false, false), ct: TestContext.Current.CancellationToken);
        Assert.Equal("Hello", result?.Lines[0].Text);
    }

    [Fact]
    public async Task ChangingLookupSettingAppliesToTheSameTrack()
    {
        var requests = 0;
        using var fixture = new Fixture(_ => { requests++; return Response("{}"); });
        var track = Track();
        foreach (bool setting in new[] { false, true, false, true })
        {
            int before = requests;
            Assert.Null(await fixture.Provider.GetLyrics(track, search: new LyricsSearch(false, setting), ct: TestContext.Current.CancellationToken));
            Assert.Equal(setting, requests > before);
        }
    }

    // ---- The player's own platform first; another platform's words with its translation ----

    const string QqTranslated = """{"lyric":"[00:01.00]Hello","trans":"[00:01.00]QQ's translation"}""";
    const string NeteaseWords = """{"lrc":{"lyric":"[00:01.00]Hello"},"yrc":{"lyric":"[1200,2000](1200,1000,0)Hel(2200,1000,0)lo"},"tlyric":{"lyric":"[00:01.00]NetEase's translation"}}""";

    /// <summary>Both platforms have Hello; NetEase's reply is <paramref name="neteaseLyrics"/>, QQ Music's <paramref name="qqLyrics"/> (no word-by-word QRC).</summary>
    static Fixture TwoPlatforms(string neteaseLyrics, string qqLyrics) => new(request =>
    {
        var uri = request.RequestUri!;
        return Response(uri.AbsolutePath.Contains("cloudsearch") && uri.Query.Contains("type=1&") ? NeteaseSong
            : uri.AbsolutePath.Contains("lyric/v1") ? neteaseLyrics
            : uri.Host == "u.y.qq.com" ? ModernJson
            : uri.AbsolutePath.Contains("fcg_query_lyric") ? qqLyrics : "{}");
    });

    [Theory]
    [InlineData(null, "NetEase")]
    [InlineData(LyricsSource.Netease, "NetEase")]
    [InlineData(LyricsSource.Qq, "QQ Music")]
    public async Task ThePlayersOwnPlatformIsSearchedFirst(LyricsSource? player, string expected)
    {
        using var fixture = TwoPlatforms(NeteaseLyrics, LineJson);
        var result = await fixture.Provider.GetLyrics(new Track { Title = "Hello", Artist = "Singer", Duration = 120 },
            search: new LyricsSearch(true, playerSource: player), ct: TestContext.Current.CancellationToken);
        Assert.Equal(expected, result?.Source);
        Assert.Null(result?.TranslationRef);
    }

    [Fact]
    public async Task OtherPlatformsWordsKeepThePlayersTranslation()
    {
        using var fixture = TwoPlatforms(NeteaseWords, QqTranslated);
        var track = new Track { Title = "Hello", Artist = "Singer", Duration = 120 };
        var search = new LyricsSearch(true, playerSource: LyricsSource.Qq);
        var result = await fixture.Provider.GetLyrics(track, search: search, ct: TestContext.Current.CancellationToken);
        Assert.True(result?.IsWordSynced);
        Assert.Equal("QQ's translation", result!.Lines[0].Translation);
        Assert.Equal("NetEase + QQ Music", result.Source);
        Assert.Equal(LyricsSource.Netease, result.Ref?.Source);
        Assert.Equal(new LyricsRef(LyricsSource.Qq, "wrong-song", 43), result.TranslationRef);
        // Saved as merged: shown again without asking either platform.
        var again = await fixture.Provider.GetLyrics(track, search: search, ct: TestContext.Current.CancellationToken);
        Assert.Equal("QQ's translation", again?.Lines[0].Translation);
        Assert.Equal(result.TranslationRef, again?.TranslationRef);
    }

    static RawLyrics Words(string? translation = null, string? romanization = null) => new()
    {
        Source = "QQ Music", Qrc = "[1200,2000]Hel(1200,1000)lo(2200,1000)\n[4200,2000]World(4200,2000)", Translation = translation,
        Romanization = romanization, Ref = new LyricsRef(LyricsSource.Qq, "mid", 1), MatchScore = 8, TitleMatched = true,
    };

    static RawLyrics FirstFound(string? translation, string? romanization = null) => new()
    {
        Source = "NetEase", Lrc = "[00:01.00]Hello\n[00:04.00]World", Translation = translation, Romanization = romanization, Ref = LyricsRef.Netease(7),
    };

    [Fact]
    public void MergedLyricsTakeTheWordsAndTheFirstPlatformsTranslation()
    {
        var merged = LyricsProvider.WithTranslation(Words("[00:01.20]QQ one\n[00:04.20]QQ two", "[00:01.20]qq ro"),
            FirstFound("[00:01.00]NetEase one\n[00:04.00]NetEase two", "[00:01.00]netease ro"))!.Parse()!;
        Assert.True(merged.IsWordSynced);
        Assert.Equal(["NetEase one", "NetEase two"], merged.Lines.Select(l => l.Translation));
        Assert.Equal("qq ro", merged.Lines[0].Pronunciation?.Text); // reads the words' own text
        Assert.Equal(LyricsRef.Netease(7), merged.TranslationRef);
        Assert.Equal("QQ Music + NetEase", merged.Source);
        // No pronunciation with the words: the first platform's.
        var borrowed = LyricsProvider.WithTranslation(Words(), FirstFound("[00:01.00]NetEase one", "[00:01.00]netease ro"))!.Parse()!;
        Assert.Equal("netease ro", borrowed.Lines[0].Pronunciation?.Text);
    }

    [Fact]
    public void WithoutATranslationTheWordsComeAsTheyAre()
    {
        var words = Words("[00:01.20]QQ one");
        Assert.Same(words, LyricsProvider.WithTranslation(words, FirstFound(null)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TranslationThatDoesNotLineUpIsNotLaidOver(bool wordsTranslated)
    {
        // The first platform's lines start seconds apart from the words' (another edit of the song).
        var words = Words(wordsTranslated ? "[00:01.20]QQ one" : null);
        var first = FirstFound("[00:09.00]NetEase one\n[00:14.00]NetEase two");
        first.Lrc = "[00:09.00]Hello\n[00:14.00]World";
        var result = LyricsProvider.WithTranslation(words, first);
        if (wordsTranslated) Assert.Same(words, result); else Assert.Null(result);
    }

    /// <summary>NetEase knows these songs whatever is asked, each with lyrics that are its title; nothing else answers.</summary>
    static Fixture Catalogue(params (long Id, string Title, string Artists, double Seconds)[] songs) => new(request =>
    {
        var uri = request.RequestUri!;
        if (uri.AbsolutePath.Contains("cloudsearch") && uri.Query.Contains("type=1&"))
            return Response(JsonSerializer.Serialize(new { result = new { songs = songs.Select(s => new
            {
                id = s.Id, name = s.Title, ar = s.Artists.Split(", ").Select(a => new { name = a }), dt = s.Seconds * 1000,
            }) } }));
        if (uri.AbsolutePath.Contains("lyric/v1") && songs.FirstOrDefault(s => uri.Query.Contains($"id={s.Id}&")) is { Title: { } title })
            return Response(JsonSerializer.Serialize(new { lrc = new { lyric = "[00:01.00]" + title } }));
        return Response("{}");
    });

    static LyricsSearch Browser() => new(false, isBrowser: true);

    [Theory]
    // The channel is the show, and the take is a minute longer than the record.
    [InlineData("MAN WITH A MISSION×milet - 絆ノ奇跡 / THE FIRST TAKE", "THE FIRST TAKE", 287, "", 1, false)]
    // A label's channel.
    [InlineData("Neck Deep - Gold Steps (Official Music Video)", "Hopeless Records", 221, "", 4, false)]
    // The artist's own channel, the title in 「」 and a tie-in note.
    [InlineData("milet「My Voice, My Life」Music Video (テレビ朝日系・木曜ドラマ「アナログナース〜デジタルってなんなんだよ!?〜」主題歌)", "milet Official YouTube Channel", 244, "", 6, false)]
    // YouTube's art track, which already worked.
    [InlineData("December", "Neck Deep - Topic", 219, "Life's Not Out to Get You", 7, true)]
    public async Task VideosFindTheirSong(string title, string channel, double seconds, string album, long song, bool foundBefore)
    {
        using var fixture = Catalogue(
            (1, "絆ノ奇跡", "MAN WITH A MISSION, milet", 223),
            (2, "絆ノ奇跡 (Instrumental)", "MAN WITH A MISSION, milet", 223),
            (3, "絆ノ奇跡", "Cover Singer", 287),
            (4, "Gold Steps", "Neck Deep", 193),
            (5, "Gold Steps (Acoustic)", "Neck Deep", 221),
            (6, "My Voice, My Life", "milet", 236),
            (7, "December", "Neck Deep", 219),
            (8, "December (Again)", "Neck Deep, Mark Hoppus", 250));
        var track = new Track { Title = title, Artist = channel, Album = album, Duration = seconds };
        var result = await fixture.Provider.GetLyrics(track, search: Browser(), ct: TestContext.Current.CancellationToken);
        Assert.Equal(LyricsRef.Netease(song), result?.Ref);
        // Saved under what the browser reported, which is also what the app shows.
        Assert.True(File.Exists(Path.Combine(fixture.Dir, LyricsProvider.CacheKey(track) + ".json")));
        // Another player that isn't a music player is judged as before.
        var other = await fixture.Provider.GetLyrics(track, ignoreCache: true, search: new LyricsSearch(false), ct: TestContext.Current.CancellationToken);
        Assert.Equal(foundBefore, other != null);
    }

    [Fact]
    public async Task TitleAndArtistFromTheVideoOutweighItsLength()
    {
        using var fixture = Catalogue((1, "Hello", "Singer", 200), (2, "Hello", "Singer", 260), (3, "Hello", "Someone Else", 300));
        var search = Browser();
        var result = await fixture.Provider.GetLyrics(new Track { Title = "Singer - Hello (Official Video)", Artist = "Some Label", Duration = 300 },
            search: search, ct: TestContext.Current.CancellationToken);
        // The closest in length of the two with the right artist; the other singer's exact length counts against him.
        Assert.Equal(LyricsRef.Netease(2), result?.Ref);
        Assert.InRange(search.BestScore!.Value, 7, 8.5);
    }

    [Fact]
    public async Task ChooseLyricsScoresAVideoAgainstEachReading()
    {
        // Read "Title / Artist" first, so the right song only matches the other reading.
        using var fixture = Catalogue((1, "演员", "薛之谦", 261));
        var video = new Track { Title = "薛之謙 / 演員【歌詞】", Artist = "HISMUSICS", Duration = 261 };
        var songs = Browser().Songs(video);
        Assert.Equal(("薛之謙", "演員"), (songs[0].Title, songs[0].Artist));
        var found = await fixture.Provider.Candidates("演员 薛之谦", songs, [LyricsSource.Netease], TestContext.Current.CancellationToken);
        Assert.True(found[0].Score >= 7);
        // Any other player's song is scored as it is.
        Assert.Equal([video], new LyricsSearch(false).Songs(video));
    }

    [Theory]
    // A music service in the browser reports the song and its artist.
    [InlineData("Bohemian Rhapsody - Remastered 2011", "Queen", 355, "Bohemian Rhapsody", "Queen", 354)]
    [InlineData("911 / Mr. Lonely", "Tyler, The Creator", 255, "911 / Mr. Lonely", "Tyler, The Creator", 255)]
    public async Task WholeTitleByTheChannelIsFoundAsBefore(string title, string channel, double seconds, string song, string artist, double length)
    {
        using var fixture = Catalogue((1, song, artist, length));
        var track = new Track { Title = title, Artist = channel, Duration = seconds };
        Assert.Equal(LyricsRef.Netease(1), (await fixture.Provider.GetLyrics(track, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Theory]
    // A note that names no other recording, and the same note on both sides.
    [InlineData("Singer - Hello (Lyric Version)", "Hello (Album Version)")]
    [InlineData("歌手 - 你好 (官方完整版)", "你好")]
    [InlineData("Singer - Hello (Official Video)", "Hello (2011 Remaster)")]
    [InlineData("Singer - Hello (Remake Ver.)", "Hello (Remake Ver.)")]
    // The same take said two ways.
    [InlineData("Singer - Hello (Acoustic)", "Hello (Acoustic Version)")]
    // A note after a second " - ".
    [InlineData("Avicii - Levels - Radio Edit", "Levels")]
    // The title in another script, either way round, and a guest.
    [InlineData("BTS - Spring Day (Official MV)", "봄날 (Spring Day)")]
    [InlineData("YOASOBI - 夜に駆ける", "夜に駆ける (向夜晚奔去)")]
    [InlineData("Singer - 晴天 Sunny Day", "晴天 (Sunny Day)")]
    [InlineData("Singer - Hello (Official Video)", "Hello (feat. Guest)")]
    // Plain words beside Chinese ones, and one the video's own title was cleaned of.
    [InlineData("周杰倫 - 晴天 (官方MV版)", "晴天")]
    [InlineData("Singer - Hello (Official Visualizer Version)", "Hello")]
    public async Task AVersionNoteThatIsNoOtherRecordingStillConfirms(string title, string song)
    {
        using var fixture = Catalogue((1, song, title.Split(" - ")[0], 200));
        var track = new Track { Title = title, Artist = "Some Label", Duration = 260 };
        Assert.Equal(LyricsRef.Netease(1), (await fixture.Provider.GetLyrics(track, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Fact]
    public async Task AVideoWithoutVocalsIsNotLookedUpAndShowsNothingSavedBefore()
    {
        int requests = 0;
        using var fixture = new Fixture(request => { if (request.RequestUri!.Host.Contains("163.com") || request.RequestUri.Host.Contains("qq.com") || request.RequestUri.Host.Contains("lrclib")) requests++; return Response("{}"); });
        var video = new Track { Title = "Adele - Hello (Karaoke Version)", Artist = "Sing King", Duration = 295 };
        // Saved by a version that still looked such videos up.
        File.WriteAllText(Path.Combine(fixture.Dir, LyricsProvider.CacheKey(video) + ".json"),
            JsonSerializer.Serialize(new RawLyrics { Source = "NetEase", Lrc = "[00:01.00]Hello", Ref = LyricsRef.Netease(1), MatchScore = 8, TitleMatched = true }));
        Assert.Null(await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken));
        Assert.Equal(0, requests);
        // Choose lyrics still has its readings to score against, and a pick is shown.
        Assert.NotEmpty(Browser().Songs(video));
        Assert.Empty(Browser().Readings(video));
        Assert.True(Browser().NoVocals(video));
        // A music player's title is the song's own.
        Assert.False(new LyricsSearch(true).NoVocals(video));
    }

    [Fact]
    public async Task ARadioEditIsANoteOnTheTitle()
    {
        // As a music service's page reports it; a tribute act is named after the song.
        using var fixture = Catalogue((1, "Levels (Radio Edit)", "Levels", 331), (2, "Levels", "Avicii", 200));
        var track = new Track { Title = "Levels - Radio Edit", Artist = "Avicii", Duration = 199 };
        Assert.Equal(LyricsRef.Netease(2), (await fixture.Provider.GetLyrics(track, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Fact]
    public async Task AQqResultWithAnEmptyTitleKeepsItsName()
    {
        using var fixture = new Fixture(request => Response(request.RequestUri!.Host == "u.y.qq.com"
            ? """{"req":{"data":{"body":{"song":{"list":[{"mid":"ko","id":2,"name":"STAY","title":"","singer":[{"name":"BLACKPINK"}],"interval":230}]}}}}}"""
            : "{}"));
        var found = await fixture.Provider.QqCandidates("STAY BLACKPINK", new Track { Title = "STAY", Artist = "BLACKPINK", Duration = 230 }, TestContext.Current.CancellationToken);
        Assert.Equal("STAY", Assert.Single(found).Title);
    }

    [Fact]
    public async Task TheCantoneseCopyComesBeforeTheOneListedFirst()
    {
        using var fixture = new Fixture(request => Response(request.RequestUri!.Host == "u.y.qq.com"
            ? """{"req":{"data":{"body":{"song":{"list":[{"mid":"zh","id":1,"name":"天空没有极限","singer":[{"name":"G.E.M. 邓紫棋"}],"interval":279},{"mid":"yue","id":2,"name":"天空没有极限","title":"天空没有极限 (粤)","singer":[{"name":"G.E.M. 邓紫棋"}],"interval":279}]}}}}}"""
            : "{}"));
        var found = await fixture.Provider.QqCandidates("天空没有极限 G.E.M.邓紫棋", new Track { Title = "天空没有极限 (粤)", Artist = "G.E.M.邓紫棋", Duration = 279 }, TestContext.Current.CancellationToken);
        Assert.Equal(["yue", "zh"], found.Select(c => c.Id.Id));
        Assert.True(found[0].Score >= 7 && found[1].Score < 7);
    }

    [Fact]
    public async Task QqResultsAreTitledWithTheirVersion()
    {
        using var fixture = new Fixture(request => Response(request.RequestUri!.Host == "u.y.qq.com"
            ? """{"req":{"data":{"body":{"song":{"list":[{"mid":"ja","id":1,"name":"STAY","title":"STAY (Japanese Ver.)","singer":[{"name":"BLACKPINK"}],"interval":231},{"mid":"ko","id":2,"name":"STAY","singer":[{"name":"BLACKPINK"}],"interval":230}]}}}}}"""
            : "{}"));
        var found = await fixture.Provider.QqCandidates("STAY BLACKPINK", new Track { Title = "STAY", Artist = "BLACKPINK", Duration = 230 }, TestContext.Current.CancellationToken);
        Assert.Equal(["ko", "ja"], found.Select(c => c.Id.Id));
        Assert.Equal("STAY (Japanese Ver.)", found[1].Title);
        Assert.True(found[1].Score < 3);
    }

    [Theory]
    // Talk about the song, as long as the song or a little longer.
    [InlineData("Tate McRae \"Greedy\" Official Lyrics & Meaning | Genius Verified", "Genius", 218, "Greedy", "Tate McRae", 132)]
    [InlineData("Coldplay - Fix You (Funeral Speech)", "BBC", 360, "Fix You", "Coldplay", 365)]
    // A bracketed note, not the title.
    [InlineData("Taylor Swift - Tour Diary (Paris)", "Taylor Swift", 300, "Paris", "Taylor Swift", 196)]
    // A Short of a whole song.
    [InlineData("Adele - Hello", "Adele", 25, "Hello", "Adele", 295)]
    // A version the video names and the result doesn't, even where the reading cut it away.
    [InlineData("Singer - Hello (Slowed + Reverb)", "Some Label", 300, "Hello", "Singer", 200)]
    [InlineData("LiSA - 炎 / Off Vocal", "Some Label", 280, "炎", "LiSA", 274)]
    [InlineData("YOASOBI「アイドル」English Ver.", "Some Label", 230, "アイドル", "YOASOBI", 213)]
    [InlineData("Billie Eilish - lovely ft. Khalid (Instrumental)", "Some Label", 230, "lovely", "Billie Eilish, Khalid", 200)]
    [InlineData("Chandelier - Sia - Violin Cover by Eduard Freixa", "Eduard Freixa", 228, "Chandelier", "Sia", 216)]
    [InlineData("Ed Sheeran - Perfect - Fingerstyle Guitar Cover", "Andrew Foy", 263, "Perfect", "Ed Sheeran", 263)]
    // A substring of a name.
    [InlineData("GTA V - Story", "Some Channel", 230, "Story", "V", 225)]
    // A cover at the video's very length: the cover's singer is credited first. And a name that only starts like the artist's.
    [InlineData("BTS (방탄소년단) - FAKE LOVE (Lyrics)", "Jaeguchi", 249, "FAKE LOVE", "Ysabelle Cuevas, BTS", 249)]
    [InlineData("V - Love Me Again (Official MV)", "HYBE LABELS", 220, "Love Me Again", "Victor, V", 190)]
    // Some other version: of a kind with no name here, beside a tie-in, or a note of its own.
    [InlineData("Singer - Hello (Remake Ver.)", "Some Label", 260, "Hello (Gospel Version)", "Singer", 200)]
    [InlineData("周深 - 大鱼 (官方MV)", "Some Channel", 315, "大鱼 (电影《大鱼海棠》主题曲 网友改编)", "周深", 280)]
    [InlineData("Singer - Hello (Official Video)", "Some Label", 260, "Hello [Re-born]", "Singer", 200)]
    // The version after a dash inside the note, a Latin word beside Chinese ones, and another track naming the song.
    [InlineData("Singer - Hello (Official Video)", "Some Label", 260, "Hello (Official Audio - Brazilian Version)", "Singer", 200)]
    [InlineData("Alan Walker - Faded", "Alan Walker", 212, "Faded (抖音DJ)", "Alan Walker", 220)]
    [InlineData("Taylor Swift - Lover (Official Music Video)", "Taylor Swift", 238, "Commentary (Lover)", "Taylor Swift", 150)]
    // Another language's version, as QQ Music marks it.
    [InlineData("BLACKPINK - STAY (Lyrics)", "Some Channel", 230, "STAY (日语)", "BLACKPINK", 231)]
    public async Task NotTheSongFindsNothing(string title, string channel, double seconds, string song, string artist, double length)
    {
        using var fixture = Catalogue((1, song, artist, length));
        var track = new Track { Title = title, Artist = channel, Duration = seconds };
        Assert.Null(await fixture.Provider.GetLyrics(track, search: Browser(), ct: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheWordCheckSearchesTheReadingThatFoundTheLyrics()
    {
        var queries = new ConcurrentQueue<string>();
        using var fixture = new Fixture(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host == "u.y.qq.com")
                queries.Enqueue(System.Text.Json.Nodes.JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!["req"]!["param"]!["query"]!.GetValue<string>());
            return Response(uri.AbsolutePath.Contains("cloudsearch") && uri.Query.Contains("type=1&")
                    ? """{"result":{"songs":[{"id":1,"name":"演员","ar":[{"name":"薛之谦"}],"dt":261000}]}}"""
                : uri.AbsolutePath.Contains("lyric/v1") ? NeteaseLyrics : "{}");
        });
        var video = new Track { Title = "薛之謙 / 演員【歌詞】", Artist = "HISMUSICS", Duration = 261 };
        Assert.NotNull(await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken));
        var file = Path.Combine(fixture.Dir, LyricsProvider.CacheKey(video) + ".json");
        // Found by the third reading ("演員" by 薛之謙), which the cache remembers.
        Assert.Equal(2, JsonSerializer.Deserialize<RawLyrics>(File.ReadAllText(file))!.Reading);
        Fixture.Age(file, 2);
        queries.Clear();
        Assert.NotNull(await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken));
        Assert.Contains("演員 薛之謙", queries);
        Assert.DoesNotContain("薛之謙 演員", queries);
    }

    [Fact]
    public async Task EveryBrowserLookupRecordsItsReadingAndOthersDont()
    {
        using var fixture = Catalogue((1, "Hello", "Singer", 200));
        var video = new Track { Title = "Singer - Hello (Official Video)", Artist = "Some Label", Duration = 210 };
        Assert.NotNull(await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken));
        Assert.Equal(0, JsonSerializer.Deserialize<RawLyrics>(File.ReadAllText(Path.Combine(fixture.Dir, LyricsProvider.CacheKey(video) + ".json")))!.Reading);
        var song = new Track { Title = "Hello", Artist = "Singer", Duration = 200 };
        Assert.NotNull(await fixture.Provider.GetLyrics(song, search: new LyricsSearch(true), ct: TestContext.Current.CancellationToken));
        Assert.DoesNotContain("reading", File.ReadAllText(Path.Combine(fixture.Dir, LyricsProvider.CacheKey(song) + ".json")));
    }

    [Fact]
    public async Task LyricsSavedWithoutAReadingAreCheckedAsTheWholeTitle()
    {
        var queries = new ConcurrentQueue<string>();
        using var fixture = new Fixture(request =>
        {
            if (request.RequestUri!.Host == "u.y.qq.com")
                queries.Enqueue(System.Text.Json.Nodes.JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!["req"]!["param"]!["query"]!.GetValue<string>());
            return Response("{}");
        });
        // Saved before readings: line-timed NetEase lyrics, due for the word check.
        var video = new Track { Title = "Singer - Hello (Official Video)", Artist = "Some Label", Duration = 210 };
        Fixture.Age(fixture.Seed(video, 8.5, true), 2);
        Assert.NotNull(await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken));
        Assert.Contains("Singer - Hello Some Label", queries);
        Assert.DoesNotContain("Hello Singer", queries);
    }

    [Theory]
    // The channel's name, cleaned, is still the artist.
    [InlineData("Anti-Hero", "TaylorSwiftVEVO", "Anti-Hero", "Taylor Swift")]
    [InlineData("晴天", "周杰倫 Jay Chou", "晴天", "周杰伦")]
    public async Task TheChannelsArtistStillCounts(string title, string channel, string song, string artist)
    {
        using var fixture = Catalogue((1, song, artist, 200));
        var video = new Track { Title = title, Artist = channel, Duration = 200 };
        Assert.Equal(LyricsRef.Netease(1), (await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Fact]
    public async Task AParodyFindsItsOwnLyrics()
    {
        using var fixture = Catalogue((1, "Anaconda", "Nicki Minaj", 260), (2, "Nicki Minaj - \"Anaconda\" PARODY", "Bart Baker", 249));
        var video = new Track { Title = "Nicki Minaj - \"Anaconda\" PARODY", Artist = "Bart Baker", Duration = 249 };
        Assert.Equal(LyricsRef.Netease(2), (await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Theory]
    [InlineData("G.E.M. 鄧紫棋 - 天空沒有極限 (粵) Official MV")]
    // 【】 round a language is a note on the song, not its title.
    [InlineData("G.E.M. 鄧紫棋 - 天空沒有極限【粵】")]
    [InlineData("G.E.M. 鄧紫棋 - 天空沒有極限【粵語】")]
    public async Task ACantoneseVideoFindsTheCantoneseCopy(string title)
    {
        using var fixture = Catalogue((1, "天空没有极限", "G.E.M.邓紫棋", 279), (2, "天空没有极限 (粤)", "G.E.M.邓紫棋", 279));
        var video = new Track { Title = title, Artist = "Lyric Ch", Duration = 279 };
        Assert.Equal(LyricsRef.Netease(2), (await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Fact]
    public async Task TheSameKindOfTakeStillConfirms()
    {
        using var fixture = Catalogue((1, "Hello (Live)", "Singer", 250), (2, "Hello (Remix)", "Singer", 290));
        var video = new Track { Title = "Singer - Hello (Live)", Artist = "Some Label", Duration = 300 };
        Assert.Equal(LyricsRef.Netease(1), (await fixture.Provider.GetLyrics(video, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Fact]
    public async Task AClipIsNotTheSong()
    {
        // Under half the video's length.
        using var fixture = Catalogue((1, "Hello", "Singer", 112));
        var track = new Track { Title = "Singer - Hello (Official Video)", Artist = "Some Label", Duration = 318 };
        Assert.Null(await fixture.Provider.GetLyrics(track, search: Browser(), ct: TestContext.Current.CancellationToken));
        using var both = Catalogue((1, "Hello", "Singer", 112), (2, "Hello", "Singer", 270));
        Assert.Equal(LyricsRef.Netease(2), (await both.Provider.GetLyrics(track, search: Browser(), ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Fact]
    public async Task OnlyTheChannelNamingTheArtistNeedsTheLengthToo()
    {
        using var fixture = Catalogue((1, "Hello", "Singer", 200));
        // The same title and artist, but the artist is only the channel's name: as before, a different length is too little.
        Assert.Null(await fixture.Provider.GetLyrics(new Track { Title = "Hello", Artist = "Singer - Topic", Duration = 300 },
            search: Browser(), ct: TestContext.Current.CancellationToken));
    }

    static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body) };

    sealed class Fixture : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "lyricod-provider-tests", Guid.NewGuid().ToString());
        public string Dir => _dir;
        readonly StubHandler _handler;
        public LyricsProvider Provider { get; }
        public Fixture(Func<HttpRequestMessage, HttpResponseMessage> respond)
        {
            // The AMLL database's index is fetched on the side, whenever a lookup gets as far as it: these tests
            // are about the other sources (see AmllProviderTests).
            _handler = new StubHandler(request => request.RequestUri!.Host is "raw.githubusercontent.com" or "cdn.jsdelivr.net" or "amll-ttml-db.gbclstudio.cn"
                ? new HttpResponseMessage(HttpStatusCode.NotFound) : respond(request));
            Provider = new LyricsProvider(_dir, "test", _handler);
        }
        public string Seed(Track track, double? score = null, bool? titleMatched = null)
        {
            var file = Path.Combine(_dir, LyricsProvider.CacheKey(track) + ".json");
            File.WriteAllText(file, JsonSerializer.Serialize(new RawLyrics
            {
                Source = "NetEase", Lrc = "[00:01.00]Hello", Ref = LyricsRef.Netease(7), MatchScore = score, TitleMatched = titleMatched,
            }));
            return file;
        }
        /// <summary>Saved <paramref name="days"/> ago, as far as the once-a-day word check is concerned.</summary>
        public static void Age(string file, double days) => File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-days));
        public void Dispose() { _handler.Dispose(); Directory.Delete(_dir, recursive: true); }
    }
}
