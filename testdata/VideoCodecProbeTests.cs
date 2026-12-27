using System.Buffers.Binary;
using System.IO;
using System.Text;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class VideoCodecProbeTests
{
    [Fact]
    public void DirectPlay_JpegAndMjpegOnly()
    {
        Assert.True(VideoCodecProbe.IsDirectPlayFamily("jpeg"));
        Assert.True(VideoCodecProbe.IsDirectPlayFamily("mjpa"));
        Assert.True(VideoCodecProbe.IsDirectPlayFamily("MJPG"));
        Assert.False(VideoCodecProbe.IsDirectPlayFamily("apcn"));
        Assert.False(VideoCodecProbe.IsDirectPlayFamily("avc1"));
        Assert.False(VideoCodecProbe.IsDirectPlayFamily("hvc1"));
    }

    [Fact]
    public void OptionalProResFixture_NeedsProxyWhenPresent()
    {
        // 任意のローカル ProRes MOV。環境変数でだけ渡す（リポジトリに実パスを置かない）。
        var path = Environment.GetEnvironmentVariable("MGA_TEST_PRORES_MOV");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        Assert.True(VideoCodecProbe.TryReadVideoFourCcs(path, out var tags));
        Assert.Contains("apcn", tags, StringComparer.OrdinalIgnoreCase);
        Assert.False(VideoCodecProbe.CanPlayWithoutProxy(path));
    }

    [Fact]
    public void ReadsStsdFourcc_PhotoJpegAndProRes()
    {
        var jpeg = WriteTemp(BuildMovie("jpeg"));
        var prores = WriteTemp(BuildMovie("apcn"));
        try
        {
            Assert.True(VideoCodecProbe.TryReadVideoFourCcs(jpeg, out var jpegTags));
            Assert.Contains("jpeg", jpegTags, StringComparer.Ordinal);
            Assert.True(VideoCodecProbe.CanPlayWithoutProxy(jpeg));

            Assert.True(VideoCodecProbe.TryReadVideoFourCcs(prores, out var proresTags));
            Assert.Contains("apcn", proresTags, StringComparer.Ordinal);
            Assert.False(VideoCodecProbe.CanPlayWithoutProxy(prores));
        }
        finally
        {
            File.Delete(jpeg);
            File.Delete(prores);
        }
    }

    [Fact]
    public void ReadsMvhdDuration_WithoutAudioTrack()
    {
        var path = WriteTemp(BuildMovie("avc1", timescale: 600, duration: 22200));
        try
        {
            Assert.True(VideoCodecProbe.TryRead(path, out var codecs, out var seconds));
            Assert.Contains("avc1", codecs, StringComparer.Ordinal);
            Assert.Equal(37, seconds, 3);

            Assert.True(AudioTagProbe.TryRead(path, out var tags));
            Assert.Equal(37, tags.DurationSeconds, 3);
            Assert.Equal(0, tags.SampleRate);
            Assert.Equal(0, tags.Channels);

            var document = AudioDocument.CreateDeferred(path);
            AudioTagProbe.Ensure(document);
            document.ActivateStreamPlayback(48000, 2, 16, 48000);
            var row = LibraryBrowserView.CreateRow(new DocumentSession(document));
            Assert.Equal(37, row.DurationSeconds, 3);
            Assert.Equal(UiStrings.FormatDuration(37), row.DurationText);
            Assert.Equal(string.Empty, row.SampleRateText);
            Assert.Equal(string.Empty, row.BitDepthText);
            Assert.Equal(string.Empty, row.ChannelsText);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void JpegPlusIpcm_IsDirectPlayAndReadsAudio()
    {
        var path = WriteTemp(BuildMovieWithIpcm("jpeg", includePcmC: true));
        try
        {
            Assert.True(VideoCodecProbe.TryRead(
                path,
                out var codecs,
                out _,
                out var rate,
                out var channels,
                out var bits));
            Assert.Contains("jpeg", codecs, StringComparer.Ordinal);
            Assert.DoesNotContain("ipcm", codecs, StringComparer.OrdinalIgnoreCase);
            Assert.True(VideoCodecProbe.CanPlayWithoutProxy(path));
            Assert.Equal(48000, rate);
            Assert.Equal(2, channels);
            Assert.Equal(24, bits);

            Assert.True(AudioTagProbe.TryRead(path, out var tags));
            Assert.Equal(48000, tags.SampleRate);
            Assert.Equal(2, tags.Channels);
            Assert.Equal(24, tags.BitsPerSample);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AviMjpeg_IsDirectPlay_AndXvidNeedsProxy()
    {
        var mjpeg = WriteTempAvi(BuildAvi("MJPG", microSecPerFrame: 40_000, totalFrames: 25, width: 1280, height: 720));
        var xvid = WriteTempAvi(BuildAvi("XVID", microSecPerFrame: 40_000, totalFrames: 50, width: 640, height: 360));
        try
        {
            Assert.True(VideoCodecProbe.TryReadVideoFourCcs(mjpeg, out var jpegTags));
            Assert.Contains("MJPG", jpegTags, StringComparer.OrdinalIgnoreCase);
            Assert.True(VideoCodecProbe.CanPlayWithoutProxy(mjpeg));
            Assert.True(VideoCodecProbe.TryRead(
                mjpeg,
                out _,
                out var jpegSeconds,
                out _,
                out _,
                out _,
                out var jpegWidth,
                out var jpegHeight,
                out var jpegFps));
            Assert.Equal(1, jpegSeconds, 3);
            Assert.Equal(1280, jpegWidth);
            Assert.Equal(720, jpegHeight);
            Assert.Equal(25, jpegFps, 3);

            Assert.True(VideoCodecProbe.TryReadVideoFourCcs(xvid, out var xvidTags));
            Assert.Contains("XVID", xvidTags, StringComparer.OrdinalIgnoreCase);
            Assert.False(VideoCodecProbe.CanPlayWithoutProxy(xvid));
            Assert.True(VideoCodecProbe.TryRead(xvid, out _, out var xvidSeconds));
            Assert.Equal(2, xvidSeconds, 3);
        }
        finally
        {
            File.Delete(mjpeg);
            File.Delete(xvid);
        }
    }

    [Fact]
    public void ReadsVisualSizeAndFrameRate_FromStsdAndStts()
    {
        var path = WriteTemp(BuildMovieWithVisual("avc1", width: 1920, height: 1080, timescale: 30_000, sampleDelta: 1001));
        try
        {
            Assert.True(VideoCodecProbe.TryRead(
                path,
                out var codecs,
                out _,
                out _,
                out _,
                out _,
                out var width,
                out var height,
                out var fps));
            Assert.Contains("avc1", codecs, StringComparer.Ordinal);
            Assert.Equal(1920, width);
            Assert.Equal(1080, height);
            Assert.Equal(30_000 / 1001d, fps, 3);

            Assert.True(AudioTagProbe.TryRead(path, out var tags));
            Assert.Equal(1920, tags.VideoWidth);
            Assert.Equal(1080, tags.VideoHeight);
            Assert.Equal("avc1", tags.VideoCodec);
            Assert.Equal(UiStrings.FormatVideoSize(1920, 1080), UiStrings.FormatVideoSize(tags.VideoWidth, tags.VideoHeight));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("ipcm", true)]
    [InlineData("lpcm", true)]
    [InlineData("sowt", true)]
    [InlineData("twos", true)]
    [InlineData("in24", true)]
    [InlineData("fl32", true)]
    [InlineData("raw ", true)]
    [InlineData("pcm", true)]
    [InlineData("mp4a", false)]
    [InlineData("aac ", false)]
    [InlineData("opus", false)]
    [InlineData("fLaC", false)]
    [InlineData("ulaw", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsUncompressedAudio_RecognizesPcmFourccs(string? fourcc, bool expected) =>
        Assert.Equal(expected, VideoCodecProbe.IsUncompressedAudio(fourcc));

    [Fact]
    public void JpegPlusIpcm_ExposesAudioCodecFourcc()
    {
        var path = WriteTemp(BuildMovieWithIpcm("jpeg", includePcmC: true));
        try
        {
            Assert.True(VideoCodecProbe.TryRead(
                path,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out var audioCodec));
            Assert.Equal("ipcm", audioCodec);

            Assert.True(AudioTagProbe.TryRead(path, out var tags));
            Assert.Equal("ipcm", tags.AudioCodec);
            Assert.Equal("jpeg", tags.VideoCodec);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MkvAndWebm_NeverDirectPlay()
    {
        var mkv = Path.Combine(Path.GetTempPath(), "mga-vcodec-" + Guid.NewGuid().ToString("N") + ".mkv");
        var webm = Path.Combine(Path.GetTempPath(), "mga-vcodec-" + Guid.NewGuid().ToString("N") + ".webm");
        File.WriteAllBytes(mkv, [1, 2, 3, 4]);
        File.WriteAllBytes(webm, [1, 2, 3, 4]);
        try
        {
            Assert.False(VideoCodecProbe.CanPlayWithoutProxy(mkv));
            Assert.False(VideoCodecProbe.CanPlayWithoutProxy(webm));
            Assert.False(VideoCodecProbe.TryRead(mkv, out _, out _));
            Assert.False(VideoCodecProbe.TryRead(webm, out _, out _));
        }
        finally
        {
            File.Delete(mkv);
            File.Delete(webm);
        }
    }

    [Fact]
    public void OptionalIpcmMp4Fixture_ReadsAudioWhenPresent()
    {
        // 任意のローカル MP4。環境変数でだけ渡す（リポジトリに実パスを置かない）。
        var path = Environment.GetEnvironmentVariable("MGA_TEST_IPCM_MP4");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        Assert.True(VideoCodecProbe.TryRead(
            path,
            out var codecs,
            out var seconds,
            out var rate,
            out var channels,
            out var bits));
        Assert.Contains("avc1", codecs, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("ipcm", codecs, StringComparer.OrdinalIgnoreCase);
        Assert.True(seconds > 0);
        Assert.True(rate > 0);
        Assert.True(channels > 0);
        Assert.True(bits > 0);

        var document = AudioDocument.CreateDeferred(path);
        document.ApplyTags(new AudioFileTags { Probed = true, DurationSeconds = seconds });
        Assert.Equal(0, document.Tags.SampleRate);
        Assert.True(AudioTagProbe.TryRead(path, out var fresh) && fresh.SampleRate > 0);
        document.ApplyTags(fresh);
        Assert.Equal(fresh.SampleRate, document.Tags.SampleRate);
        Assert.True(AudioCodec.TryActivateStreamPlayback(document));
        Assert.Equal(fresh.SampleRate, document.SampleRate);
        Assert.True(document.Channels > 0);
        Assert.True(document.FrameCount > 0);
    }

    [Theory]
    [InlineData("ulaw", true)]
    [InlineData("ULAW", true)]
    [InlineData("alaw", true)]
    [InlineData("alaw ", true)]
    [InlineData("ipcm", false)]
    [InlineData("mp4a", false)]
    [InlineData("aac ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsMediaFoundationBrokenAudioFourcc_RecognizesMulawAndAlaw(string? fourcc, bool expected) =>
        Assert.Equal(expected, VideoCodecProbe.IsMediaFoundationBrokenAudioFourcc(fourcc));

    [Fact]
    public void NeedsDecodedAudioFallback_DetectsUlawAndAlawInMp4()
    {
        var ulaw = WriteTempMp4(BuildMovieWithAudio("avc1", "ulaw", sampleRate: 16000, channels: 1, bits: 8));
        var alaw = WriteTempMp4(BuildMovieWithAudio("avc1", "alaw", sampleRate: 16000, channels: 1, bits: 8));
        var aac = WriteTempMp4(BuildMovieWithAudio("avc1", "mp4a", sampleRate: 48000, channels: 2, bits: 16));
        try
        {
            Assert.True(VideoCodecProbe.NeedsDecodedAudioFallback(ulaw));
            Assert.True(VideoCodecProbe.NeedsDecodedAudioFallback(alaw));
            Assert.False(VideoCodecProbe.NeedsDecodedAudioFallback(aac));
        }
        finally
        {
            File.Delete(ulaw);
            File.Delete(alaw);
            File.Delete(aac);
        }
    }

    [Fact]
    public void ReadsAverageFrameRate_FromMultiEntryVfrStts()
    {
        // 防犯カメラ等の VFR: 先頭 1 フレームだけ短く（4ms）、残りが 33ms のケースでも平均 fps になる。
        var path = WriteTempMp4(BuildMovieWithVisualStts(
            "avc1",
            width: 2560,
            height: 1440,
            timescale: 1001,
            (1u, 4u),
            (100u, 33u)));
        try
        {
            Assert.True(VideoCodecProbe.TryRead(
                path,
                out _,
                out _,
                out _,
                out _,
                out _,
                out var width,
                out var height,
                out var fps));
            Assert.Equal(2560, width);
            Assert.Equal(1440, height);
            var expected = 101d * 1001d / (4d + (100d * 33d));
            Assert.Equal(expected, fps, 3);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OpenPlaybackStream_PrefersCachedAudioWavForVideo()
    {
        var cacheDir = Path.Combine(Path.GetTempPath(), "mga-vcodec-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cacheDir);
        var mp4 = WriteTempMp4(BuildMovieWithAudio("avc1", "ulaw", sampleRate: 16000, channels: 1, bits: 8));
        VideoProxy.UseCacheDirectoryForTests(cacheDir);
        try
        {
            var wavPath = VideoProxy.AudioCachePath(mp4);
            var samples = new float[16000];
            var doc = new AudioDocument(samples, 16000, 1, 16, AudioFileKind.Wave, wavPath);
            AudioCodec.SavePcm16Wave(doc, wavPath);

            using var stream = AudioCodec.OpenPlaybackStream(mp4);
            Assert.Equal(16000, stream.WaveFormat.SampleRate);
            Assert.Equal(1, stream.WaveFormat.Channels);
            Assert.Equal(16000, AudioCodec.EstimateStreamFrameCount(stream));
        }
        finally
        {
            VideoProxy.ResetCacheDirectoryForTests();
            File.Delete(mp4);
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, recursive: true);
            }
        }
    }

    private static string WriteTemp(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "mga-vcodec-" + Guid.NewGuid().ToString("N") + ".mov");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string WriteTempMp4(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "mga-vcodec-" + Guid.NewGuid().ToString("N") + ".mp4");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string WriteTempAvi(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "mga-vcodec-" + Guid.NewGuid().ToString("N") + ".avi");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] BuildAvi(
        string handler,
        uint microSecPerFrame,
        uint totalFrames,
        uint width = 0,
        uint height = 0)
    {
        var avihBody = new byte[56];
        BinaryPrimitives.WriteUInt32LittleEndian(avihBody.AsSpan(0, 4), microSecPerFrame);
        BinaryPrimitives.WriteUInt32LittleEndian(avihBody.AsSpan(16, 4), totalFrames);
        BinaryPrimitives.WriteUInt32LittleEndian(avihBody.AsSpan(32, 4), width);
        BinaryPrimitives.WriteUInt32LittleEndian(avihBody.AsSpan(36, 4), height);
        var strhBody = new byte[56];
        Encoding.ASCII.GetBytes("vids").CopyTo(strhBody, 0);
        Encoding.ASCII.GetBytes(handler.PadRight(4)[..4]).CopyTo(strhBody, 4);
        var strl = RiffList("strl", RiffChunk("strh", strhBody));
        var hdrl = RiffList("hdrl", Concat(RiffChunk("avih", avihBody), strl));
        var riffBody = Concat(Encoding.ASCII.GetBytes("AVI "), hdrl);
        return Concat(Encoding.ASCII.GetBytes("RIFF"), U32Le(riffBody.Length), riffBody);
    }

    private static byte[] BuildMovieWithVisual(
        string videoFourcc,
        ushort width,
        ushort height,
        uint timescale,
        uint sampleDelta) =>
        BuildMovieWithVisualStts(videoFourcc, width, height, timescale, (1u, sampleDelta));

    private static byte[] BuildMovieWithVisualStts(
        string videoFourcc,
        ushort width,
        ushort height,
        uint timescale,
        params (uint Count, uint Delta)[] entries)
    {
        // VisualSampleEntry: size+type+24 bytes then width/height at offsets 32/34.
        var entry = Concat(
            U32(36),
            Ascii(videoFourcc),
            new byte[24],
            U16(width),
            U16(height));
        var stsd = Concat(U32(0), U32(1), entry);
        var sttsParts = new List<byte[]> { U32(0), U32(entries.Length) };
        for (var i = 0; i < entries.Length; i++)
        {
            sttsParts.Add(U32((int)entries[i].Count));
            sttsParts.Add(U32((int)entries[i].Delta));
        }

        var stts = Concat(sttsParts.ToArray());
        var stbl = Box("stbl", Concat(Box("stsd", stsd), Box("stts", stts)));
        var mdhdBody = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(mdhdBody.AsSpan(12), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(mdhdBody.AsSpan(16), timescale * 2);
        var mdia = Box("mdia", Concat(Box("mdhd", mdhdBody), Box("minf", stbl)));
        var moov = Box("moov", Box("trak", mdia));
        var mdat = Box("mdat", "payload"u8.ToArray());
        return Concat(Box("ftyp", "qt  "u8.ToArray()), mdat, moov);
    }

    private static byte[] BuildMovieWithAudio(
        string videoFourcc,
        string audioFourcc,
        uint sampleRate,
        ushort channels,
        ushort bits)
    {
        var videoStsd = Concat(
            U32(0),
            U32(1),
            Concat(U32(16), Ascii(videoFourcc), new byte[8]));
        var videoTrak = Box("trak", Box("mdia", Box("minf", Box("stbl", Box("stsd", videoStsd)))));

        var rate = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(rate, sampleRate << 16);
        var audioBody = Concat(
            Ascii(audioFourcc),
            new byte[6],
            U16(1),
            new byte[8],
            U16(channels),
            U16(bits),
            new byte[4],
            rate);
        var audioEntry = Concat(U32(8 + audioBody.Length), audioBody);
        var audioStsd = Concat(U32(0), U32(1), audioEntry);
        var audioTrak = Box("trak", Box("mdia", Box("minf", Box("stbl", Box("stsd", audioStsd)))));

        var moov = Box("moov", Concat(videoTrak, audioTrak));
        var mdat = Box("mdat", "payload"u8.ToArray());
        return Concat(Box("ftyp", "isom"u8.ToArray()), mdat, moov);
    }

    private static byte[] RiffList(string fourcc, byte[] payload)
    {
        var body = Concat(Encoding.ASCII.GetBytes(fourcc.PadRight(4)[..4]), payload);
        return RiffChunk("LIST", body);
    }

    private static byte[] RiffChunk(string fourcc, byte[] payload)
    {
        var padded = (payload.Length & 1) == 0 ? payload : Concat(payload, [0]);
        return Concat(Encoding.ASCII.GetBytes(fourcc.PadRight(4)[..4]), U32Le(payload.Length), padded);
    }

    private static byte[] U32Le(int value)
    {
        var buffer = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)value);
        return buffer;
    }

    internal static byte[] BuildMovie(string videoFourcc, uint timescale = 0, uint duration = 0)
    {
        var stsd = Concat(
            U32(0),
            U32(1),
            Concat(U32(16), Ascii(videoFourcc), new byte[8]));
        var stbl = Box("stbl", Box("stsd", stsd));
        var minf = Box("minf", stbl);
        var mdia = Box("mdia", minf);
        var trak = Box("trak", mdia);
        var moovBody = timescale > 0 && duration > 0
            ? Concat(MovieHeader(timescale, duration), trak)
            : trak;
        var moov = Box("moov", moovBody);
        var mdat = Box("mdat", "payload"u8.ToArray());
        return Concat(Box("ftyp", "qt  "u8.ToArray()), mdat, moov);
    }

    private static byte[] BuildMovieWithIpcm(string videoFourcc, bool includePcmC)
    {
        var videoStsd = Concat(
            U32(0),
            U32(1),
            Concat(U32(16), Ascii(videoFourcc), new byte[8]));
        var videoTrak = Box("trak", Box("mdia", Box("minf", Box("stbl", Box("stsd", videoStsd)))));

        var rate = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(rate, 48000u << 16);
        byte[] pcmC = includePcmC
            ? Concat(U32(14), Ascii("pcmC"), U32(0), new byte[] { 1, 24 })
            : [];
        var ipcmBody = Concat(
            Ascii("ipcm"),
            new byte[6],
            U16(1),
            new byte[8],
            U16(2),
            U16(16),
            new byte[4],
            rate,
            pcmC);
        var ipcmEntry = Concat(U32(8 + ipcmBody.Length), ipcmBody);
        var audioStsd = Concat(U32(0), U32(1), ipcmEntry);
        var audioTrak = Box("trak", Box("mdia", Box("minf", Box("stbl", Box("stsd", audioStsd)))));

        var moov = Box("moov", Concat(videoTrak, audioTrak));
        var mdat = Box("mdat", "payload"u8.ToArray());
        return Concat(Box("ftyp", "qt  "u8.ToArray()), mdat, moov);
    }

    private static byte[] MovieHeader(uint timescale, uint duration)
    {
        var body = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(12), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(16), duration);
        return Box("mvhd", body);
    }

    private static byte[] Box(string type, byte[] payload)
    {
        var size = 8 + payload.Length;
        return Concat(U32(size), Ascii(type), payload);
    }

    private static byte[] U16(int value)
    {
        var buffer = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)value);
        return buffer;
    }

    private static byte[] U32(int value)
    {
        var buffer = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)value);
        return buffer;
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text.PadRight(4)[..4]);

    private static byte[] Concat(params byte[][] parts)
    {
        var length = 0;
        foreach (var part in parts)
        {
            length += part.Length;
        }

        var dest = new byte[length];
        var at = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, dest, at, part.Length);
            at += part.Length;
        }

        return dest;
    }
}
