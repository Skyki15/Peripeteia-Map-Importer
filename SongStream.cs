using System;
using System.IO;
using System.Threading.Tasks;

namespace MapImporter;

/// <summary>
/// Reads a song beside the game and hands it over in pieces. A short sound is one piece. Of a longer song the engine only
/// has a few seconds at a time, in a round: while it plays one piece, the ones after it are written, over and over. So a
/// song starts at once, however long it is, and doesn't fill the memory.
/// </summary>
internal sealed class SongStream
{
    /// <summary>Samples in a piece, and pieces in the round: about nine seconds, longer than the game ever stands still.</summary>
    public const int Piece = 32768, Round = 12;
    public const int ShortSeconds = 20;

    private readonly bool _loop;
    private readonly Task _opening;
    private SongFile _file;
    private Task<float[]> _next;
    private float[] _used; // to be filled again
    private long _written, _end = long.MaxValue, _head;
    private int _last;

    public SongStream(string path, bool loop)
    {
        _loop = loop;
        _opening = Task.Run(() =>
        {
            try { _file = SongFile.Open(File.ReadAllBytes(path), path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)); }
            catch (Exception e) { Problem = e is SongException or IOException or UnauthorizedAccessException ? e.Message : $"{e.GetType().Name}: {e.Message}"; }
        });
    }

    /// <summary>Why it can't be played (null: it can, or it isn't known yet).</summary>
    public string Problem { get; private set; }

    /// <summary>The file has been looked at: the rest is known now, or there's a problem.</summary>
    public bool Opened => _opening.IsCompleted;

    public int Channels => _file.Channels;
    public int Rate => _file.Rate;
    public long Length => _file.Length;
    public string Title => _file.Title;
    public string Artist => _file.Artist;

    /// <summary>Short enough to be handed over in one piece, which the engine then repeats by itself.</summary>
    public bool Whole => Length <= (long)ShortSeconds * Rate;

    /// <summary>How many samples of each channel the engine has to have room for.</summary>
    public int Room => Whole ? (int)Length : Piece * Round;

    /// <summary>Enough is there to begin.</summary>
    public bool Begun => _written >= (Whole ? 1 : 2);

    /// <summary>A song that isn't repeated has been played to its end.</summary>
    public bool Over => !Whole && _head >= _end;

    /// <summary>Pieces that came too late to be heard.</summary>
    public int Missed { get; private set; }

    /// <summary>Where the engine is in the round.</summary>
    public void At(int sample)
    {
        int more = sample - _last;
        if (more < 0) more += Room;
        _last = sample;
        _head += more;
        long now = _head / Piece;
        if (Whole || now < _written) return;
        // The game stood still for longer than the round is long. On with the next piece it gets to.
        Missed += (int)(now + 1 - _written);
        _written = now + 1;
    }

    /// <summary>The next piece, if there's room for it and it's ready, and where in the round it goes.</summary>
    public bool Take(out float[] samples, out int at)
    {
        samples = null;
        at = 0;
        if (!Opened || Problem is not null || Whole && _written > 0) return false;
        // The piece before the one being played is left alone too: the engine may be a little behind.
        if (!Whole && _written > _head / Piece + Round - 2) return false;
        if (_next is null)
        {
            var into = _used ?? new float[(Whole ? Room : Piece) * Channels];
            _used = null;
            _next = Task.Run(() => Fill(into));
        }
        if (!_next.IsCompleted) return false;
        if (_next.IsFaulted)
        {
            var e = _next.Exception.InnerException;
            Problem = $"it's broken ({e?.GetType().Name})";
            return false;
        }
        samples = _next.Result;
        _next = null;
        at = Whole ? 0 : (int)(_written % Round) * Piece;
        _written++;
        return true;
    }

    /// <summary>The engine has it: the room can be used for another one.</summary>
    public void Give(float[] samples) => _used = samples;

    private long _read;

    private float[] Fill(float[] to)
    {
        int n = 0, count = to.Length / Channels;
        bool again = false;
        while (n < count)
        {
            int more = _file.Read(to, n * Channels, count - n);
            if (more == 0)
            {
                if (!_loop || Whole || again) break;
                _file.Rewind();
                again = true; // nothing twice in a row: there's nothing in it
                continue;
            }
            again = false;
            n += more;
        }
        if (n < count)
        {
            Array.Clear(to, n * Channels, (count - n) * Channels);
            if (_end == long.MaxValue) _end = _read + n;
        }
        _read += n;
        return to;
    }
}
