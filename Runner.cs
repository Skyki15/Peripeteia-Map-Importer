using System;
using System.Collections.Generic;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// Sits on the map while it's played: puts her at the start again once the game has set her up, then brings in NPCs and
/// items, and puts her back if she falls out of the map. With a save it waits for the game to load it, and then does
/// what the game can't: the map's own things, and the NPCs' walks.
/// </summary>
public class Runner : MonoBehaviour
{
    public Runner(IntPtr p) : base(p) { }

    // Not the game's business: plain fields of ours, so the game's side doesn't get to see them.
    private Level _level;
    private Vector3 _start, _first;
    private float _yaw;
    private int _frame;
    private Transform _player;
    private List<EnemyController> _hostile;
    private float _turnAt;
    private bool _runs; // she is where she belongs, the map can begin
    private int _loadedAt;
    private int _waited;
    private bool _brought; // she has come from another map with her things

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    internal void Begin(Level level)
    {
        _level = level;
        Util.Try("The player start", () =>
        {
            Physics.SyncTransforms();
            (_start, _yaw) = Things.Start(level);
            // The game puts her where she was when it loads the save, but until then there should be a floor under her.
            _first = Saves.Kept?.At is { } at ? new Vector3(at[0], at[1], at[2]) : _start;
            Things.PutPlayer(_first, _yaw);
        });
    }

    /// <summary>A button or trigger has called these NPCs, items, notes and furniture.</summary>
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    internal void Arrive(List<Thing> things)
    {
        Util.Try("Placing furniture", () => Furniture.Put(_level, things, transform));
        Util.Try("Placing notes", () => Papers.Put(_level, things, transform));
        Util.Try("Placing items", () => Things.PutItems(_level, things));
        Util.Try("Placing NPCs", () => PutNpcs(things));
        Util.Try("Filling containers", Boxes.Stock);
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void PutNpcs(List<Thing> things)
    {
        var hostile = Things.PutNpcs(_level, things, transform);
        Turn(hostile);
    }

    /// <summary>They turn on her in a moment, once they have started.</summary>
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void Turn(List<EnemyController> hostile)
    {
        if (hostile.Count == 0) return;
        if (_hostile is null) _hostile = hostile;
        else _hostile.AddRange(hostile);
        _turnAt = Time.time + 0.5f;
    }

    /// <summary>The level goes, before anything of the next one is there: the player's own saves are the game's again.</summary>
    public void OnDestroy()
    {
        try { Saves.Back(); }
        catch (Exception e) { Plugin.L.LogError($"Putting the game's own saves back failed: {e}"); }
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
            big.Tick(Util.Alive(_player) ? _player.position : _first);
            if (_frame % 60 == 1) Util.Try("The camera", big.Reach);
        }
        if (_frame == 5)
        {
            var pm = FindObjectOfType<PlayerMovement>();
            _player = Util.Alive(pm) ? pm.transform : null;
        }
        if (Saves.Resume is null) FromStart(); else FromSave();

        if (_runs && Parts.Any) Parts.Tick(_player);
        if (_runs) Talks.Tick();
        if (_runs) Music.Tick(_player);
        if (_runs) Actions.Tick();
        if (_runs) Things.Tick();
        if (_runs) Squads.Tick();
        if (_runs) Notes.Tick();
        if (_runs) Boxes.Tick();
        if (_runs) Hacks.Tick();
        if (_runs) Panes.Tick();
        if (_runs) Journal.Tick();

        if (_frame is 60 or 600) Util.Try("Looking at the picture", () => Plugin.L.LogInfo($"The picture: {Lights.Report()}."));

        if (_hostile is { Count: > 0 } && Time.time >= _turnAt)
        {
            foreach (var ec in _hostile)
                if (Util.Alive(ec)) Util.Try("Turning an NPC hostile", ec.becomeHostileToPlayer);
            _hostile = null;
        }

        if (_runs && _frame % 30 == 0 && Util.Alive(_player) && _player.position.y < _level.Bounds.min.y - 20f)
        {
            Plugin.L.LogInfo($"She fell out of the map at {_player.position.x:0.#} {_player.position.z:0.#}: back to the start.");
            Things.PutPlayer(_start, _yaw);
        }
    }

    /// <summary>The map from the beginning.</summary>
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void FromStart()
    {
        if (_frame == 5)
        {
            float off = _player is null ? 0f : (_player.position - _start).magnitude;
            // Something in the game's own start may have moved or turned her.
            Things.PutPlayer(_start, _yaw);
            Plugin.L.LogInfo($"She stands at the start ({_start.x:0.#} {_start.y:0.#} {_start.z:0.#}; was {off:0.0} m off).");
        }
        else if (_frame == 8 && Carry.On)
        {
            // Before the map's own things are placed: until then the game thinks of every item as being on its way.
            bool done = true;
            if (!Util.Try("Unpacking her things", () => done = Carry.Unpack())) done = true;
            else if (done) _brought = true;
            if (!done && ++_waited < 600) _frame--;
            else if (!done)
            {
                Plugin.L.LogError("Her inventory didn't start, so her things are lost.");
                Util.Try("Leaving her things behind", Carry.Drop);
            }
        }
        else if (_frame == 10) Util.Try("The rain", Rain.Check);
        else if (_frame == 12) Util.Try("Placing furniture", () => Furniture.Put(_level, Things.AtOnce(_level), transform)); // before the items, which may lie on it
        else if (_frame == 15) Util.Try("Placing items", () => Things.PutItems(_level, Things.AtOnce(_level)));
        else if (_frame == 20) Util.Try("Placing NPCs", () => PutNpcs(Things.AtOnce(_level)));
        else if (_frame == 25) Util.Try("Filling containers", Boxes.Stock);
        else if (_frame == 30) Util.Try("Placing notes", () => Papers.Put(_level, Things.AtOnce(_level), transform)); // the furniture they may lie on stands by now
        else if (_frame == 40)
        {
            if (Carry.Busy) _frame--; // nothing is saved before she has everything back
            else
            {
                if (!_brought) Util.Try("Her money", () => Boxes.Money(_level));
                Util.Try("Switching on saving", Saves.Allow);
                if (_brought) Util.Try("Saving at the start", Saves.Auto);
            }
        }
        if (_frame > 5) _runs = true;
    }

    /// <summary>The map as it was when it was saved.</summary>
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void FromSave()
    {
        if (!Saves.Done)
        {
            if (_frame < 900) return;
            Plugin.L.LogError($"The game didn't load the save '{Saves.Resume}'. The map starts from the beginning.");
        }
        else if (!Saves.Worked) Plugin.L.LogError($"The save '{Saves.Resume}' couldn't be loaded. The map starts from the beginning.");
        else
        {
            if (_loadedAt == 0) _loadedAt = _frame;
            if (_frame == _loadedAt + 5)
            {
                Util.Try("The rain", Rain.Check);
                Util.Try("The NPCs' walks", () => Turn(Things.Restore(_level, transform)));
                Util.Try("Filling new containers", Boxes.Stock);
                Util.Try("The journal", Journal.Restore);
                Util.Try("Her notes", Notes.Restore);
                var at = Util.Alive(_player) ? _player.position : default;
                Plugin.L.LogInfo($"'{Saves.Resume}' loaded, she stands at {at.x:0.#} {at.y:0.#} {at.z:0.#}.");
                _runs = true;
            }
            if (_frame < _loadedAt + 25) return;
            Util.Try("Switching on saving", Saves.Allow);
            Saves.Resume = null;
            _frame = Math.Max(_frame, 100); // past everything a fresh start does
            return;
        }
        Saves.Resume = null;
        _frame = 4;
    }
}
