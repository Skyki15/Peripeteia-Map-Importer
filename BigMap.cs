using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// A map too big to be loaded at once (.blocks), in squares. The squares around her are there in full and solid; they are
/// read while she walks and put together a little in every frame. Of all others only the outer walls are shown, the
/// farthest in plain colours, with flat trees. Those stay loaded: they are few enough for the whole map.
/// </summary>
internal sealed class BigMap
{
    /// <summary>The big map being played, or null.</summary>
    public static BigMap Now { get; private set; }

    // Metres from her to the edge of a square: from where it's loaded and where it's dropped again, and where its outer
    // walls lose and get back their textures. The gap keeps a square from coming and going when she walks to and fro.
    private const float LoadAt = 120f, DropAt = 165f, PlainAt = 620f, TexturedAt = 560f;
    private const float FarClip = 5000f;
    private const double Budget = 3.0;     // milliseconds of work in a frame
    private const int Readers = 3;
    private const int DropAFrame = 25;     // things of old squares thrown away in a frame
    private const float Fast = 15f;        // metres a second; nobody runs that fast, so the walkable ground can wait
    private const float LongFrame = 0.05f; // seconds; longer ones are told in the log, with what was done before them
    private const int MostTold = 60;

    private enum Stage { Out, Reading, Placing, In }

    private sealed class Square
    {
        public Block Block;
        public Stage Stage;
        public float Gap;
        public bool Solid, Plain;
        public GameObject Rest, Walls, Colours, Near, Hard; // ground and trees, textured walls, plain walls; and up close
        public Task<Parts> Reading;
        public readonly List<Mesh> Seen = new(), Ground = new();
        public readonly List<Object> Own = new(); // its own ground texture and material
        public readonly List<int> OwnLooks = new();
        public readonly List<GameObject> Pieces = new(), Blocks = new(); // what is seen and what is solid
    }

    private sealed class Parts
    {
        public List<BlockMesh> Near, Solid;
        public Dictionary<int, byte[]> Pictures;
    }

    private readonly BlockFile _file;
    private readonly List<Square> _squares = new();
    private readonly Dictionary<(int, int), Square> _at = new();
    private readonly Material[] _looks;
    private readonly Texture2D[] _pictures;
    private readonly ConcurrentDictionary<int, bool> _have = new();
    private readonly Queue<Object> _drop = new(), _dropGround = new(); // the second waits until the walkable ground is done
    private Looks _make;
    private Transform _root;
    private Square _placing;
    private IEnumerator<bool> _steps;
    private bool _navOld;
    private float _navAt, _lookAt, _logAt;
    private int _frames;
    private float _slowest;
    private double _work, _workMost;
    private int _came, _went;
    private Vector3 _last;
    private float _speed, _from;
    private int _long, _longNav, _told, _netGc, _gameGc;
    private Did _now, _before;

    /// <summary>What was done in one frame, to find out what a long one comes from.</summary>
    private struct Did
    {
        public int Meshes, Solids, Shown, Left, Switched, Dropped;
        public long Bytes;
        public bool Nav, NavBegan;
        public double Ms;

        public override string ToString() =>
            $"{Meshes} meshes, {Solids} solid, {Bytes / 1048576f:0.#} MB of textures, {Shown} squares shown, {Left} left, {Switched} switched far off, {Dropped} thrown away, walkable ground {(NavBegan ? "begun" : Nav ? "running" : "idle")}, {Ms:0.0} ms";
    }

    // Kept and used again for every mesh: new ones would keep the game's own memory cleaner busy.
    private readonly Il2CppStructArray<Vector3> _p = new(65536), _n = new(65536);
    private readonly Il2CppStructArray<Vector2> _u = new(65536);
    private readonly Il2CppStructArray<int> _t = new(65536 * 6);

    private BigMap(BlockFile file)
    {
        _file = file;
        _looks = new Material[file.Looks.Count];
        _pictures = new Texture2D[file.Pictures.Count];
        foreach (var b in file.Blocks)
        {
            var s = new Square { Block = b, Plain = true };
            _squares.Add(s);
            _at[(b.X, b.Z)] = s;
        }
    }

    /// <summary>Reads what is in the file, and where she starts. The squares come with <see cref="Put"/>.</summary>
    public static (BigMap, Level) Read(MapEntry entry)
    {
        var f = BlockFile.Open(entry.Path);
        var level = new Level { Entry = entry };
        level.Things.Add(new Thing { Class = "info_player_start", At = new Vector3(f.StartX, f.StartY, f.StartZ), Yaw = f.StartYaw });
        level.Things.Add(new Thing { Class = "light_sun", Yaw = f.SunYaw });
        level.Bounds.SetMinMax(new Vector3(f.MinX, f.MinY, f.MinZ), new Vector3(f.MaxX, f.MaxY, f.MaxZ));
        return (new BigMap(f), level);
    }

    /// <summary>Another level is loaded: nothing of this one may go on.</summary>
    public static void Stop()
    {
        var m = Now;
        Now = null;
        if (m is null) return;
        if (Util.Alive(m._cam)) m._cam.farClipPlane = m._clip;
        foreach (var s in m._squares)
        {
            foreach (var o in s.Seen) m._drop.Enqueue(o);
            foreach (var o in s.Ground) m._drop.Enqueue(o);
            foreach (var o in s.Own) m._drop.Enqueue(o);
        }
        while (m._dropGround.Count > 0) Kill(m._dropGround.Dequeue());
        while (m._drop.Count > 0) Kill(m._drop.Dequeue());
    }

    /// <summary>The whole map from afar and the squares around the start, behind the loading screen.</summary>
    public void Put(Transform root, Vector3 start)
    {
        Now = this;
        _root = root;
        _make = new Looks(_ => null);
        var w = Stopwatch.StartNew();

        var far = _squares.Select(s => Task.Run(() => (Middle: _file.Read(s.Block.Middle, false), Far: _file.Read(s.Block.Far, false)))).ToArray();
        int meshes = 0;
        long triangles = 0;
        for (int i = 0; i < far.Length; i++)
        {
            var s = _squares[i];
            var (middle, plain) = far[i].Result;
            far[i] = null;
            s.Rest = Group($"{s.Block.X} {s.Block.Z} afar", root, true);
            s.Walls = Group("walls", s.Rest.transform, false);
            s.Colours = Group("colours", s.Rest.transform, true);
            foreach (var m in middle) Show(m, s.Walls.transform, false, null);
            foreach (var m in plain) Show(m, (m.Look == 2 ? s.Colours : s.Rest).transform, false, null);
            meshes += middle.Count + plain.Count;
            triangles += middle.Sum(m => m.Indices / 3L) + plain.Sum(m => m.Indices / 3L);
        }
        long afar = w.ElapsedMilliseconds;

        Fence(root);
        Measure(start);
        See();
        var first = _squares.Where(s => s.Gap < LoadAt).OrderBy(s => s.Gap).ToList();
        foreach (var s in first) Begin(s);
        foreach (var s in first)
        {
            s.Reading.Wait();
            for (var steps = Place(s, s.Reading.Result); steps.MoveNext();) { }
        }
        Physics.SyncTransforms();
        long near = w.ElapsedMilliseconds;
        Util.Try("The walkable ground", () => Nav.Follow(Solids(out var around), around, true));
        Plugin.L.LogInfo($"Big map: {_squares.Count} squares of {_file.Size:0} m; from afar {meshes} pieces with {triangles} triangles in {afar} ms; {first.Count} squares around the start in {near - afar} ms, walkable ground in {w.ElapsedMilliseconds - near} ms. {Kinds()}");
    }

    /// <summary>Every frame: finds out which squares are wanted and does a few milliseconds of the work.</summary>
    public void Tick(Vector3 her)
    {
        var watch = Stopwatch.StartNew();
        float now = Time.unscaledTime;
        Watch(now, her);
        if (now >= _lookAt)
        {
            float dx = her.x - _last.x, dz = her.z - _last.z;
            _speed = (float)Math.Sqrt(dx * dx + dz * dz) / Math.Max(0.25f, now - _lookAt + 0.25f);
            _last = her;
            _lookAt = now + 0.25f;
            Measure(her);
            Sort();
            See();
        }

        bool safe = !_at.TryGetValue(Cell(her), out var under) || under.Solid;
        if (!safe)
        {
            // She was put somewhere else, or was faster than the disk: better a short halt than a fall through the ground.
            if (under.Stage == Stage.Out) Begin(under);
            Util.Try("Reading the square she's in", () => under.Reading?.Wait(2000));
        }
        if (_steps is null) Next(safe ? null : under);
        else if (!safe && _placing != under)
        {
            Finish();
            Next(under);
        }
        while (_steps is not null && (watch.Elapsed.TotalMilliseconds < Budget || !safe && _placing == under && !under.Solid))
            if (!_steps.MoveNext())
            {
                _steps = null;
                _placing = null;
                Next(null);
            }

        for (int i = 0; i < DropAFrame && _drop.Count > 0; i++, _now.Dropped++) Kill(_drop.Dequeue());
        for (int i = 0; i < DropAFrame && _dropGround.Count > 0 && _drop.Count == 0 && !Nav.Busy; i++, _now.Dropped++) Kill(_dropGround.Dequeue());

        Nav.Step();
        _now.Nav = Nav.Busy;
        // Nothing walks where she only flies past.
        if (_navOld && !Nav.Busy && _steps is null && now >= _navAt && _speed < Fast)
        {
            _navOld = false;
            _navAt = now + 2f;
            _now.NavBegan = true;
            Util.Try("The walkable ground", () => Nav.Follow(Solids(out var around), around, false));
        }

        double ms = watch.Elapsed.TotalMilliseconds;
        _now.Ms = ms;
        _work += ms;
        if (ms > _workMost) _workMost = ms;
        Report(now, her);
    }

    // ------------------------------------------------------------------ which squares

    private (int, int) Cell(Vector3 p) => ((int)Math.Floor((p.x - _file.OriginX) / _file.Size), (int)Math.Floor((p.z - _file.OriginZ) / _file.Size));

    private void Measure(Vector3 her)
    {
        float size = _file.Size;
        foreach (var s in _squares)
        {
            float x0 = _file.OriginX + s.Block.X * size, z0 = _file.OriginZ + s.Block.Z * size;
            float dx = Math.Max(0f, Math.Max(x0 - her.x, her.x - x0 - size)), dz = Math.Max(0f, Math.Max(z0 - her.z, her.z - z0 - size));
            s.Gap = (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }

    private void Sort()
    {
        int reading = 0;
        List<Square> wanted = null;
        foreach (var s in _squares)
        {
            if (s.Stage == Stage.Reading) reading++;
            if (s.Stage == Stage.Out && s.Gap < LoadAt) (wanted ??= new()).Add(s);
            else if (s.Stage != Stage.Out && s.Gap > DropAt && s != _placing) Leave(s);
        }
        if (wanted is null || reading >= Readers) return;
        wanted.Sort((a, b) => a.Gap.CompareTo(b.Gap));
        for (int i = 0; i < wanted.Count && reading < Readers; i++, reading++) Begin(wanted[i]);
    }

    /// <summary>Textures or plain colours on the walls of far squares.</summary>
    private void See()
    {
        foreach (var s in _squares)
        {
            bool plain = s.Gap > (s.Plain ? TexturedAt : PlainAt);
            if (plain == s.Plain) continue;
            s.Plain = plain;
            _now.Switched++;
            s.Walls.SetActive(!plain);
            s.Colours.SetActive(plain);
        }
    }

    private void Begin(Square s)
    {
        s.Stage = Stage.Reading;
        s.Reading = Task.Run(() =>
        {
            var p = new Parts { Near = _file.Read(s.Block.Near, false), Solid = _file.Read(s.Block.Solid, true), Pictures = new() };
            foreach (var m in p.Near)
            {
                int k = _file.Looks[m.Look].Picture;
                if (!_have.ContainsKey(k) && !p.Pictures.ContainsKey(k)) p.Pictures[k] = _file.Bytes(_file.Pictures[k].At, _file.Pictures[k].Length);
            }
            return p;
        });
    }

    /// <summary>The nearest square that has been read is put together next.</summary>
    private void Next(Square first)
    {
        Square best = first is { Stage: Stage.Reading, Reading.IsCompleted: true } ? first : null;
        if (best is null)
            foreach (var s in _squares)
                if (s.Stage == Stage.Reading && s.Reading.IsCompleted && (best is null || s.Gap < best.Gap)) best = s;
        if (best is null) return;
        if (best.Reading.IsFaulted)
        {
            // Not tried again: the file is broken there.
            Plugin.L.LogError($"The square {best.Block.X} {best.Block.Z} can't be read: {best.Reading.Exception?.GetBaseException().Message}");
            best.Stage = Stage.In;
            best.Solid = true;
            best.Reading = null;
            return;
        }
        _placing = best;
        _steps = Place(best, best.Reading.Result);
    }

    private void Finish()
    {
        while (_steps.MoveNext()) { }
        _steps = null;
        _placing = null;
    }

    private IEnumerator<bool> Place(Square s, Parts parts)
    {
        s.Stage = Stage.Placing;
        s.Reading = null;
        s.Hard = Group($"{s.Block.X} {s.Block.Z} solid", _root, true);
        s.Near = Group($"{s.Block.X} {s.Block.Z}", _root, false);
        foreach (var m in parts.Solid)
        {
            var mesh = Make(m, true);
            s.Ground.Add(mesh);
            _now.Solids++;
            var go = Group("solid", s.Hard.transform, true);
            s.Blocks.Add(go);
            var c = go.AddComponent<MeshCollider>();
            // Less thorough than Unity's own setting (corners are joined already), which makes it several times as fast.
            c.cookingOptions = MeshColliderCookingOptions.UseFastMidphase | MeshColliderCookingOptions.EnableMeshCleaning;
            c.sharedMesh = mesh;
            go.AddComponent<FootstepEmitter>();
            yield return true;
        }
        s.Solid = true;
        _navOld = true;
        foreach (var m in parts.Near)
        {
            Show(m, s.Near.transform, true, s, parts.Pictures);
            yield return true;
        }
        s.Near.SetActive(true);
        s.Rest.SetActive(false);
        s.Stage = Stage.In;
        _came++;
        _now.Shown++;
    }

    private void Leave(Square s)
    {
        if (s.Stage == Stage.Reading) { s.Stage = Stage.Out; s.Reading = null; return; }
        s.Rest.SetActive(true);
        // Hidden at once, thrown away bit by bit: first the pieces, then what they were made of.
        if (Util.Alive(s.Near)) s.Near.SetActive(false);
        foreach (var o in s.Pieces) _drop.Enqueue(o);
        foreach (var o in s.Blocks) _drop.Enqueue(o);
        if (s.Near is not null) _drop.Enqueue(s.Near);
        if (s.Hard is not null) _drop.Enqueue(s.Hard);
        s.Near = s.Hard = null;
        s.Pieces.Clear();
        s.Blocks.Clear();
        foreach (var o in s.Seen) _drop.Enqueue(o);
        foreach (var o in s.Ground) _dropGround.Enqueue(o);
        foreach (var o in s.Own) _drop.Enqueue(o);
        // They still wait to be thrown away: if she turns round, the square must get new ones, not these.
        foreach (int i in s.OwnLooks)
        {
            _looks[i] = null;
            _pictures[_file.Looks[i].Picture] = null;
        }
        s.OwnLooks.Clear();
        s.Seen.Clear();
        s.Ground.Clear();
        s.Own.Clear();
        s.Solid = false;
        s.Stage = Stage.Out;
        _navOld = true;
        _went++;
        _now.Left++;
    }

    // ------------------------------------------------------------------ making things

    private static GameObject Group(string name, Transform parent, bool on)
    {
        var go = new GameObject(name) { layer = 0 };
        go.transform.SetParent(parent, false);
        if (!on) go.SetActive(false);
        return go;
    }

    private void Show(BlockMesh m, Transform parent, bool near, Square owner, Dictionary<int, byte[]> read = null)
    {
        var mesh = Make(m, false);
        if (owner is null) Made.Add(mesh);
        else owner.Seen.Add(mesh);
        var go = Group(_file.Looks[m.Look].Name, parent, true);
        owner?.Pieces.Add(go);
        _now.Meshes++;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = Look(m.Look, owner, read);
        r.lightProbeUsage = LightProbeUsage.Off;
        if (!near) r.shadowCastingMode = ShadowCastingMode.Off;
    }

    private Mesh Make(BlockMesh m, bool solid)
    {
        var mesh = new Mesh { name = "Map block", hideFlags = HideFlags.DontSave };
        Copy(m.Points, m.Corners * 3, _p.Pointer);
        mesh.SetVertices(_p, 0, m.Corners);
        if (!solid)
        {
            Copy(m.Normals, m.Corners * 3, _n.Pointer);
            mesh.SetNormals(_n, 0, m.Corners);
            Copy(m.Uvs, m.Corners * 2, _u.Pointer);
            mesh.SetUVs(0, _u, 0, m.Corners);
        }
        Copy(m.Triangles, m.Indices, _t.Pointer);
        mesh.SetTriangles(_t, 0, m.Indices, 0, true, 0);
        if (!solid) mesh.UploadMeshData(true);
        return mesh;
    }

    /// <summary>Into an array of the game's: its content starts behind a head of four pointers.</summary>
    private static unsafe void Copy(float[] from, int count, IntPtr to)
    {
        fixed (float* p = from) Buffer.MemoryCopy(p, (byte*)to + 4 * IntPtr.Size, count * 4L, count * 4L);
    }

    private static unsafe void Copy(int[] from, int count, IntPtr to)
    {
        fixed (int* p = from) Buffer.MemoryCopy(p, (byte*)to + 4 * IntPtr.Size, count * 4L, count * 4L);
    }

    private Material Look(int i, Square owner, Dictionary<int, byte[]> read)
    {
        if (Util.Alive(_looks[i])) return _looks[i];
        var l = _file.Looks[i];
        var picture = Picture(l.Picture, read);
        var m = _make.Make(l.Name, picture, l.Holes, Color.white, l.Cutoff);
        _looks[i] = m;
        if (owner is not null && l.Name.StartsWith("ground ", StringComparison.Ordinal))
        {
            // Goes with its square: together these would be the largest part of the map.
            owner.Own.Add(m);
            owner.Own.Add(picture);
            owner.OwnLooks.Add(i);
            _have.TryRemove(l.Picture, out _);
            Made.Forget(m);
        }
        return m;
    }

    private unsafe Texture2D Picture(int i, Dictionary<int, byte[]> read)
    {
        if (Util.Alive(_pictures[i])) return _pictures[i];
        var p = _file.Pictures[i];
        if (read is null || !read.TryGetValue(i, out var data)) data = _file.Bytes(p.At, p.Length);
        var t = new Texture2D(p.Width, p.Height, p.Alpha ? TextureFormat.DXT5 : TextureFormat.DXT1, true, false) { name = "Map " + p.Name, hideFlags = HideFlags.DontSave };
        fixed (byte* b = data) t.LoadRawTextureData((IntPtr)b, data.Length);
        t.wrapMode = p.Clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Trilinear;
        t.anisoLevel = 8;
        t.Apply(false, true);
        _pictures[i] = t;
        _now.Bytes += data.Length;
        _have[i] = true;
        if (!p.Name.StartsWith("ground ", StringComparison.Ordinal)) Made.Add(t);
        return t;
    }

    /// <summary>Walls nobody sees around the whole map.</summary>
    private void Fence(Transform root)
    {
        float x0 = _file.MinX, x1 = _file.MaxX, z0 = _file.MinZ, z1 = _file.MaxZ;
        void Wall(float x, float z, float w, float d)
        {
            var go = Group("edge", root, true);
            var c = go.AddComponent<BoxCollider>();
            c.center = new Vector3(x, 100f, z);
            c.size = new Vector3(w, 400f, d);
        }
        Wall(x0, (z0 + z1) / 2f, 4f, z1 - z0);
        Wall(x1, (z0 + z1) / 2f, 4f, z1 - z0);
        Wall((x0 + x1) / 2f, z0, x1 - x0, 4f);
        Wall((x0 + x1) / 2f, z1, x1 - x0, 4f);
    }

    private List<Mesh> Solids(out Bounds around)
    {
        var list = new List<Mesh>();
        around = default;
        bool any = false;
        foreach (var s in _squares)
        {
            if (!s.Solid) continue;
            foreach (var m in s.Ground)
            {
                list.Add(m);
                if (any) around.Encapsulate(m.bounds);
                else around = m.bounds;
                any = true;
            }
        }
        return list;
    }

    private static void Kill(Object o)
    {
        if (Util.Alive(o)) Object.Destroy(o);
    }

    // ------------------------------------------------------------------ for the log

    private string Kinds()
    {
        long bytes = 0;
        int n = 0;
        for (int i = 0; i < _pictures.Length; i++)
            if (Util.Alive(_pictures[i])) { n++; bytes += _file.Pictures[i].Length; }
        return $"{n} textures ({bytes >> 20} MB)";
    }

    /// <summary>
    /// Was the last frame a long one? Then the log says what was done in it and in the one before: the graphics card's side
    /// is a frame behind. The memory cleaners are counted, because they stop everything while they run.
    /// </summary>
    private void Watch(float now, Vector3 her)
    {
        if (_from == 0f)
        {
            _from = now;
            _last = her;
        }
        float took = Time.unscaledDeltaTime;
        int net = GC.CollectionCount(0), netBig = GC.CollectionCount(2), game = Util.GameCleanings();
        if (took > LongFrame && now > _from + 3f)
        {
            _long++;
            if (_now.Nav || _before.Nav) _longNav++;
            if (_told++ < MostTold)
                Plugin.L.LogInfo($"Long frame: {took * 1000f:0} ms at {her.x:0} {her.y:0} {her.z:0}, {_speed:0} m/s. In it: {_now}. Before it: {_before}. Memory cleaned: {net - _netGc} by the mods ({netBig} big ones so far), {game - _gameGc} by the game.");
        }
        _netGc = net;
        _gameGc = game;
        _before = _now;
        _now = default;
    }

    /// <summary>Twice a minute: how fast the game runs and what the squares cost.</summary>
    private void Report(float now, Vector3 her)
    {
        if (_logAt == 0f) _logAt = now + 30f;
        _frames++;
        _slowest = Math.Max(_slowest, Time.unscaledDeltaTime);
        if (now < _logAt) return;
        int inside = _squares.Count(s => s.Stage == Stage.In), waiting = _squares.Count(s => s.Stage is Stage.Reading or Stage.Placing);
        float seconds = 30f + (now - _logAt);
        Plugin.L.LogInfo($"Big map at {her.x:0} {her.y:0} {her.z:0}: {_frames / seconds:0} frames a second, slowest frame {_slowest * 1000f:0} ms; {inside} squares in ({waiting} on their way, {_came} came, {_went} went), our work {_work / Math.Max(1, _frames):0.00} ms a frame, at most {_workMost:0.0} ms; {_long} long frames, {_longNav} of them with the walkable ground at work ({Nav.Runs} times so far, longest {Nav.Longest:0.0} s). {Kinds()}");
        _long = _longNav = 0;
        _logAt = now + 30f;
        _frames = 0;
        _slowest = 0f;
        _work = _workMost = 0;
    }

    private Camera _cam;
    private float _clip; // the player's own setting, for the next level

    /// <summary>Her camera has to see to the other end of the map; the game's own setting ends much sooner.</summary>
    public void Reach()
    {
        var cam = Camera.main;
        if (!Util.Alive(cam) || cam.farClipPlane >= FarClip) return;
        if (_cam is null) Plugin.L.LogInfo($"Her camera saw {cam.farClipPlane:0} m far, now {FarClip:0} m.");
        _cam = cam;
        _clip = cam.farClipPlane;
        cam.farClipPlane = FarClip;
    }
}
