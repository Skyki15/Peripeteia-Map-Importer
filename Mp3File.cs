using System;
using System.IO;
using NLayer;

namespace MapImporter;

/// <summary>An MP3, read by NLayer (Mark Heath, Andrew Ward; NLayer.dll next to this mod), which also leaves out the silence that is put around a song when it's made into an MP3.</summary>
internal sealed class Mp3File : SongFile
{
    private readonly byte[] _file;
    private MpegFile _song;

    public Mp3File(byte[] file)
    {
        _file = file;
        Rewind();
        (Channels, Rate) = (_song.Channels, _song.SampleRate);
        if (Channels is < 1 or > 2 || Rate is < 1000 or > 200000) throw new SongException("it's a broken MP3");
        Length = _song.Length / (Channels * sizeof(float));
        if (Length <= 0) throw new SongException("there's no sound in it");
        (Title, Artist) = SongTags.Mp3(file);
    }

    /// <summary>From scratch: every beginning is then the same as the first.</summary>
    public override void Rewind()
    {
        try { _song = new MpegFile(new MemoryStream(_file, false)); }
        catch (Exception e) when (e is not (FileNotFoundException or FileLoadException)) { throw new SongException("it's a broken MP3, or something else that is only called so"); }
    }

    public override int Read(float[] to, int at, int count)
    {
        int n = 0, bad = 0;
        while (n < count)
        {
            int more;
            try { more = _song.ReadSamples(to, at + n * Channels, (count - n) * Channels) / Channels; }
            catch (Exception) when (bad++ < 1000) { continue; } // a damaged spot: on with what comes after it
            if (more <= 0) break;
            n += more;
        }
        return n;
    }
}
