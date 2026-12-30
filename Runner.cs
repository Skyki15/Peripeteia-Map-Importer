using System;
using System.Collections.Generic;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// Sits on the map while it's played: puts her at the start again once the game has set her up, then brings in NPCs and
/// items, and puts her back if she falls out of the map.
/// </summary>
public class Runner : MonoBehaviour
{
    public Runner(IntPtr p) : base(p) { }

    // Not the game's business: plain fields of ours, so the game's side doesn't get to see them.
    private Level _level;
    private Vector3 _start;
    private float _yaw;
    private int _frame;
    private Transform _player;
    private List<EnemyController> _hostile;
    private float _turnAt;

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    internal void Begin(Level level)
    {
        _level = level;
        Util.Try("The player start", () =>
        {
            (_start, _yaw) = Things.Start(level);
            Things.PutPlayer(_start, _yaw);
        });
    }

    public void Update()
    {
        if (_level is null) return;
        try { Step(); }
        catch (Exception e) { Util.Warn("map", e); }
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void Step()
    {
        _frame++;
        if (BigMap.Now is { } big)
        {
            big.Tick(Util.Alive(_player) ? _player.position : _start);
            if (_frame % 60 == 1) Util.Try("The camera", big.Reach);
        }
        if (_frame == 5)
        {
            var pm = FindObjectOfType<PlayerMovement>();
            _player = Util.Alive(pm) ? pm.transform : null;
            float off = _player is null ? 0f : (_player.position - _start).magnitude;
            // Something in the game's own start may have moved or turned her.
            Things.PutPlayer(_start, _yaw);
            Plugin.L.LogInfo($"She stands at the start ({_start.x:0.#} {_start.y:0.#} {_start.z:0.#}; was {off:0.0} m off).");
        }
        else if (_frame == 10) Util.Try("The rain", Rain.Check);
        else if (_frame == 15) Util.Try("Placing items", () => Things.PutItems(_level));
        else if (_frame == 20) Util.Try("Placing NPCs", () =>
        {
            _hostile = Things.PutNpcs(_level, transform);
            _turnAt = Time.time + 0.5f;
        });

        if (_frame is 60 or 600) Util.Try("Looking at the picture", () => Plugin.L.LogInfo($"The picture: {Lights.Report()}."));

        if (_hostile is { Count: > 0 } && Time.time >= _turnAt)
        {
            foreach (var ec in _hostile)
                if (Util.Alive(ec)) Util.Try("Turning an NPC hostile", ec.becomeHostileToPlayer);
            _hostile = null;
        }

        if (_frame % 30 == 0 && Util.Alive(_player) && _player.position.y < _level.Bounds.min.y - 20f)
        {
            Plugin.L.LogInfo($"She fell out of the map at {_player.position.x:0.#} {_player.position.z:0.#}: back to the start.");
            Things.PutPlayer(_start, _yaw);
        }
    }
}
