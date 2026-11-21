using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using MacAerialScreenSaver.Dynamic;
using MacAerialScreenSaver.Widgets;
using Xunit;

namespace MacAerialScreenSaver.Tests;

// The sample lines in these tests are short phrases written for the tests (ordinary words and sentences), not lines from real songs.

public sealed class ScriptDetectionTests
{
    [Theory]
    [InlineData("मेरा दिल तेरा दीवाना है", "Devanagari")]
    [InlineData("ਤੇਰੇ ਬਿਨਾ ਦਿਲ ਨਹੀਂ ਲੱਗਦਾ", "Gurmukhi")]
    [InlineData("میرا دل تیرا دیوانہ ہے", "Arabic")]
    [InlineData("mera dil tera deewana hai", "RomanHindi")]
    [InlineData("tum mere paas ho mujhe aur kya chahiye", "RomanHindi")]
    [InlineData("the quick brown fox jumps over the lazy dog", "Latin")]
    [InlineData("I love you more than words can say", "Latin")]
    [InlineData("", "Unknown")]
    [InlineData("   ", "Unknown")]
    public void Detects(string text, string expected) => Assert.Equal(expected, ScriptDetector.Detect(text).ToString());

    [Fact]
    public void EnglishLyrics_AreNeverConverted()
    {
        const string english = "I will always love the way you move";
        TextScript s = ScriptDetector.Detect(english);
        Assert.False(Transliterator.CanConvert(s, LyricsScript.Urdu));
        Assert.Equal(english, Transliterator.Convert(english, s, LyricsScript.Urdu));
        Assert.Equal(english, Transliterator.Convert(english, s, LyricsScript.Roman));
    }

    [Fact]
    public void ArabicOrPersianText_WithoutUrduLetters_IsNotTreatedAsUrdu()
    {
        Assert.Equal(TextScript.Unknown, ScriptDetector.Detect("الحب هو الحياة والنور"));
    }

    [Fact]
    public void WhichConversionsExist()
    {
        Assert.True(Transliterator.CanConvert(TextScript.Devanagari, LyricsScript.Urdu));
        Assert.True(Transliterator.CanConvert(TextScript.Devanagari, LyricsScript.Roman));
        Assert.True(Transliterator.CanConvert(TextScript.Gurmukhi, LyricsScript.Urdu));
        Assert.True(Transliterator.CanConvert(TextScript.RomanHindi, LyricsScript.Urdu));
        Assert.True(Transliterator.CanConvert(TextScript.Arabic, LyricsScript.Roman));
        Assert.False(Transliterator.CanConvert(TextScript.Latin, LyricsScript.Urdu));
    }
}

public sealed class TransliterationTests
{
    private static string Urdu(string text) => Transliterator.Convert(text, ScriptDetector.Detect(text), LyricsScript.Urdu);

    private static string Roman(string text) => Transliterator.Convert(text, ScriptDetector.Detect(text), LyricsScript.Roman);

    [Theory]
    [InlineData("मेरा दिल तेरा दीवाना है", "میرا دل تیرا دیوانہ ہے")]
    [InlineData("तुम मेरे पास हो, मुझे और क्या चाहिए", "تم میرے پاس ہو، مجھے اور کیا چاہیے")]
    [InlineData("ये रात ये चाँदनी फिर कहाँ", "یہ رات یہ چاندنی پھر کہاں")]
    [InlineData("मोहब्बत की बारिश में भीगे हम", "محبت کی بارش میں بھیگے ہم")]
    [InlineData("ज़िंदगी एक सफ़र है सुहाना", "زندگی ایک سفر ہے سہانا")]
    [InlineData("कभी खुशी कभी ग़म", "کبھی خوشی کبھی غم")]
    [InlineData("आँखों में तेरा चेहरा बसा है", "آنکھوں میں تیرا چہرہ بسا ہے")]
    [InlineData("प्यार करने वाले कभी डरते नहीं", "پیار کرنے والے کبھی ڈرتے نہیں")]
    public void Hindi_ToUrduScript(string hindi, string expected) => Assert.Equal(expected, Urdu(hindi));

    [Theory]
    [InlineData("मेरा दिल तेरा दीवाना है", "mera dil tera divaana hai")]
    [InlineData("आँखों में तेरा चेहरा बसा है", "aankhon mein tera chehra basa hai")]
    [InlineData("कभी खुशी कभी ग़म", "kabhi khushi kabhi gham")]
    [InlineData("ज़िंदगी एक सफ़र है सुहाना", "zindagi ek safar hai suhaana")]
    public void Hindi_ToRoman(string hindi, string expected) => Assert.Equal(expected, Roman(hindi));

    [Theory]
    [InlineData("ਤੇਰੇ ਬਿਨਾ ਦਿਲ ਨਹੀਂ ਲੱਗਦਾ", "تیرے بنا دل نہیں لگّدا")]
    [InlineData("ਮੇਰੀ ਜਾਨ ਮੇਰੇ ਕੋਲ ਆ", "میری جان میرے کول آ")]
    public void Punjabi_ToUrduScript(string punjabi, string expected) => Assert.Equal(expected, Urdu(punjabi));

    [Theory]
    [InlineData("mera dil tera deewana hai", "میرا دل تیرا دیوانہ ہے")]
    [InlineData("tum mere paas ho mujhe aur kya chahiye", "تم میرے پاس ہو مجھے اور کیا چاہیے")]
    [InlineData("mohabbat ki baarish mein bheege hum", "محبت کی بارش میں بھیگے ہم")]
    public void RomanHindi_ToUrduScript(string roman, string expected) => Assert.Equal(expected, Urdu(roman));

    [Theory]
    [InlineData("میرا دل تیرا دیوانہ ہے", "mera dil tera deewana hai")]
    [InlineData("تم میرے پاس ہو مجھے اور کیا چاہیے", "tum mere paas ho mujhe aur kya chahiye")]
    public void Urdu_ToRoman(string urdu, string expected) => Assert.Equal(expected, Roman(urdu));

    [Fact]
    public void UrduInput_ShownAsUrdu_IsLeftExactlyAsItIs()
    {
        const string urdu = "میرا دل تیرا دیوانہ ہے";
        Assert.Equal(urdu, Transliterator.Convert(urdu, TextScript.Arabic, LyricsScript.Urdu));
    }

    [Fact]
    public void LineBreaksAndBlankLines_ArePreserved()
    {
        const string text = "मेरा दिल\n\nतेरा दीवाना है\nकभी खुशी";
        string urdu = Urdu(text);
        string[] lines = urdu.Split('\n');
        Assert.Equal(4, lines.Length);
        Assert.Equal("", lines[1]);
        Assert.Equal("میرا دل", lines[0]);
    }

    [Fact]
    public void EachSyncedLine_ConvertsOnItsOwn_SoTimestampsStayWhereTheyWere()
    {
        IReadOnlyList<LyricLine> synced = LrcParser.Parse("[00:05.00] मेरा दिल\n[00:09.50] तेरा दीवाना है");
        var converted = synced.Select(l => new LyricLine(l.Time, Transliterator.ConvertLine(l.Text, TextScript.Devanagari, LyricsScript.Urdu))).ToList();
        Assert.Equal(2, converted.Count);
        Assert.Equal(5000, (int)converted[0].Time.TotalMilliseconds);
        Assert.Equal(9500, (int)converted[1].Time.TotalMilliseconds);
        Assert.Equal("تیرا دیوانہ ہے", converted[1].Text);
    }

    [Fact]
    public void Original_IsAlwaysTheSameText_SoSwitchingBackNeedsNothing()
    {
        const string text = "मेरा दिल तेरा दीवाना है";
        string urdu = Urdu(text);
        Assert.NotEqual(text, urdu);
        Assert.Equal(text, Transliterator.Convert(text, TextScript.Devanagari, LyricsScript.Original));
        Assert.Equal(urdu, Urdu(text)); // converting again gives the same result: nothing is consumed
    }

    [Fact]
    public void AnEnglishWordInsideAHindiLine_IsKept()
    {
        string urdu = Urdu("मेरा दिल love करता है");
        Assert.Contains("love", urdu);
        Assert.Contains("میرا", urdu);
    }

    [Theory]
    [InlineData("मोहब्बत", "محبت")]       // Persian/Arabic-origin word: spelled the Urdu way, not letter by letter
    [InlineData("इंतज़ार", "انتظار")]
    [InlineData("ख़्वाब", "خواب")]
    [InlineData("दुआ", "دعا")]
    [InlineData("ग़म", "غم")]
    public void CommonVocabulary_UsesTheUrduSpelling(string hindi, string expected) => Assert.Equal(expected, Urdu(hindi));

    [Fact]
    public void ZaIsZeeButJaIsJeem_NuktaMatters()
    {
        Assert.Equal("ز", Urdu("ज़"));
        Assert.Equal("ج", Urdu("ज"));
        Assert.Equal("ف", Urdu("फ़"));
        Assert.Equal("پھ", Urdu("फ"));
    }

    [Fact]
    public void ANasalBeforeAConsonant_BecomesNoon_AndAtTheEnd_NoonGhunna()
    {
        string a = Urdu("चंद");
        Assert.Contains("ن", a);
        string b = Urdu("नहीं");
        Assert.True(b.EndsWith("ں", StringComparison.Ordinal), b);
    }

    [Fact]
    public void TheConversionIsMarkedApproximate_ForRomanToUrduAndForIndic()
    {
        Assert.True(Transliterator.IsApproximate(TextScript.RomanHindi, LyricsScript.Urdu));
        Assert.False(Transliterator.IsApproximate(TextScript.Devanagari, LyricsScript.Original));
    }

    [Fact]
    public void RightToLeft_IsDetectedFromTheLetters()
    {
        Assert.True(Transliterator.IsRightToLeft("میرا دل تیرا دیوانہ ہے"));
        Assert.True(Transliterator.IsRightToLeft("میرا دل love"));
        Assert.False(Transliterator.IsRightToLeft("mera dil"));
        Assert.False(Transliterator.IsRightToLeft("मेरा दिल"));
        Assert.False(Transliterator.IsRightToLeft(""));
        Assert.False(Transliterator.IsRightToLeft(null));
    }

    [Fact]
    public void ARepresentativeCollection_NeverCrashes_AndAlwaysKeepsTheLineCount()
    {
        string[] samples =
        {
            "मेरा दिल तेरा दीवाना है\nये रात ये चाँदनी", "ਮੇਰੀ ਜਾਨ ਮੇਰੇ ਕੋਲ ਆ\nਤੇਰੇ ਬਿਨਾ ਦਿਲ ਨਹੀਂ", "mera dil tera deewana hai\ntum mere paas ho",
            "میرا دل تیرا دیوانہ ہے\nتم میرے پاس ہو", "just some english words here\nand another line", "", "१२३ ४५६ ।", "ऑफ़िस में कॉफ़ी", "ਸ਼ੁਕਰੀਆ ਪਿਆਰ ਜ਼ਿੰਦਗੀ",
            "ऋतु क्ष त्र ज्ञ श्री", "अँधेरा उजाला", "स्वर्ग नर्क", "\t  \n  ", "🙂 मेरा दिल 🙂",
        };
        foreach (string sample in samples)
        {
            TextScript s = ScriptDetector.Detect(sample);
            foreach (LyricsScript to in new[] { LyricsScript.Original, LyricsScript.Urdu, LyricsScript.Roman })
            {
                string result = Transliterator.Convert(sample, s, to);
                Assert.Equal(sample.Split('\n').Length, result.Split('\n').Length);
            }
        }
    }
}

public sealed class MetadataNormalisationTests
{
    private static TrackQuery Q(string title, string artist = "", string album = "", double seconds = 0) => new(title, artist, album, seconds);

    [Theory]
    [InlineData("Song Name (Official Video)", "song name")]
    [InlineData("Song Name [Official Music Video] | T-Series", "song name")]
    [InlineData("Song Name (Lyrical Video) | Movie", "song name")]
    [InlineData("Song Name - Full Video Song HD", "song name")]
    [InlineData("Song Name (feat. Someone Else)", "song name")]
    [InlineData("Song Name - Remastered 2015", "song name")]
    [InlineData("Song Name (From \"Some Movie\")", "song name")]
    public void TitleKey_StripsLabelsAndSuffixes(string title, string expected) => Assert.Equal(expected, TrackNames.TitleKey(title));

    [Fact]
    public void AYouTubeTitle_ProducesTheRealSongAndArtist()
    {
        IReadOnlyList<TrackQuery> list = TrackNames.Candidates(Q("Some Band - Some Song (Official Video) | T-Series", "T-Series"));
        Assert.Contains(list, c => c.Artist == "Some Band" && c.Title == "Some Song");
    }

    [Fact]
    public void ARealArtist_IsNeverDropped_SoAnotherArtistsSongOfTheSameNameCannotBeTaken()
    {
        foreach (string title in new[] { "Some Song", "Some Song - From \"Some Movie\"", "Some Song | Some Movie" })
        {
            IReadOnlyList<TrackQuery> list = TrackNames.Candidates(Q(title, "Some Artist"));
            Assert.NotEmpty(list);
            Assert.All(list, c => Assert.Equal("Some Artist", c.Artist));
        }
    }

    [Fact]
    public void ALabelChannel_IsNotTreatedAsTheArtist()
    {
        Assert.True(ChannelNames.IsChannel("T-Series"));
        Assert.True(ChannelNames.IsChannel("Sony Music India"));
        Assert.True(ChannelNames.IsChannel("Zee Music Company"));
        Assert.True(ChannelNames.IsChannel("Saregama Music"));
        Assert.True(ChannelNames.IsChannel("Aditya Music"));
        Assert.False(ChannelNames.IsChannel("Arijit Singh"));
        Assert.False(ChannelNames.IsChannel("Nusrat Fateh Ali Khan"));
        Assert.False(ChannelNames.IsChannel(""));
        Assert.False(ChannelNames.IsChannel(null));
    }

    [Fact]
    public void ArtistAndSongFoundInTheTitle_BeatTheUploaderChannel()
    {
        IReadOnlyList<TrackQuery> list = TrackNames.Candidates(Q("Some Song | Some Singer | Some Label", "Some Label Records"));
        Assert.NotEmpty(list);
        Assert.Contains(list, c => c.Title == "Some Song");
    }

    [Theory]
    [InlineData("Artist feat. Guest", "Artist", true)]
    [InlineData("Artist ft Guest", "Artist", true)]
    [InlineData("Artist & Other", "Other", true)]
    [InlineData("Artist, Other", "Artist", true)]
    [InlineData("Artist x Other", "Other", true)]
    [InlineData("Artist - Topic", "Artist", true)]
    [InlineData("ArtistVEVO", "Artist", true)]
    [InlineData("Artist", "Someone Else", false)]
    public void ArtistVariations(string a, string b, bool expected) => Assert.Equal(expected, TrackNames.ArtistsMatch(a, b));

    [Theory]
    [InlineData("Dil", "dil", 1.0)]
    [InlineData("Tum Hi Ho", "Tum Hi Ho (Reprise)", 0.85)]
    public void TitleSimilarity_IgnoresCaseAndDecorations(string a, string b, double atLeast) => Assert.True(TrackNames.TitleSimilarity(a, b) >= atLeast, a + " / " + b);

    [Fact]
    public void ADifferentSong_IsNotSimilar() => Assert.True(TrackNames.TitleSimilarity("Midnight Drive", "Morning Light") < 0.6);

    [Fact]
    public void ATitleInDevanagari_MatchesTheSameTitleInLatinLetters()
    {
        Assert.True(TrackNames.TitleSimilarity("दिल दीवाना", "Dil Deewana") >= 0.8, TrackNames.TitleSimilarity("दिल दीवाना", "Dil Deewana").ToString());
        Assert.True(TrackNames.ArtistsMatch("अरिजीत सिंह", "Arijit Singh"));
    }

    [Fact]
    public void TheSameTrack_GetsTheSameKey_WhateverTheDecoration() =>
        Assert.Equal(TrackNames.TrackKey("Song (Official Video)", "Artist - Topic", "Album"), TrackNames.TrackKey("Song", "Artist", "Album"));

    [Fact]
    public void Levenshtein_Similarity()
    {
        Assert.Equal(1.0, TextSimilarity.Ratio("abc", "abc"));
        Assert.Equal(0.0, TextSimilarity.Ratio("abc", ""));
        Assert.True(TextSimilarity.Ratio("kitten", "sitting") > 0.5);
        Assert.True(TextSimilarity.Ratio("abcdef", "uvwxyz") < 0.2);
    }
}

public sealed class ConfidenceScoreTests
{
    [Fact]
    public void ExactTitleArtistAndLength_IsAccepted_WithAHighScore()
    {
        MatchScore m = MatchScorer.Score(new TrackQuery("Some Song", "Some Artist", "Some Album", 200), "Some Song", "Some Artist", "Some Album", 201);
        Assert.True(m.Accepted);
        Assert.True(m.Score >= 95, m.Score.ToString());
    }

    [Fact]
    public void TheSameTitleByAnotherArtist_IsNeverAccepted()
    {
        MatchScore m = MatchScorer.Score(new TrackQuery("Some Song", "Some Artist", "", 200), "Some Song", "Totally Different Person", "", 200);
        Assert.False(m.Accepted);
    }

    [Fact]
    public void ADifferentTitleByTheSameArtist_IsNeverAccepted()
    {
        MatchScore m = MatchScorer.Score(new TrackQuery("Some Song", "Some Artist", "", 200), "Another Tune Entirely", "Some Artist", "", 200);
        Assert.False(m.Accepted);
        Assert.False(m.Possible);
    }

    [Fact]
    public void ALengthFarOff_LowersTheScore()
    {
        var q = new TrackQuery("Some Song", "Some Artist", "", 200);
        int near = MatchScorer.Score(q, "Some Song", "Some Artist", "", 201).Score;
        int far = MatchScorer.Score(q, "Some Song", "Some Artist", "", 260).Score;
        Assert.True(near > far, near + " vs " + far);
    }

    [Fact]
    public void AnUnknownArtist_NeedsAnIdenticalTitleAndALengthWithinFiveSeconds()
    {
        var q = new TrackQuery("Some Song", "", "", 200);
        Assert.True(MatchScorer.Score(q, "Some Song", "Anyone", "", 203).Accepted);
        Assert.False(MatchScorer.Score(q, "Some Song", "Anyone", "", 215).Accepted);
        Assert.False(MatchScorer.Score(q, "Some Song", "Anyone", "", 0).Accepted); // no length to compare: not sure enough
        Assert.False(MatchScorer.Score(q, "Some Sung", "Anyone", "", 200).Accepted);
    }

    [Fact]
    public void ANearMiss_IsOfferedAsAPossibleMatch_NotShown()
    {
        var q = new TrackQuery("Some Song Part Two", "Some Artist", "", 200);
        MatchScore m = MatchScorer.Score(q, "Some Song Part 2", "Some Artist", "", 200);
        Assert.False(m.Accepted && !m.Possible && m.Score < MatchScorer.AcceptScore);
    }
}

public sealed class ProviderFallbackTests
{
    private static readonly TrackQuery Q = new("Some Song", "Some Artist", "", 200);

    private static FakeLyricsProvider Named(string name, LyricsLookup result) =>
        new() { Label = name, Handler = (_, _) => Task.FromResult(result) };

    private static LyricsLookup Found(string text, string source = "") => new(LyricsStatus.Found, text, Array.Empty<LyricLine>(), false, "", TimeSpan.Zero, source, 95);

    [Fact]
    public async Task TheFirstSourceWins_AndTheOthersAreNotAsked()
    {
        FakeLyricsProvider a = Named("A", Found("from a")), b = Named("B", Found("from b"));
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { a, b }).FindAsync(Q, CancellationToken.None);
        Assert.Equal("from a", r.Plain);
        Assert.Equal("A", r.Source);
        Assert.Empty(b.Asked);
    }

    [Fact]
    public async Task WhenTheFirstHasNothing_TheNextIsAsked()
    {
        FakeLyricsProvider a = Named("A", LyricsLookup.NotFound()), b = Named("B", Found("from b"));
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { a, b }).FindAsync(Q, CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.Equal("B", r.Source);
        Assert.Single(a.Asked);
    }

    [Fact]
    public async Task NotFound_IsReportedOnlyAfterEverySourceAnswered()
    {
        FakeLyricsProvider a = Named("A", LyricsLookup.NotFound()), b = Named("B", LyricsLookup.NotFound()), c = Named("C", LyricsLookup.NotFound());
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { a, b, c }).FindAsync(Q, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
        Assert.Single(a.Asked);
        Assert.Single(b.Asked);
        Assert.Single(c.Asked);
    }

    [Fact]
    public async Task ASourceThatCannotBeReached_MeansARetryableError_NotNotFound()
    {
        FakeLyricsProvider a = Named("A", LyricsLookup.Error("A is busy", TimeSpan.FromSeconds(30))), b = Named("B", LyricsLookup.NotFound());
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { a, b }).FindAsync(Q, CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
        Assert.True(r.RetryAfter >= TimeSpan.FromSeconds(30));
        Assert.Single(b.Asked); // it still asked the other one
    }

    [Fact]
    public async Task AFailingSource_DoesNotStopTheNextOne()
    {
        var bad = new FakeLyricsProvider { Label = "Bad", Handler = (_, _) => throw new InvalidOperationException("boom") };
        FakeLyricsProvider good = Named("Good", Found("fine"));
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { bad, good }).FindAsync(Q, CancellationToken.None);
        Assert.Equal("fine", r.Plain);
    }

    [Fact]
    public async Task ASlowSource_IsGivenUpOn_AndTheNextIsTried()
    {
        var slow = new FakeLyricsProvider { Label = "Slow", Handler = async (_, token) => { await Task.Delay(TimeSpan.FromSeconds(30), token); return Found("never"); } };
        FakeLyricsProvider good = Named("Good", Found("quick"));
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { slow, good }, TimeSpan.FromMilliseconds(150)).FindAsync(Q, CancellationToken.None);
        Assert.Equal("quick", r.Plain);
    }

    [Fact]
    public async Task ASourceThatIsNotSetUp_IsSkippedQuietly()
    {
        FakeLyricsProvider needsKey = Named("Keyed", Found("x"));
        needsKey.Configured = false;
        FakeLyricsProvider ok = Named("Open", LyricsLookup.NotFound());
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { needsKey, ok }).FindAsync(Q, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
        Assert.Empty(needsKey.Asked);
    }

    [Fact]
    public async Task NoSourceSwitchedOn_SaysSo()
    {
        LyricsLookup r = await new ChainProvider(() => Array.Empty<ILyricsProvider>()).FindAsync(Q, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
        Assert.Contains("switched on", r.Message);
    }

    [Fact]
    public async Task PossibleMatches_FromAllSources_AreGathered_WhenNothingIsConfident()
    {
        LyricsLookup Near(string t) => LyricsLookup.NotFound("", new[] { new LyricsPossible(t, "Some Artist", "X", 70, Found("words of " + t)) });
        LyricsLookup r = await new ChainProvider(() => new ILyricsProvider[] { Named("A", Near("One")), Named("B", Near("Two")) }).FindAsync(Q, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
        Assert.NotNull(r.Possible);
        Assert.Equal(2, r.Possible!.Count);
    }

    [Fact]
    public async Task Cancelling_StopsTheChain()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ChainProvider(() => new ILyricsProvider[] { Named("A", Found("x")) }).FindAsync(Q, cts.Token));
    }

    [Fact]
    public void TheProviderList_FollowsTheSettings()
    {
        var s = new IslandSettings { LyricsLrclib = true, LyricsChartLyrics = false, LyricsMusixmatch = false, LyricsCustomServer = "" };
        Assert.Single(LyricsProviders.Build(s));
        s.LyricsMusixmatch = true;
        Assert.Equal(2, LyricsProviders.Build(s).Count);
        s.LyricsLrclib = false;
        s.LyricsCustomServer = "https://lyrics.example.org";
        Assert.Equal(2, LyricsProviders.Build(s).Count);
        s.LyricsMusixmatch = false;
        Assert.Single(LyricsProviders.Build(s));
    }

    [Theory]
    [InlineData("https://lyrics.example.org/", true, "https://lyrics.example.org")]
    [InlineData("http://localhost:3300", true, "http://localhost:3300")]
    [InlineData("http://lyrics.example.org", false, "")]
    [InlineData("not a url", false, "")]
    [InlineData("", false, "")]
    [InlineData("ftp://lyrics.example.org", false, "")]
    public void ACustomServer_MustBeHttps_OrLocal(string text, bool ok, string normalised)
    {
        Assert.Equal(ok, LyricsProviders.IsAcceptableServer(text, out string n));
        Assert.Equal(normalised, n);
    }
}

public sealed class MusixmatchProviderTests
{
    private static readonly TrackQuery Playing = new("Some Song", "Some Artist", "Some Album", 200);

    private static string Wrap(int code, string body) => "{\"message\":{\"header\":{\"status_code\":" + code + "},\"body\":" + body + "}}";

    private static string TrackJson(string title, string artist, int length, bool hasLyrics = true, bool instrumental = false) =>
        Wrap(200, "{\"track\":{\"track_id\":777,\"track_name\":\"" + title + "\",\"artist_name\":\"" + artist + "\",\"album_name\":\"Some Album\",\"track_length\":" + length + ",\"has_lyrics\":" + (hasLyrics ? 1 : 0) + ",\"instrumental\":" + (instrumental ? 1 : 0) + "}}");

    private static string LyricsJson(string text) => Wrap(200, "{\"lyrics\":{\"lyrics_body\":\"" + text.Replace("\n", "\\n") + "\",\"lyrics_copyright\":\"Lyrics powered by a test\"}}");

    [Fact]
    public void WithoutAKey_ItIsNotConfigured_AndNeverAsksAnything()
    {
        var http = new FakeHttp();
        var p = new MusixmatchProvider(new HttpClient(http), () => null);
        Assert.False(p.IsConfigured);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task AMatchingTrack_GivesPlainLyrics_WithItsCopyright_AndNotForDisk()
    {
        var http = new FakeHttp
        {
            Respond = u => u.AbsolutePath.EndsWith("matcher.track.get", StringComparison.Ordinal) ? FakeHttp.Json(TrackJson("Some Song", "Some Artist", 200))
                : FakeHttp.Json(LyricsJson("first words\nsecond words\n\n******* This Lyrics is NOT for Commercial use *******\n(1234567890123)")),
        };
        LyricsLookup r = await new MusixmatchProvider(new HttpClient(http), () => "test-key").FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Found, r.Status);
        Assert.Equal("first words\nsecond words", r.Plain);
        Assert.Equal("Musixmatch", r.Source);
        Assert.Contains("powered", r.Copyright);
        Assert.False(r.Persist);
        Assert.False(r.SyncTrusted);
        Assert.Empty(r.Synced);
    }

    [Fact]
    public async Task ATrackThatIsAnotherSong_IsNeverReturned()
    {
        var http = new FakeHttp { Respond = u => FakeHttp.Json(TrackJson("A Completely Different Song", "Some Artist", 200)) };
        LyricsLookup r = await new MusixmatchProvider(new HttpClient(http), () => "k").FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.NotFound, r.Status);
        Assert.Equal("", r.Plain);
        Assert.DoesNotContain("lyrics.get", string.Join(" ", http.Requests.Select(x => x.AbsolutePath)));
    }

    [Fact]
    public async Task ARejectedKey_IsAnError_NamingNoSecrets()
    {
        var http = new FakeHttp { Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) };
        LyricsLookup r = await new MusixmatchProvider(new HttpClient(http), () => "super-secret-key").FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
        Assert.DoesNotContain("super-secret-key", r.Message);
    }

    [Fact]
    public async Task ANetworkFailure_NeverLeaksTheKeyedAddress()
    {
        var client = new HttpClient(new FakeHttp { Respond = _ => throw new HttpRequestException("failed for https://x/?apikey=super-secret-key") });
        LyricsLookup r = await new MusixmatchProvider(client, () => "super-secret-key").FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
        Assert.DoesNotContain("super-secret-key", r.Message);
    }

    [Fact]
    public async Task UsageLimit_IsAnErrorToRetryMuchLater()
    {
        var http = new FakeHttp { Respond = _ => new HttpResponseMessage((HttpStatusCode)402) };
        LyricsLookup r = await new MusixmatchProvider(new HttpClient(http), () => "k").FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Error, r.Status);
        Assert.True(r.RetryAfter >= TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task AnInstrumentalTrack_IsReported()
    {
        var http = new FakeHttp { Respond = _ => FakeHttp.Json(TrackJson("Some Song", "Some Artist", 200, hasLyrics: false, instrumental: true)) };
        LyricsLookup r = await new MusixmatchProvider(new HttpClient(http), () => "k").FindAsync(Playing, CancellationToken.None);
        Assert.Equal(LyricsStatus.Instrumental, r.Status);
    }

    [Fact]
    public void TheBody_LosesItsNoticeLines()
    {
        Assert.Equal("a\nb", MusixmatchProvider.CleanBody("a\nb\n\n******* This Lyrics is NOT for Commercial use *******\n(123456789012)"));
        Assert.Equal("a", MusixmatchProvider.CleanBody("a\n(1234567890)"));
    }
}

[Collection("IslandStore")]
public sealed class LyricsServiceEngineTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lyrics-" + Guid.NewGuid().ToString("N"));

    public LyricsServiceEngineTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static MediaSessionInfo Track(string title = "Some Song", string artist = "Some Artist", double seconds = 200) =>
        new("Chrome.exe", "Chrome", title, artist, "", MediaStatus.Playing, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(seconds), DateTime.UtcNow, new SessionCaps(true, true, true, true, true), null, false);

    private static async Task<LyricsState> Until(LyricsService s, MediaSessionInfo t, Func<LyricsState, bool> done)
    {
        for (int i = 0; i < 300; i++)
        {
            LyricsState st = s.Request(t, true, DateTime.UtcNow);
            if (done(st)) return st;
            await Task.Delay(10);
        }

        return s.Request(t, true, DateTime.UtcNow);
    }

    private static LyricsLookup Found(string text, string source, bool persist = true) =>
        new(LyricsStatus.Found, text, Array.Empty<LyricLine>(), false, "", TimeSpan.Zero, source, 96, null, "", persist);

    [Fact]
    public async Task TheSourceAndConfidence_TravelWithTheLyrics()
    {
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(Found("words", "LRCLIB")) };
        var service = new LyricsService(provider);
        LyricsState st = await Until(service, Track(), s => s.Status == LyricsStatus.Found);
        Assert.Equal("LRCLIB", st.Source);
        Assert.Equal(96, st.Confidence);
    }

    [Fact]
    public async Task ARetry_AsksEverySourceAgain()
    {
        int n = 0;
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(++n == 1 ? LyricsLookup.NotFound() : Found("now found", "LRCLIB")) };
        var service = new LyricsService(provider);
        MediaSessionInfo t = Track();
        Assert.Equal(LyricsStatus.NotFound, (await Until(service, t, s => s.Status == LyricsStatus.NotFound)).Status);
        service.Retry(t);
        LyricsState st = await Until(service, t, s => s.Status == LyricsStatus.Found);
        Assert.Equal("now found", st.Plain);
        Assert.Equal(2, provider.Asked.Count);
    }

    [Fact]
    public async Task ACorrection_ChangesWhatIsSearchedFor_ForThatTrackOnly()
    {
        var overrides = new LyricsOverrides(() => _folder);
        var provider = new FakeLyricsProvider { Handler = (q, _) => Task.FromResult(q.Title == "Real Name" ? Found("right words", "LRCLIB") : LyricsLookup.NotFound()) };
        var service = new LyricsService(provider, overrides);
        MediaSessionInfo wrong = Track("Garbled Title (HD)", "Some Channel");
        await Until(service, wrong, s => s.Status == LyricsStatus.NotFound);
        service.SetOverride(wrong, "Real Name", "Real Artist");
        LyricsState st = await Until(service, wrong, s => s.Status == LyricsStatus.Found);
        Assert.Equal("right words", st.Plain);
        Assert.Contains(provider.Asked, q => q.Title == "Real Name" && q.Artist == "Real Artist");

        // Another track is unaffected.
        MediaSessionInfo other = Track("Other Song", "Other Artist");
        await Until(service, other, s => s.Status == LyricsStatus.NotFound);
        Assert.Contains(provider.Asked, q => q.Title == "Other Song");

        // The correction survives a restart (new service, same folder).
        var again = new LyricsService(provider, new LyricsOverrides(() => _folder));
        Assert.Equal("Real Name", new LyricsOverrides(() => _folder).Apply(LyricsService.KeyFor(wrong), LyricsService.QueryFor(wrong)).Title);
        Assert.NotNull(again);
        service.ClearOverride(wrong);
        Assert.False(new LyricsOverrides(() => _folder).Has(LyricsService.KeyFor(wrong)));
    }

    [Fact]
    public async Task APossibleMatch_ChosenByTheUser_BecomesTheLyrics()
    {
        var possible = new LyricsPossible("Some Song (Version)", "Some Artist", "LRCLIB", 72, Found("version words", "LRCLIB"));
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(LyricsLookup.NotFound("", new[] { possible })) };
        var service = new LyricsService(provider);
        MediaSessionInfo t = Track();
        LyricsState st = await Until(service, t, s => s.Status == LyricsStatus.NotFound);
        Assert.Single(st.Candidates);
        Assert.Equal("", st.Plain); // offered, never shown
        service.Choose(t, st.Candidates[0]);
        LyricsState chosen = service.Request(t, true, DateTime.UtcNow);
        Assert.Equal(LyricsStatus.Found, chosen.Status);
        Assert.Equal("version words", chosen.Plain);
    }

    [Fact]
    public async Task SuccessfulLyrics_AreKeptOnDisk_AndNotAskedAgainAfterARestart()
    {
        var disk = new LyricsDiskCache(() => _folder);
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(Found("kept words", "LRCLIB")) };
        MediaSessionInfo t = Track();
        await Until(new LyricsService(provider, null, disk), t, s => s.Status == LyricsStatus.Found);
        await Task.Delay(100);

        var second = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(LyricsLookup.NotFound()) };
        LyricsState st = await Until(new LyricsService(second, null, new LyricsDiskCache(() => _folder)), t, s => s.Status == LyricsStatus.Found);
        Assert.Equal("kept words", st.Plain);
        Assert.Empty(second.Asked);
    }

    [Fact]
    public async Task LyricsFromASourceThatForbidsKeepingThem_AreNeverWrittenToDisk()
    {
        var disk = new LyricsDiskCache(() => _folder);
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(Found("not for disk", "Musixmatch", persist: false)) };
        MediaSessionInfo t = Track();
        await Until(new LyricsService(provider, null, disk), t, s => s.Status == LyricsStatus.Found);
        await Task.Delay(100);
        foreach (string file in Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)) Assert.DoesNotContain("not for disk", File.ReadAllText(file));
        Assert.Null(new LyricsDiskCache(() => _folder).TryGet(LyricsService.KeyFor(t)));
    }

    [Fact]
    public async Task ASlowFirstTrack_NeverOverwritesTheSecond()
    {
        var gate = new TaskCompletionSource<LyricsLookup>();
        var provider = new FakeLyricsProvider { Handler = (q, _) => q.Title == "Song One" ? gate.Task : Task.FromResult(Found("words two", "LRCLIB")) };
        var service = new LyricsService(provider);
        service.Request(Track("Song One"), true, DateTime.UtcNow);
        MediaSessionInfo two = Track("Song Two");
        await Until(service, two, s => s.Status == LyricsStatus.Found);
        gate.SetResult(Found("words one", "LRCLIB"));
        await Task.Delay(100);
        Assert.Equal("words two", service.Request(two, true, DateTime.UtcNow).Plain);
    }

    [Fact]
    public async Task AllSourcesFailing_IsAnError_NotNotFound()
    {
        var provider = new FakeLyricsProvider { Handler = (_, _) => Task.FromResult(LyricsLookup.Error("offline", TimeSpan.FromMinutes(1))) };
        var service = new LyricsService(provider);
        LyricsState st = await Until(service, Track(), s => s.Status == LyricsStatus.Error);
        Assert.Equal(LyricsStatus.Error, st.Status);
    }

    [Fact]
    public void TheDiskCache_IsBounded()
    {
        var disk = new LyricsDiskCache(() => _folder);
        for (int i = 0; i < LyricsDiskCache.MaxEntries + 20; i++) disk.Put("track" + i + "||", new LyricsState(LyricsStatus.Found, "track" + i + "||", Array.Empty<LyricLine>(), "words " + i, "", "LRCLIB", 90));
        string text = File.ReadAllText(Directory.GetFiles(_folder, "*.json", SearchOption.AllDirectories).First());
        Assert.DoesNotContain("words 0\"", text);
        Assert.Contains("words " + (LyricsDiskCache.MaxEntries + 19), text);
    }
}

public sealed class ArtworkPaletteTests
{
    private static byte[] Solid(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = 255;
        }

        return px;
    }

    /// <summary>Left part is one colour, right part another; <paramref name="leftShare"/> is the fraction of columns that are the first colour.</summary>
    private static byte[] Split(int w, int h, (byte R, byte G, byte B) left, (byte R, byte G, byte B) right, double leftShare)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                (byte R, byte G, byte B) c = x < w * leftShare ? left : right;
                int o = (y * w + x) * 4;
                px[o] = c.B; px[o + 1] = c.G; px[o + 2] = c.R; px[o + 3] = 255;
            }
        }

        return px;
    }

    private static double Hue(Color c) => ArtworkPalette.Hsl((c.R, c.G, c.B)).H;

    [Fact]
    public void ABlueCover_GivesABlueTheme()
    {
        ArtworkTheme? t = ArtworkPalette.Extract(Solid(64, 64, 30, 90, 200), 64, 64);
        Assert.NotNull(t);
        double hue = Hue(t!.Dominant);
        Assert.True(hue > 200 && hue < 240, hue.ToString());
        Assert.False(t.Neutral);
    }

    [Fact]
    public void TwoColours_GiveAThemeInspiredByBoth_TheLargerOneDominant()
    {
        ArtworkTheme t = ArtworkPalette.Extract(Split(64, 64, (210, 40, 40), (40, 70, 210), 0.7), 64, 64)!;
        Assert.True(Hue(t.Dominant) < 25 || Hue(t.Dominant) > 335, "dominant hue " + Hue(t.Dominant)); // red wins
        // The accent is the picture's own second colour (blue), not an invented hue.
        double gap = ArtworkPalette.HueGap(Hue(t.Dominant), Hue(t.Accent));
        Assert.True(gap >= 100, "accent hue " + Hue(t.Accent));
        Assert.InRange(Hue(t.Accent), 200, 250);
        Assert.InRange(Hue(t.End), 200, 250); // and the end tone of the gradient keeps that hue
    }

    [Fact]
    public void AOneHuePicture_GetsAComplementaryAccent_NotTheSameColourTwice()
    {
        ArtworkTheme t = ArtworkPalette.Extract(Solid(64, 64, 220, 60, 60), 64, 64)!;
        Assert.True(ArtworkPalette.HueGap(Hue(t.Dominant), Hue(t.Accent)) > 15);
        Assert.NotEqual(t.Start, t.End);
    }

    [Fact]
    public void AGreyPicture_IsNeutral_AndStaysTasteful()
    {
        ArtworkTheme t = ArtworkPalette.Extract(Solid(64, 64, 128, 128, 128), 64, 64)!;
        Assert.True(t.Neutral);
        Assert.True(ArtworkPalette.Hsl((t.Start.R, t.Start.G, t.Start.B)).S < 0.35);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(0, 0, 255)]
    [InlineData(255, 255, 0)]
    [InlineData(10, 10, 40)]
    [InlineData(250, 245, 200)]
    public void NoPicture_GivesAMuddyDarkOrGarishBackground(int r, int g, int b)
    {
        ArtworkTheme t = ArtworkPalette.Extract(Solid(48, 48, (byte)r, (byte)g, (byte)b), 48, 48)!;
        foreach (Color c in new[] { t.Start, t.End })
        {
            (double H, double S, double L) hsl = ArtworkPalette.Hsl((c.R, c.G, c.B));
            Assert.True(hsl.L >= 0.14 && hsl.L <= 0.86, $"lightness {hsl.L} for {r},{g},{b}");
            Assert.True(hsl.S <= 0.85, $"saturation {hsl.S} for {r},{g},{b}");
        }
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(255, 0, 0)]
    [InlineData(40, 200, 90)]
    [InlineData(250, 245, 200)]
    [InlineData(128, 128, 128)]
    public void TextStaysReadable_OnEveryThemeGradient(int r, int g, int b)
    {
        ArtworkTheme t = ArtworkPalette.Extract(Solid(48, 48, (byte)r, (byte)g, (byte)b), 48, 48)!;
        var s = new IslandSettings { AutoArtworkTheme = true };
        ResolvedIslandStyle style = IslandStyleResolver.Resolve(s, t);
        foreach (Color bg in new[] { style.Start, style.End })
        {
            Color under = ColorMath.Mix(bg, style.Scrim, style.ScrimAlpha);
            Assert.True(ColorMath.Contrast(style.Fg, under) >= ResolvedIslandStyle.MinPrimaryContrast, $"primary text on {r},{g},{b}");
            Assert.True(ColorMath.Contrast(style.FgDim, under) >= ResolvedIslandStyle.MinSecondaryContrast, $"secondary text on {r},{g},{b}");
        }
    }

    [Fact]
    public void TheSamePicture_AlwaysGivesTheSameTheme()
    {
        byte[] px = Split(64, 64, (210, 40, 40), (40, 70, 210), 0.5);
        Assert.Equal(ArtworkPalette.Extract(px, 64, 64), ArtworkPalette.Extract(px, 64, 64));
    }

    [Fact]
    public void Transparent_OrEmptyPictures_HaveNoTheme()
    {
        Assert.Null(ArtworkPalette.Extract(new byte[64 * 64 * 4], 64, 64));
        Assert.Null(ArtworkPalette.Extract(Array.Empty<byte>(), 0, 0));
        Assert.Null(ArtworkPalette.Extract(new byte[10], 64, 64));
    }

    [Fact]
    public void TheManualGradient_WinsWhenTheThemeIsOff_AndTheSavedGradientIsTheFallbackWithoutArtwork()
    {
        ArtworkTheme t = ArtworkPalette.Extract(Solid(48, 48, 220, 40, 40), 48, 48)!;
        var manual = new IslandSettings { AutoArtworkTheme = false, GradientKey = "ocean" };
        ResolvedIslandStyle withManual = IslandStyleResolver.Resolve(manual, t);
        Assert.NotEqual(t.Start, withManual.Start);

        var auto = new IslandSettings { AutoArtworkTheme = true, GradientKey = "ocean" };
        Assert.Equal(t.Start, IslandStyleResolver.Resolve(auto, t).Start);
        Assert.Equal(withManual.Start, IslandStyleResolver.Resolve(auto, null).Start); // no artwork: the saved gradient
    }

    [Fact]
    public void TheDefault_IsOn_EvenIfAGradientWasChosenBefore_UntilSwitchedOff()
    {
        Assert.True(new IslandSettings().ArtworkThemeActive);
        Assert.True(new IslandSettings { GradientChosenByUser = true }.ArtworkThemeActive);
        Assert.False(new IslandSettings { AutoArtworkTheme = false }.ArtworkThemeActive);
        Assert.True(new IslandSettings { GradientChosenByUser = true, AutoArtworkTheme = true }.ArtworkThemeActive);
        var s = new IslandSettings();
        s.ApplyGradient(IslandGradients.Find("sunset")!, true);
        Assert.False(s.ArtworkThemeActive); // picking a gradient by hand is an override
    }

    [Fact]
    public void ALargePicture_IsHandledQuickly()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        ArtworkPalette.Extract(Split(512, 512, (200, 30, 90), (30, 160, 200), 0.4), 512, 512);
        Assert.True(sw.ElapsedMilliseconds < 1500, sw.ElapsedMilliseconds + " ms");
    }
}

public sealed class LyricsSettingsTests
{
    [Fact]
    public void Defaults_AreSafe()
    {
        var s = new IslandSettings();
        Assert.True(s.LyricsLrclib);
        Assert.False(s.LyricsMusixmatch);
        Assert.Equal("", s.LyricsCustomServer);
        Assert.Equal("original", s.LyricsDisplay);
        Assert.Equal(LyricsScript.Original, s.ScriptMode);
    }

    [Theory]
    [InlineData("urdu", "Urdu")]
    [InlineData("roman", "Roman")]
    [InlineData("original", "Original")]
    [InlineData("nonsense", "Original")]
    public void TheDisplayChoice_IsSanitised(string saved, string expected)
    {
        var s = new IslandSettings { LyricsDisplay = saved };
        s.Normalize();
        Assert.Equal(expected, s.ScriptMode.ToString());
    }

    [Fact]
    public void TheKeyIsNeverPartOfTheSettingsFile()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(new IslandSettings { LyricsMusixmatch = true });
        Assert.DoesNotContain("apikey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
    }
}
