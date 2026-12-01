namespace Lyricod.Core.Tests;

/// Samples are lines from AMLL TTML DB files, trimmed.
public class TtmlParserTests
{
    const string Root = """<tt xmlns="http://www.w3.org/ns/ttml" xmlns:amll="http://www.example.com/ns/amll" xmlns:itunes="http://music.apple.com/lyric-ttml-internal" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" xmlns:tts="http://www.w3.org/ns/ttml#styling" itunes:timing="Word">""";

    static Lyrics Parse(string body, string head = "") =>
        LyricParser.ParseTtml($"""{Root}<head><metadata><ttm:agent type="person" xml:id="v1"/>{head}</metadata></head><body dur="3:36.863"><div begin="0" end="3:36.863">{body}</div></body></tt>""", "AMLL TTML DB")!;

    [Fact]
    public void WordsKeepTheSpacesBetweenThemAndSyllablesStayTogether()
    {
        var l = Parse("""<p begin="40.745" end="47.205" itunes:key="L2" ttm:agent="v1"><span begin="40.745" end="41.105">No</span> <span begin="41.105" end="41.975">sign,</span> <span begin="41.975" end="42.155">the</span> <span begin="42.155" end="42.635">roar</span><span begin="42.635" end="42.935">ing</span> <span begin="42.935" end="43.415">thun</span><span begin="43.415" end="43.645">der</span><span ttm:role="x-translation" xml:lang="zh-Hans">毫无征兆 狂啸雷霆骤然凝滞</span></p><p begin="2:22.115" end="2:27.235" itunes:key="L28" ttm:agent="v2"><span begin="2:22.115" end="2:22.515">Life</span> <span begin="2:22.515" end="2:22.695">is</span><span begin="2:22.695" end="2:22.935">n&apos;t</span></p>""");
        var line = l.Lines[0];
        Assert.Equal("No sign, the roaring thunder", line.Text);
        Assert.Equal(["No ", "sign, ", "the ", "roar", "ing ", "thun", "der"], line.Words!.Select(w => w.Text));
        Assert.Equal(40.745, line.Start, 9);
        Assert.Equal(47.205, line.End, 9);
        Assert.Equal(0.36, line.Words![0].Duration, 9);
        Assert.Equal("毫无征兆 狂啸雷霆骤然凝滞", line.Translation);
        Assert.Equal("Life isn't", l.Lines[1].Text);
        Assert.Equal(142.115, l.Lines[1].Start, 9);
        Assert.True(l.IsWordSynced);
    }

    [Fact]
    public void LinesWithoutTimedWordsKeepTheirText()
    {
        // This file resets the namespace, so its lines are in none.
        var l = LyricParser.ParseTtml("""<tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" xmlns:itunes="http://music.apple.com/lyric-ttml-internal" xmlns:amll="http://www.example.com/ns/amll"><head><metadata xmlns=""><ttm:agent type="person" xml:id="v1"/><ttm:agent type="other" xml:id="v2"/></metadata></head><body dur="04:17.829"><div xmlns="" begin="00:29.811" end="04:17.829"><p begin="00:29.811" end="00:35.908" ttm:agent="v2" itunes:key="L1">我的世界 因为有你才会美</p><p begin="00:36.370" end="00:42.197" ttm:agent="v2" itunes:key="L2">我的天空 因为有你不会黑</p></div></body></tt>""", "AMLL TTML DB")!;
        Assert.Equal(["我的世界 因为有你才会美", "我的天空 因为有你不会黑"], l.Lines.Select(x => x.Text));
        Assert.All(l.Lines, x => Assert.Null(x.Words));
        Assert.True(l.IsSynced);
        Assert.False(l.IsWordSynced);
        Assert.Equal(36.37, l.Lines[1].Start, 9);
        Assert.Equal(42.197, l.Lines[1].End, 9);
    }

    [Fact]
    public void SimplifiedChineseIsChosenFromManyTranslationsAndRomanisationIsTheSources()
    {
        const string line = """<p begin="30.570" end="34.930" itunes:key="L1" ttm:agent="v1"><span begin="30.570" end="30.730">間</span><span begin="30.730" end="31.240">違</span><span begin="31.240" end="31.380">い</span><span begin="31.380" end="31.540">な</span><span begin="31.540" end="31.770">ら</span><span ttm:role="x-translation" xml:lang="zh-Hant">若是錯誤便一味裝作視而不見</span><span ttm:role="x-translation" xml:lang="en">If it&apos;s a mistake I just pretend not to see it</span><span ttm:role="x-translation" xml:lang="zh-Hans">若是错误便一味装作视而不见</span><span ttm:role="x-translation" xml:lang="ko">잘못이라면 모른 척만 하고</span><span ttm:role="x-roman">Machigai nara minai furi bakari shite</span></p>""";
        var l = Parse(line);
        Assert.Equal("間違いなら", l.Lines[0].Text);
        Assert.Equal("若是错误便一味装作视而不见", l.Lines[0].Translation);
        Assert.Equal(new Pronunciation("Machigai nara minai furi bakari shite"), l.Lines[0].Pronunciation);
        Assert.Equal(PronunciationOrigin.Source, l.Lines[0].Pronunciation!.Origin);
        // Without Chinese, the first one.
        var english = Parse(line.Replace("xml:lang=\"zh-Hans\"", "xml:lang=\"fr\"").Replace("xml:lang=\"zh-Hant\"", "xml:lang=\"de\""));
        Assert.Equal("若是錯誤便一味裝作視而不見", english.Lines[0].Translation);
        // Romanisation is Latin letters, as for the other sources.
        Assert.Null(Parse(line.Replace("Machigai nara", "間違い nara")).Lines[0].Pronunciation);
    }

    [Fact]
    public void BackgroundVocalsAreLeftOut()
    {
        var l = Parse("""<p begin="45.483" end="48.816" itunes:key="L8" ttm:agent="v1"><span begin="45.483" end="45.825">世</span><span begin="45.825" end="46.417">界</span><span begin="46.417" end="47.589">で</span><span ttm:role="x-translation" xml:lang="zh-CN">【花帆】世界上</span><span ttm:role="x-roman">se ka i de</span><span ttm:role="x-bg" begin="46.688" end="48.816"><span begin="46.688" end="47.036">(世</span><span begin="47.036" end="47.650">界</span><span begin="47.650" end="48.816">で)</span><span ttm:role="x-translation" xml:lang="zh-CN">【梢】世界上</span><span ttm:role="x-roman">se ka i de</span></span></p><p begin="1:04.509" end="1:06.143" itunes:key="L9" ttm:agent="v1"><span ttm:role="x-bg" begin="01:04.509" end="01:06.143">(Woh)</span></p>""");
        var line = Assert.Single(l.Lines); // the second is only a background vocal
        Assert.Equal("世界で", line.Text);
        Assert.Equal(["世", "界", "で"], line.Words!.Select(w => w.Text));
        Assert.Equal("【花帆】世界上", line.Translation);
        Assert.Equal("se ka i de", line.Pronunciation?.Text);
    }

    [Fact]
    public void TheHeadsTranslationAndTimedTransliterationGoByLineKey()
    {
        const string head = """<iTunesMetadata xmlns="http://music.apple.com/lyric-ttml-internal"><translations><translation type="subtitle" xml:lang="zh-Hant"><text for="L1">焚盡萬物的熾陽</text></translation><translation type="subtitle" xml:lang="zh-Hans"><text for="L1">焚尽万物的炽阳</text><text for="L3">告诉我 <span xmlns:ttm="http://www.w3.org/ns/ttml#metadata" ttm:role="x-bg" xmlns="http://www.w3.org/ns/ttml">(告诉我)</span></text></translation></translations><transliterations><transliteration xml:lang="ja-Latn"><text for="L1"><span begin="15.453" end="15.693" xmlns="http://www.w3.org/ns/ttml">ya</span> <span begin="15.693" end="15.923" xmlns="http://www.w3.org/ns/ttml">ke</span> <span begin="15.923" end="16.053" xmlns="http://www.w3.org/ns/ttml">tsu</span> <span begin="16.053" end="16.203" xmlns="http://www.w3.org/ns/ttml">ku</span> <span begin="16.293" end="16.663" xmlns="http://www.w3.org/ns/ttml">ta i</span> <span begin="16.663" end="17.043" xmlns="http://www.w3.org/ns/ttml">yo u</span></text></transliteration></transliterations></iTunesMetadata>""";
        var l = Parse("""<p begin="15.453" end="17.043" itunes:key="L1" ttm:agent="v1"><span begin="15.453" end="15.693">焼</span><span begin="15.693" end="15.923">け</span><span begin="15.923" end="16.053">つ</span><span begin="16.053" end="16.203">く</span><span begin="16.293" end="16.663">太</span><span begin="16.663" end="17.043">陽</span></p><p begin="17.323" end="19.003" itunes:key="L2" ttm:agent="v1"><span begin="17.323" end="19.003">焦がれる</span></p><p begin="19.213" end="21.243" itunes:key="L3" ttm:agent="v1"><span begin="19.213" end="21.243">Tell me</span></p>""", head);
        Assert.Equal("焚尽万物的炽阳", l.Lines[0].Translation);
        Assert.Null(l.Lines[1].Translation); // the head skips this line
        Assert.Equal("告诉我", l.Lines[2].Translation);
        var said = l.Lines[0].Pronunciation!;
        Assert.Equal("ya ke tsu ku ta i yo u", said.Text);
        Assert.Equal(["ya ", "ke ", "tsu ", "ku ", "ta i ", "yo u"], said.Words!.Select(w => w.Text));
        Assert.Equal(16.293, said.Words![4].Start, 9);
        Assert.Null(l.Lines[1].Pronunciation);
    }

    [Fact]
    public void TimedSyllablesWithoutSpacesAreSpacedOut()
    {
        const string head = """<iTunesMetadata xmlns="http://music.apple.com/lyric-ttml-internal"><transliterations><transliteration><text for="L9"><span begin="50.954" end="51.187">oi3</span><span begin="51.187" end="51.407">dou3</span><span begin="51.407" end="51.639">kyut3</span><span begin="51.639" end="52.047">joeng5</span></text></transliteration></transliterations></iTunesMetadata>""";
        var l = Parse("""<p begin="50.954" end="53.794" itunes:key="L9" ttm:agent="v1"><span begin="50.954" end="51.187">愛</span><span begin="51.187" end="51.407">到</span><span begin="51.407" end="51.639">缺</span><span begin="51.639" end="52.047">氧</span></p>""", head);
        var said = l.Lines[0].Pronunciation!;
        Assert.Equal("oi3 dou3 kyut3 joeng5", said.Text);
        Assert.Equal(said.Text, string.Concat(said.Words!.Select(w => w.Text)));
    }

    [Fact]
    public void RubyShowsItsBaseTimedByItsReading()
    {
        var l = Parse("""<p begin="24.931" end="27.620" itunes:key="L1" ttm:agent="v1"><span tts:ruby="container"><span tts:ruby="base">転</span><span tts:ruby="textContainer"><span tts:ruby="text" begin="24.931" end="25.301">てん</span></span></span><span tts:ruby="container"><span tts:ruby="base">換</span><span tts:ruby="textContainer"><span tts:ruby="text" begin="25.301" end="25.701">かん</span></span></span> <span begin="26.020" end="26.331">い</span><span begin="26.331" end="26.481">つ</span></p>""");
        Assert.Equal("転換 いつ", l.Lines[0].Text);
        Assert.Equal(["転", "換 ", "い", "つ"], l.Lines[0].Words!.Select(w => w.Text));
        Assert.Equal(25.301, l.Lines[0].Words![1].Start, 9);
    }

    [Fact]
    public void LinesAreSortedAndCreditsMarked()
    {
        // Duets and background vocals put lines out of order.
        var l = Parse("""<p begin="5.000" end="6.000" itunes:key="L2" ttm:agent="v2"><span begin="5.000" end="6.000">second</span></p><p begin="1.000" end="2.000" itunes:key="L1" ttm:agent="v1"><span begin="1.000" end="2.000">作词：某人</span></p>""");
        Assert.Equal(["作词：某人", "second"], l.Lines.Select(x => x.Text));
        Assert.Equal([0, 1], l.Lines.Select(x => x.Id));
        Assert.True(l.Lines[0].IsCredit);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<tt><body><div><p begin=\"1.0\" end=\"2.0\">unclosed</div></body></tt>")]
    [InlineData("<tt><body></body></tt>")]
    // A file in the database that uses a prefix it never declares.
    [InlineData("""<tt xmlns="http://www.w3.org/ns/ttml" xmlns:itunes="http://music.apple.com/lyric-ttml-internal" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" itunes:timing="Word" xml:lang="zh-Hans"><head><metadata><ttm:agent type="person" xml:id="v1"/><amll:meta key="musicName" value="x"/></metadata></head><body><div><p begin="1.0" end="2.0"><span begin="1.0" end="2.0">x</span></p></div></body></tt>""")]
    [InlineData("<!DOCTYPE tt [<!ENTITY a \"aaaa\">]><tt><body><div><p begin=\"1.0\" end=\"2.0\">&a;</p></div></body></tt>")]
    public void WhatDoesNotParseIsNoLyrics(string ttml)
    {
        Assert.Null(LyricParser.ParseTtml(ttml, "AMLL TTML DB"));
        Assert.Null(new RawLyrics { Source = "AMLL TTML DB", Ttml = ttml }.Parse());
    }

    [Fact]
    public void LinesWithBadTimesAreSkippedAndBadWordsLeaveTheText()
    {
        var l = Parse("""<p begin="x" end="2.0"><span begin="1.0" end="2.0">gone</span></p><p begin="3.0" end="2.0">backwards</p><p begin="4.0" end="6.0"><span begin="5.0" end="5.5">late</span> <span begin="4.0" end="4.5">early</span></p>""");
        var line = Assert.Single(l.Lines);
        Assert.Equal("late early", line.Text);
        Assert.Null(line.Words);
    }

    [Theory]
    [InlineData("27.025", 27.025)]
    [InlineData("1:14.013", 74.013)]
    [InlineData("00:17.292", 17.292)]
    [InlineData("1:02:03.5", 3723.5)]
    [InlineData("75", 75.0)]
    [InlineData("15.1", 15.1)]
    [InlineData("12.3s", 12.3)]
    [InlineData("1:02s", null)]
    [InlineData("-1.0", null)]
    [InlineData("1.0.0", null)]
    [InlineData("99999:00:00", null)]
    [InlineData(null, null)]
    public void TtmlTimes(string? value, double? seconds)
    {
        var time = LyricParser.TtmlTime(value);
        if (seconds is { } expected) Assert.Equal(expected, time!.Value, 9); else Assert.Null(time);
    }

    [Fact]
    public void ALineWithNoTimeOfItsOwnIsPlacedByItsWords()
    {
        var lyrics = LyricParser.ParseTtml("""<tt xmlns="http://www.w3.org/ns/ttml"><body><div><p begin="1.000" end="3.000"><span begin="1.000" end="2.000">First</span></p><p begin="0" end="0"><span begin="2:55.300" end="2:56.000">Sung</span> <span begin="2:56.000" end="2:57.500">late</span></p></div></body></tt>""", "AMLL TTML DB");
        Assert.Equal(["First", "Sung late"], lyrics!.Lines.Select(l => l.Text));
        Assert.Equal(175.3, lyrics.Lines[1].Start, 3);
        Assert.Equal(177.5, lyrics.Lines[1].End, 3);
    }
}
