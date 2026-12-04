using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Lyricod.Core.Tests;

public class AmllProviderTests
{
    const string Raw = "raw.githubusercontent.com", JsDelivr = "cdn.jsdelivr.net", Mirror = "amll-ttml-db.gbclstudio.cn";
    const string HelloFile = "1738316512675-42143735-bd929d58.ttml";
    // A line from a database file, trimmed.
    const string HelloTtml = """<tt xmlns="http://www.w3.org/ns/ttml" xmlns:itunes="http://music.apple.com/lyric-ttml-internal" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" itunes:timing="Word" xml:lang="en"><head><metadata><ttm:agent type="person" xml:id="v1"/></metadata></head><body dur="3:36.863"><div begin="34.025" end="3:36.863"><p begin="34.025" end="39.755" itunes:key="L1" ttm:agent="v1"><span begin="34.025" end="34.545">About</span> <span begin="34.545" end="35.215">time</span><span ttm:role="x-translation" xml:lang="zh-Hans">是时候</span></p></div></body></tt>""";

    static string Row(string file, string title, string artist, string album = "Album", string[]? qq = null, string? ncm = null) =>
        JsonSerializer.Serialize(new
        {
            metadata = new List<object[]>
            {
                new object[] { "album", new[] { album } }, new object[] { "artists", new[] { artist } }, new object[] { "musicName", new[] { title } },
            }.Concat(ncm == null ? [] : [new object[] { "ncmMusicId", new[] { ncm } }]).Concat(qq == null ? [] : [new object[] { "qqMusicId", qq }]),
            rawLyricFile = file,
        });

    static readonly string Index = string.Join("\n", Row(HelloFile, "Hello", "Singer", qq: ["0044Ostx3eJu5L", "107509954"], ncm: "16435051"),
        Row("1700000000000-1-aaaaaaaa.ttml", "Hello (Live)", "Singer"), Row("1700000000001-1-bbbbbbbb.ttml", "Elsewhere", "Somebody"),
        Row("1700000000002-1-cccccccc.ttml", "Encore (Live)", "Singer"), Row("1700000000003-1-dddddddd.ttml", "Ask (Reprise)", "Singer"),
        Row("1700000000004-1-eeeeeeee.ttml", "Style (Our Version)", "Singer"), Row("1700000000005-1-ffffffff.ttml", "Tune(EN Ver.)", "Singer"),
        Row("1700000000006-1-gggggggg.ttml", "Life", "Ari")) + "\n";

    const string NeteaseSong = """{"result":{"songs":[{"id":7,"name":"Hello","ar":[{"name":"Singer"}],"dt":120000}]}}""";
    const string NeteaseLyrics = """{"lrc":{"lyric":"[00:01.00]Hello from NetEase"}}""";

    static HttpResponseMessage Text(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body) };

    /// <summary>
    /// The database on its first host; NetEase has Hello too when <paramref name="others"/>, else the
    /// other sources have nothing, or what <paramref name="found"/> answers. Requests are logged. The
    /// index is already on disk unless <paramref name="saved"/> is false.
    /// </summary>
    sealed class Fixture : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "lyricod-amll-tests", Guid.NewGuid().ToString());
        public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();
        public LyricsProvider Provider { get; }
        readonly StubHandler _handler;

        public Fixture(Func<HttpRequestMessage, HttpResponseMessage?>? amll = null, string ttml = HelloTtml, bool saved = true, bool others = false, Func<Uri, string?>? found = null)
        {
            var index = Index;
            _handler = new StubHandler(request =>
            {
                Requests.Enqueue(request);
                var uri = request.RequestUri!;
                if (uri.Host is Raw or JsDelivr or Mirror)
                    return amll?.Invoke(request) ?? (uri.Host != Raw ? Text("", HttpStatusCode.NotFound)
                        : uri.AbsolutePath.EndsWith("/metadata/raw-lyrics-index.jsonl") ? Text(index)
                        : uri.AbsolutePath.EndsWith("/raw-lyrics/" + HelloFile) ? Text(ttml) : Text("404: Not Found", HttpStatusCode.NotFound));
                return Text(found?.Invoke(uri) ?? (!others ? "{}" : uri.AbsolutePath.Contains("cloudsearch") && uri.Query.Contains("type=1&") ? NeteaseSong
                    : uri.AbsolutePath.Contains("lyric/v1") ? NeteaseLyrics : "{}"));
            });
            Provider = new LyricsProvider(Dir, "test", _handler);
            if (saved) SaveIndex(Index, hoursAgo: 1);
        }

        public string IndexFile => Path.Combine(Dir, "amll", "raw-lyrics-index.jsonl");

        /// <summary>An index saved <paramref name="hoursAgo"/>.</summary>
        public void SaveIndex(string text, double hoursAgo, string? etag = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(IndexFile)!);
            File.WriteAllText(IndexFile, text);
            File.SetLastWriteTimeUtc(IndexFile, DateTime.UtcNow.AddHours(-hoursAgo));
            if (etag != null) File.WriteAllText(Path.Combine(Dir, "amll", "raw-lyrics-index.etag"), etag);
        }

        public string CacheFile => Directory.GetFiles(Dir, "*.json").Single();
        public int AmllRequests => Requests.Count(r => r.RequestUri!.Host is Raw or JsDelivr or Mirror);
        public void Dispose() { _handler.Dispose(); Directory.Delete(Dir, recursive: true); }
    }

    static Track Hello => new() { Title = "Hello", Artist = "Singer", Duration = 120 };

    [Fact]
    public void TheNewestUploadOfASongWins()
    {
        var index = LyricsProvider.ParseAmllIndex(string.Join("\n",
            Row("999-5-zzzzzzzz.ttml", "Song", "A", ncm: "1", qq: ["q1"]),
            // Newer by its number, not as text.
            Row("1000-5-aaaaaaab.ttml", "Song (Remake)", "A", ncm: "2"),
            Row("1000-4-zzzzzzzz.ttml", "Song (Old take)", "A", ncm: "2"),
            Row("1-1-x.ttml", "Other", "B", ncm: "3"),
            // Copied another song's id: that song stays for the id it still holds alone.
            Row("1000-5-aaaaaaaa.ttml", "Another song", "A", qq: ["q1"]),
            Row("2-2-y.ttml", "No ids", "C"),
            "not json", """{"metadata":[]}"""));
        Assert.Equal(["999-5-zzzzzzzz.ttml", "1000-5-aaaaaaab.ttml", "1-1-x.ttml", "1000-5-aaaaaaaa.ttml", "2-2-y.ttml"], index.Select(e => e.File));
    }

    [Fact]
    public async Task OfTwoUploadsThatShareNoIdTheNewerIsTaken()
    {
        using var fixture = new Fixture(request => request.RequestUri!.AbsolutePath.Contains("/raw-lyrics/") ? Text(HelloTtml) : null);
        fixture.SaveIndex(string.Join("\n", Row("1000-1-aaaaaaaa.ttml", "Hello", "Singer"), Row("2000-1-aaaaaaaa.ttml", "Hello", "Singer")) + "\n", hoursAgo: 1);
        Assert.Equal("AMLL TTML DB", (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Source);
        Assert.EndsWith("/raw-lyrics/2000-1-aaaaaaaa.ttml", fixture.Requests.Last(r => r.RequestUri!.AbsolutePath.Contains("/raw-lyrics/")).RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task AnEditionAfterAnEnDashIsFoundInTheIndex()
    {
        const string title = "Hello – Radio Edit";
        using var fixture = new Fixture();
        fixture.SaveIndex(Row(HelloFile, title, "Singer") + "\n", hoursAgo: 1);
        var lyrics = await fixture.Provider.GetLyrics(Hello with { Title = title }, ct: TestContext.Current.CancellationToken);
        Assert.Equal(new LyricsRef(LyricsSource.Amll, HelloFile), lyrics?.Ref);
    }

    [Fact]
    public async Task TheOtherSourcesComeFirst()
    {
        using var fixture = new Fixture(others: true);
        Assert.Equal("NetEase", (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Source);
        // The database's copy is looked at for its word timing, and has other words.
        Assert.Single(fixture.Requests, r => r.RequestUri!.AbsolutePath.Contains("/raw-lyrics/"));
    }

    /// <summary>LRCLIB having Hello with these lyrics; by default the database's line, timed by line.</summary>
    static Func<Uri, string?> Lrclib(string lyrics = "\"syncedLyrics\":\"[00:34.00]About time\"") => uri =>
        uri.Host == "lrclib.net" && uri.AbsolutePath == "/api/get" ? "{\"id\":9,\"trackName\":\"Hello\",\"artistName\":\"Singer\",\"duration\":120," + lyrics + "}" : null;

    static Func<Uri, string?> Netease(string lyrics) => uri =>
        uri.AbsolutePath.Contains("cloudsearch") && uri.Query.Contains("type=1&") ? NeteaseSong : uri.AbsolutePath.Contains("lyric/v1") ? lyrics : null;

    [Theory]
    [InlineData("netease")]
    [InlineData("lrclib")]
    public async Task LineTimedLyricsFromElsewhereGetTheDatabasesWordTiming(string source)
    {
        using var fixture = new Fixture(found: source == "lrclib" ? Lrclib() : Netease("""{"lrc":{"lyric":"[00:34.00]About time"}}"""));
        var lyrics = await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken);
        Assert.Equal(new LyricsRef(LyricsSource.Amll, HelloFile), lyrics?.Ref);
        Assert.True(lyrics!.IsWordSynced);
        // Accepted as the lyrics it replaces were: by title, artist and length.
        Assert.Equal(8.5, lyrics.MatchScore);
        int before = fixture.Requests.Count;
        Assert.Equal(lyrics.Ref, (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Ref);
        Assert.Equal(before, fixture.Requests.Count);
    }

    [Fact]
    public async Task UntimedLyricsInABrowserGetTheDatabasesCopy()
    {
        // The channel alone names the singer, and the index has no length: the database isn't sure enough by itself.
        var video = Hello with { Artist = "Singer - Topic" };
        using var fixture = new Fixture(found: Lrclib("\"plainLyrics\":\"About time\""));
        var lyrics = await fixture.Provider.GetLyrics(video, search: new LyricsSearch(false, isBrowser: true), ct: TestContext.Current.CancellationToken);
        Assert.Equal(new LyricsRef(LyricsSource.Amll, HelloFile), lyrics?.Ref);
        Assert.Equal(8.5, lyrics!.MatchScore);
        int before = fixture.Requests.Count;
        Assert.True((await fixture.Provider.GetLyrics(video, search: new LyricsSearch(false, isBrowser: true), ct: TestContext.Current.CancellationToken))?.IsWordSynced);
        Assert.Equal(before, fixture.Requests.Count);
    }

    [Theory]
    [InlineData("[00:10.00]About time", 120)] // the same words sung at another time: another recording
    [InlineData("[00:34.00]Another song altogether", 120)]
    [InlineData("[00:34.00]About time", 30)] // the song ends before the database's line starts: a shorter cut
    public async Task ADatabaseCopyOfOtherLyricsIsNotUsed(string lrc, double length)
    {
        using var fixture = new Fixture(found: Lrclib($"\"syncedLyrics\":\"{lrc}\""));
        Assert.Equal("LRCLIB", (await fixture.Provider.GetLyrics(Hello with { Duration = length }, ct: TestContext.Current.CancellationToken))?.Source);
        Assert.Contains(fixture.Requests, r => r.RequestUri!.AbsolutePath.Contains("/raw-lyrics/"));
    }

    [Fact]
    public async Task UntimedLyricsTakeADatabaseCopyTimedOnlyByLine()
    {
        const string lines = """<tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" xmlns:itunes="http://music.apple.com/lyric-ttml-internal"><head><metadata xmlns=""><ttm:agent type="person" xml:id="v1"/></metadata></head><body dur="01:40.000"><div xmlns="" begin="00:34.000" end="00:39.000"><p begin="00:34.000" end="00:39.000" ttm:agent="v1" itunes:key="L1">About time</p></div></body></tt>""";
        var video = Hello with { Artist = "Singer - Topic" };
        using var fixture = new Fixture(ttml: lines, found: Lrclib("\"plainLyrics\":\"About time\""));
        var lyrics = await fixture.Provider.GetLyrics(video, search: new LyricsSearch(false, isBrowser: true), ct: TestContext.Current.CancellationToken);
        Assert.Equal(new LyricsRef(LyricsSource.Amll, HelloFile), lyrics?.Ref);
        Assert.True(lyrics!.IsSynced);
        Assert.False(lyrics.IsWordSynced);
        // Line-timed lyrics keep theirs: the database's are no better.
        using var timed = new Fixture(ttml: lines, found: Lrclib());
        Assert.Equal("LRCLIB", (await timed.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Source);
    }

    [Theory]
    [InlineData(true, "AMLL TTML DB")]
    [InlineData(false, "NetEase")]
    public async Task ATranslationIsNotGivenUpForWordTiming(bool translated, string source)
    {
        var ttml = translated ? HelloTtml : HelloTtml.Replace("""<span ttm:role="x-translation" xml:lang="zh-Hans">是时候</span>""", "");
        using var fixture = new Fixture(ttml: ttml, found: Netease("""{"lrc":{"lyric":"[00:34.00]About time"},"tlyric":{"lyric":"[00:34.00]是时候"}}"""));
        var lyrics = await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken);
        Assert.Equal(source, lyrics?.Source);
        Assert.Equal("是时候", lyrics!.Lines[0].Translation);
    }

    [Fact]
    public async Task SavedLyricsAreCheckedAgainstTheDatabaseOnceADay()
    {
        bool uploaded = false;
        using var fixture = new Fixture(request => !uploaded && request.RequestUri!.AbsolutePath.Contains("/raw-lyrics/") ? Text("", HttpStatusCode.NotFound) : null, found: Lrclib());
        Assert.Equal("LRCLIB", (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Source);
        int before = fixture.Requests.Count, shown = 0;
        Assert.Equal("LRCLIB", (await fixture.Provider.GetLyrics(Hello, onCached: _ => shown++, ct: TestContext.Current.CancellationToken))?.Source);
        Assert.Equal((before, 0), (fixture.Requests.Count, shown));
        // A day on the database is asked, has no copy to give, and is left alone until the next day.
        File.SetLastWriteTimeUtc(fixture.CacheFile, DateTime.UtcNow.AddHours(-25));
        Assert.Equal("LRCLIB", (await fixture.Provider.GetLyrics(Hello, onCached: _ => shown++, ct: TestContext.Current.CancellationToken))?.Source);
        Assert.True(fixture.Requests.Count > before);
        before = fixture.Requests.Count;
        Assert.Equal("LRCLIB", (await fixture.Provider.GetLyrics(Hello, onCached: _ => shown++, ct: TestContext.Current.CancellationToken))?.Source);
        Assert.Equal((before, 1), (fixture.Requests.Count, shown));
        uploaded = true;
        File.SetLastWriteTimeUtc(fixture.CacheFile, DateTime.UtcNow.AddHours(-25));
        var lyrics = await fixture.Provider.GetLyrics(Hello, onCached: _ => shown++, ct: TestContext.Current.CancellationToken);
        Assert.Equal(new LyricsRef(LyricsSource.Amll, HelloFile), lyrics?.Ref);
        // The saved lyrics showed each time the database was asked.
        Assert.Equal(2, shown);
        Assert.Equal(lyrics!.Ref, (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Ref);
    }

    [Fact]
    public async Task SavedLyricsOfASongTheDatabaseLacksAskNobody()
    {
        using var fixture = new Fixture(found: Lrclib());
        fixture.SaveIndex(Row("1700000000001-1-bbbbbbbb.ttml", "Elsewhere", "Singer") + "\n", hoursAgo: 1);
        Assert.Equal("LRCLIB", (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Source);
        File.SetLastWriteTimeUtc(fixture.CacheFile, DateTime.UtcNow.AddHours(-25));
        int before = fixture.Requests.Count, shown = 0;
        Assert.Equal("LRCLIB", (await fixture.Provider.GetLyrics(Hello, onCached: _ => shown++, ct: TestContext.Current.CancellationToken))?.Source);
        Assert.Equal((before, 0), (fixture.Requests.Count, shown));
    }

    [Fact]
    public async Task LyricsChosenByHandStay()
    {
        using var fixture = new Fixture(found: uri => uri.Host == "lrclib.net" && uri.AbsolutePath == "/api/get/9"
            ? """{"id":9,"trackName":"Hello","artistName":"Singer","duration":120,"syncedLyrics":"[00:34.00]About time"}""" : null);
        var pin = new LyricsRef(LyricsSource.Lrclib, "9");
        Assert.Equal(pin, (await fixture.Provider.GetLyrics(Hello, pinned: pin, ct: TestContext.Current.CancellationToken))?.Ref);
        File.SetLastWriteTimeUtc(fixture.CacheFile, DateTime.UtcNow.AddHours(-25));
        Assert.Equal(pin, (await fixture.Provider.GetLyrics(Hello, pinned: pin, ct: TestContext.Current.CancellationToken))?.Ref);
        Assert.Equal(0, fixture.AmllRequests);
    }

    static Lyrics Copy(bool timed, params (double Start, string Text)[] lines) =>
        new([.. lines.Select(l => new LyricLine { Start = l.Start, Text = l.Text })], "test", timed);

    [Fact]
    public void TheSameLyricsAreToldByTheirTextAndWhereTheirLinesStart()
    {
        var words = Copy(true, (10, "Sing me a song of a lass that is gone"), (15, "Say, could that lass be I?"), (20, "Merry of soul she sailed on a day"), (25, "Over the sea to Skye"));
        // Lines broken elsewhere, capitals and punctuation don't matter; an upload timed a little late is the same recording.
        Assert.True(LyricsProvider.SameLyrics(Copy(true, (10.3, "Sing me a song"), (12, "of a lass that is gone"), (15.2, "say could that lass be I"), (20.4, "Merry of soul"), (22, "she sailed on a day"), (25.1, "over the sea to Skye")), words));
        Assert.True(LyricsProvider.SameLyrics(Copy(false, (0, "Sing me a song of a lass that is gone"), (0, "Say, could that lass be I?"), (0, "Merry of soul she sailed on a day"), (0, "Over the sea to Skye")), words));
        // A line of three characters in one copy is the start of a longer one in the other.
        Assert.True(LyricsProvider.SameLyrics(Copy(true, (10, "阳光下"), (12, "的泡沫"), (15, "是彩色的"), (20, "就像被"), (22, "骗的我")), Copy(true, (10, "阳光下的泡沫"), (15, "是彩色的"), (20, "就像被骗的我"))));
        // The same words sung later: a live take, another master.
        Assert.False(LyricsProvider.SameLyrics(Copy(true, (12, "Sing me a song of a lass that is gone"), (17, "Say, could that lass be I?"), (22, "Merry of soul she sailed on a day"), (27, "Over the sea to Skye")), words));
        // A whole line later, each line starts where the one after it does in the other copy.
        Assert.False(LyricsProvider.SameLyrics(Copy(true, (15, "Sing me a song of a lass that is gone"), (20, "Say, could that lass be I?"), (25, "Merry of soul she sailed on a day"), (30, "Over the sea to Skye")), words));
        // Half the song, in either copy.
        var half = Copy(true, (10, "Sing me a song of a lass that is gone"), (15, "Say, could that lass be I?"));
        Assert.False(LyricsProvider.SameLyrics(half, words));
        Assert.False(LyricsProvider.SameLyrics(words, half));
        // Other words over the same music.
        Assert.False(LyricsProvider.SameLyrics(Copy(true, (10, "Chante-moi la chanson d'une fille partie"), (15, "Dis, serait-ce moi ?"), (20, "L'âme joyeuse elle a pris la mer"), (25, "Vers l'île de Skye")), words));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(LyricsSource.Netease, true)]
    [InlineData(null, false)] // a browser
    public async Task AnExactTitleAndArtistComeFromTheDatabaseWhenTheOthersHaveNothing(LyricsSource? player, bool musicPlayer)
    {
        using var fixture = new Fixture();
        var search = new LyricsSearch(musicPlayer, playerSource: player);
        var lyrics = await fixture.Provider.GetLyrics(Hello, search: search, ct: TestContext.Current.CancellationToken);
        Assert.Equal("AMLL TTML DB", lyrics?.Source);
        Assert.Equal(new LyricsRef(LyricsSource.Amll, HelloFile), lyrics!.Ref);
        Assert.Equal("About time", lyrics.Lines[0].Text);
        Assert.Equal("是时候", lyrics.Lines[0].Translation);
        Assert.True(lyrics.IsWordSynced);
        Assert.Equal(6, search.BestScore);
        // Saved: the next time needs nothing from anyone.
        int before = fixture.Requests.Count;
        Assert.Equal("About time", (await fixture.Provider.GetLyrics(Hello, search: new LyricsSearch(musicPlayer), ct: TestContext.Current.CancellationToken))?.Lines[0].Text);
        Assert.Equal(before, fixture.Requests.Count);
    }

    [Theory]
    [InlineData("Singer feat. Guest")]
    [InlineData("Singer ft. Guest")]
    [InlineData("Singer with Guest")]
    [InlineData("Guest × Singer")]
    [InlineData("Guest & Singer")]
    [InlineData("Singer, Guest")]
    [InlineData("Guest x Singer")]
    [InlineData("SINGER")]
    public async Task OneOfSeveralCreditedArtistsIsEnough(string artist)
    {
        using var fixture = new Fixture();
        Assert.Equal("AMLL TTML DB", (await fixture.Provider.GetLyrics(Hello with { Artist = artist }, ct: TestContext.Current.CancellationToken))?.Source);
    }

    [Theory]
    [InlineData("Hello", "Someone else")] // another singer's song of that name
    [InlineData("Hell", "Singer")] // only part of the title
    [InlineData("Hello (English Ver.)", "Singer")] // another version
    [InlineData("Hello", "")] // nothing to tell the singer by
    [InlineData("Goodbye (Live)", "Singer")] // another of the singer's live songs
    [InlineData("Encore", "Singer")] // the studio recording of a live entry
    [InlineData("Ask", "Singer")] // a reprise has other words
    [InlineData("Style", "Singer")] // a re-recording
    [InlineData("Tune", "Singer")] // a version in another language, named in a way TrackMatcher doesn't know
    [InlineData("Life", "MARiA")] // a name that only contains the entry's artist
    [InlineData("Hello", "Singers")]
    public async Task AnUnsureMatchIsNotUsed(string title, string artist)
    {
        using var fixture = new Fixture();
        Assert.Null(await fixture.Provider.GetLyrics(new Track { Title = title, Artist = artist, Duration = 120 }, ct: TestContext.Current.CancellationToken));
        Assert.DoesNotContain(fixture.Requests, r => r.RequestUri!.AbsolutePath.Contains("/raw-lyrics/"));
    }

    [Fact]
    public async Task LyricsThatOutlastTheSongAreAnotherRecording()
    {
        using var fixture = new Fixture();
        // Its only line starts at 0:34.
        Assert.Null(await fixture.Provider.GetLyrics(Hello with { Duration = 30 }, ct: TestContext.Current.CancellationToken));
        Assert.Contains(fixture.Requests, r => r.RequestUri!.AbsolutePath.Contains("/raw-lyrics/"));
    }

    [Fact]
    public async Task ASongNotInTheDatabaseCostsItNoRequest()
    {
        using var fixture = new Fixture();
        Assert.Null(await fixture.Provider.GetLyrics(new Track { Title = "Unknown", Artist = "Nobody", Duration = 120 }, ct: TestContext.Current.CancellationToken));
        Assert.Equal(0, fixture.AmllRequests);
    }

    [Fact]
    public async Task AnOldIndexIsUsedWhileItIsCheckedByItsETag()
    {
        var release = new TaskCompletionSource();
        HttpRequestMessage? check = null;
        using var fixture = new Fixture(request =>
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("raw-lyrics-index.jsonl")) return null;
            check = request;
            release.Task.Wait(TestContext.Current.CancellationToken);
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });
        fixture.SaveIndex(Index, hoursAgo: 7, etag: "W/\"abc\"");
        // The check hasn't answered, and the lyrics are found anyway.
        Assert.Equal("AMLL TTML DB", (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Source);
        release.SetResult();
        await Until(() => Task.FromResult(File.GetLastWriteTimeUtc(fixture.IndexFile) > DateTime.UtcNow.AddMinutes(-1)));
        Assert.Equal("W/\"abc\"", check!.Headers.IfNoneMatch.Single().ToString());
        Assert.Equal("gzip", check.Headers.AcceptEncoding.Single().Value);
        Assert.Equal(Index, File.ReadAllText(fixture.IndexFile));
        // Checked: not again for 6 hours.
        int before = fixture.AmllRequests;
        await fixture.Provider.AmllCandidates("Hello", Hello, TestContext.Current.CancellationToken);
        Assert.Equal(before, fixture.AmllRequests);
    }

    [Fact]
    public async Task AChangedIndexReplacesTheOldOne()
    {
        const string newer = """{"metadata":[["artists",["Singer"]],["musicName",["Brand new"]]],"rawLyricFile":"1800000000000-1-cccccccc.ttml"}""";
        using var fixture = new Fixture(request => request.RequestUri!.AbsolutePath.EndsWith("raw-lyrics-index.jsonl") ? Gzip(newer, "\"v2\"") : null);
        fixture.SaveIndex(Index, hoursAgo: 7, etag: "\"v1\"");
        await fixture.Provider.AmllCandidates("Hello", Hello, TestContext.Current.CancellationToken);
        List<LyricsCandidate> found = [];
        await Until(async () => (found = await fixture.Provider.AmllCandidates("Brand new", Hello, TestContext.Current.CancellationToken)).Count > 0);
        Assert.Equal("1800000000000-1-cccccccc.ttml", Assert.Single(found).Id.Id);
        Assert.Equal(newer, File.ReadAllText(fixture.IndexFile));
        Assert.Equal("\"v2\"", File.ReadAllText(Path.Combine(fixture.Dir, "amll", "raw-lyrics-index.etag")));
    }

    [Fact]
    public async Task WithoutAnIndexYetNothingWaitsForIt()
    {
        var release = new TaskCompletionSource();
        using var fixture = new Fixture(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("raw-lyrics-index.jsonl")) release.Task.Wait(TestContext.Current.CancellationToken);
            return null;
        }, saved: false);
        // The download hasn't answered: no AMLL lyrics or results, and no waiting.
        Assert.Null(await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken));
        var choices = await fixture.Provider.Candidates("Hello Singer", [Hello], [LyricsSource.Amll, LyricsSource.Netease], TestContext.Current.CancellationToken);
        Assert.DoesNotContain(choices, c => c.Id.Source == LyricsSource.Amll);
        // The download runs in the background: it may not have started yet.
        await Until(() => Task.FromResult(fixture.Requests.Any(r => r.RequestUri!.AbsolutePath.EndsWith("raw-lyrics-index.jsonl"))));
        Assert.Single(fixture.Requests, r => r.RequestUri!.AbsolutePath.EndsWith("raw-lyrics-index.jsonl"));
        release.SetResult();
        await Until(async () => (await fixture.Provider.AmllCandidates("Hello", Hello, TestContext.Current.CancellationToken)).Count > 0);
        Assert.Equal("AMLL TTML DB", (await fixture.Provider.GetLyrics(Hello, ignoreCache: true, ct: TestContext.Current.CancellationToken))?.Source);
    }

    [Fact]
    public async Task LyricsTimedOnlyByLineAreFineAsALastResort()
    {
        const string lines = """<tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" xmlns:itunes="http://music.apple.com/lyric-ttml-internal"><head><metadata xmlns=""><ttm:agent type="person" xml:id="v1"/></metadata></head><body dur="04:17.829"><div xmlns="" begin="00:29.811" end="04:17.829"><p begin="00:29.811" end="00:35.908" ttm:agent="v1" itunes:key="L1">我的世界 因为有你才会美</p></div></body></tt>""";
        using var fixture = new Fixture(ttml: lines);
        var lyrics = await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken);
        Assert.Equal("AMLL TTML DB", lyrics?.Source);
        Assert.False(lyrics!.IsWordSynced);
    }

    [Fact]
    public async Task HostsAreTriedInTurn()
    {
        using var fixture = new Fixture(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host == Raw) throw new HttpRequestException("blocked");
            // A page that isn't the index doesn't count.
            if (uri.Host == JsDelivr && uri.AbsolutePath.EndsWith(".jsonl")) return Text("<html>Sign in to the network</html>");
            if (uri.Host == JsDelivr) return Text(HelloTtml);
            return uri.AbsolutePath.EndsWith(".jsonl") ? Gzip(Index, null) : Text("", HttpStatusCode.NotFound);
        }, saved: false);
        await Until(async () => (await fixture.Provider.AmllCandidates("Hello", Hello, TestContext.Current.CancellationToken)).Count > 0);
        Assert.Equal("AMLL TTML DB", (await fixture.Provider.GetLyrics(Hello, ct: TestContext.Current.CancellationToken))?.Source);
        // The host that answered goes first from then on: the mirror, round to the one with the file, then that one.
        Assert.Equal([Raw, JsDelivr, Mirror, Mirror, Raw, JsDelivr],
            fixture.Requests.Select(r => r.RequestUri!).Where(u => u.Host is Raw or JsDelivr or Mirror).Select(u => u.Host));
        Assert.EndsWith("/amll-dev/amll-ttml-db@main/raw-lyrics/" + HelloFile, fixture.Requests.Last(r => r.RequestUri!.Host == JsDelivr).RequestUri!.AbsolutePath);
        await fixture.Provider.FetchAmll(HelloFile, TestContext.Current.CancellationToken);
        Assert.Equal(JsDelivr, fixture.Requests.Last().RequestUri!.Host);
        Assert.Equal(7, fixture.Requests.Count(r => r.RequestUri!.Host is Raw or JsDelivr or Mirror));
    }

    [Theory]
    [InlineData(120)]
    [InlineData(0)] // a player that gives no length: NetEase's match is no better than the database's
    public async Task ChooseLyricsListsTheDatabaseAfterEquallyGoodMatches(double length)
    {
        using var fixture = new Fixture(others: true);
        var track = Hello with { Duration = length };
        var results = await fixture.Provider.Candidates("Hello Singer", [track], [LyricsSource.Netease, LyricsSource.Qq, LyricsSource.Lrclib, LyricsSource.Amll],
            TestContext.Current.CancellationToken);
        Assert.Equal(LyricsSource.Netease, results[0].Id.Source);
        Assert.Equal(new LyricsRef(LyricsSource.Amll, HelloFile), results[1].Id);
        Assert.Contains(results, c => c.Id.Id == "1700000000000-1-aaaaaaaa.ttml" && c.Score < 6);
        Assert.DoesNotContain(results, c => c.Title == "Elsewhere");
        // A query by another name of the song or the singer alone.
        Assert.Equal("Elsewhere", Assert.Single(await fixture.Provider.AmllCandidates("somebody", Hello, TestContext.Current.CancellationToken)).Title);
        Assert.Equal(2, (await fixture.Provider.AmllCandidates("Hello", Hello, TestContext.Current.CancellationToken)).Count);
        Assert.Empty(await fixture.Provider.AmllCandidates("Goodbye Singer", Hello, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PinnedFilesAreFetchedByName()
    {
        using var fixture = new Fixture();
        var pin = new LyricsRef(LyricsSource.Amll, HelloFile);
        var other = new Track { Title = "Not in it", Artist = "Nobody" };
        Assert.Equal("About time", (await fixture.Provider.GetLyrics(other, pinned: pin, ct: TestContext.Current.CancellationToken))?.Lines[0].Text);
        int before = fixture.Requests.Count;
        Assert.Equal(pin, (await fixture.Provider.GetLyrics(other, pinned: pin, ct: TestContext.Current.CancellationToken))?.Ref);
        Assert.Equal(before, fixture.Requests.Count);
        Assert.Null(await fixture.Provider.Fetch(new LyricsRef(LyricsSource.Amll, "missing.ttml"), TestContext.Current.CancellationToken));
    }

    static HttpResponseMessage Gzip(string text, string? etag)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Fastest)) zip.Write(Encoding.UTF8.GetBytes(text));
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(buffer.ToArray()) };
        response.Content.Headers.ContentEncoding.Add("gzip");
        if (etag != null) response.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        return response;
    }

    /// <summary>Waits for the background check to show.</summary>
    static async Task Until(Func<Task<bool>> done)
    {
        for (var deadline = DateTime.UtcNow.AddSeconds(10); !await done(); await Task.Delay(20, TestContext.Current.CancellationToken))
            Assert.True(DateTime.UtcNow < deadline, "timed out");
    }
}
