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
        Assert.NotNull(await fixture.Provider.GetLyrics(track, search: search, ct: TestContext.Current.CancellationToken));
        Assert.Equal(6, search.BestScore);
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
        var raw = JsonSerializer.Deserialize<RawLyrics>(File.ReadAllText(file))!;
        Assert.Equal(8.5, raw.MatchScore);
        Assert.True(raw.TitleMatched);
        var count = requests;
        Assert.NotNull(await fixture.Provider.GetLyrics(track, search: new LyricsSearch(false), ct: TestContext.Current.CancellationToken));
        Assert.Equal(count, requests);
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

    static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body) };

    sealed class Fixture : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "lyricod-provider-tests", Guid.NewGuid().ToString());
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
