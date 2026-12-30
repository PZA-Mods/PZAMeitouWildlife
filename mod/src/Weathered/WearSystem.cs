// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The world system (simulation thread, serial SlowWorld): once a game minute it reads what each player character went through (ground,
// movement, a dust storm, rain, water, a bed, a roof, hits taken) and steps the wear of every item it wears; it also works out the steady
// look of NPCs near the camera (single player) or near every seat's characters (a server with no camera, Anchors). It publishes the result for the frame (WeatheredMod.Frame, host thread), which draws it with
// ModContext.Tint. It saves the player characters' wear with the game (IModSaveData). Display only: nothing here changes the world, and
// nothing is hashed (it is not IStateHashed).
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Ground;

namespace PZA.Weathered.Meitou;

public sealed class WearSystem(IGroundTypes? grounds) : ICombatHitObserver, IModSaveData, ISnapshotSource, IWorldReady
{
    /// <summary>What the frame draws: the people and the game's id of each (People[i].Key = i + 1).</summary>
    public sealed record Published(IReadOnlyList<Planner.Person> People, IReadOnlyList<CharacterId> Ids, long Generation,
        IReadOnlyList<Patches.Item> Patches);

    /// <summary>The newest result, swapped whole (the frame reads it without a lock).</summary>
    public static volatile Published? Latest;

    /// <summary>The camera's target, set by the frame (host thread); NPCs within NpcReach of it get their look. A torn read is harmless.</summary>
    public static Vector3 Focus;

    /// <summary>When the frame last set <see cref="Focus"/> (Environment.TickCount64; 0: never). A world with no frame in its process (a
    /// dedicated server, the hidden server behind the Host button) works NPC looks out round every seat's characters instead.</summary>
    public static long FocusSetAt;

    /// <summary>How long a frame's focus counts (real time).</summary>
    public const long FocusAliveMs = 3000;

    /// <summary>Whether a frame set the focus lately: a game with a camera (single player) keeps today's camera focus.</summary>
    public static bool CameraFocus => Volatile.Read(ref FocusSetAt) is var at and not 0 && Environment.TickCount64 - at < FocusAliveMs;

    /// <summary>At most this many characters round which NPC looks are worked out on a server.</summary>
    public const int MaxAnchors = 256;

    public const float StepHours = 1f / 60f;   // one game minute

    /// <summary>Test runs only: wear hours per game hour, from PZA_WEATHERED_TIMESCALE (1..500, logged at start; never a setting).</summary>
    public static float TimeScale = 1f;
    public const float NpcReach = 120f * 10f;  // world units (10 a metre): 120 m

    static long s_generation;
    readonly long _generation = Interlocked.Increment(ref s_generation);
    readonly WearStore _store = new();
    readonly List<CharacterId> _hits = [];
    double _last = double.NaN;
    double _forgotDay = double.NaN;
    bool _failed;
    volatile TintView? _view;
    long _serial;
    int _loggedHour = int.MinValue;

    public WearStore Store => _store;

    /// <summary>This world's switch (`weathered on|off`, admin), saved with the world after the wear; on for a world saved before 0.2.1.</summary>
    public bool WorldOn { get; set; } = true;

    /// <summary>What `weathered status` says of the newest world in this process (immutable; the console reads it on the host's thread).</summary>
    public sealed record StatusInfo(bool WorldOn, int Kept, double GameHour, int People, int Tints, bool Seats, int Anchors);

    /// <summary>One player character's kept wear, for `weathered show` (immutable).</summary>
    public sealed record ShownCharacter(CharacterId Id, string Name, IReadOnlyList<(Slot Slot, string Item, Wear Wear)> Slots);

    public static volatile StatusInfo? Info;
    public static volatile IReadOnlyList<ShownCharacter>? Shown;

    const uint SwitchMagic = 0x4F575A50;   // "PZWO": the world's on/off after the wear records

    /// <summary>The admin commands (`weathered on|off|reset|reload|show`), run here on the simulation thread (inputs phase, serial).</summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (!Admin.PendingReplies.IsEmpty) Admin.Drain(world);
        foreach (var c in commands)
            if (c is PzaAdminCommand { Key: Admin.Key } admin)
            {
                try { Admin.Run(this, world, admin); }
                catch (Exception e) { Log.Exception("admin", e); }
            }
    }

    /// <summary>Clears the kept wear (`weathered reset --yes`); the next wear step starts every worn item clean. Returns how many were kept.</summary>
    public int Reset()
    {
        int n = _store.Count;
        _store.Clear();
        Shown = [];
        return n;
    }

    public void HitResolved(World world, in CombatHit hit)
    {
        if (_hits.Count < 4096) _hits.Add(hit.Victim);
    }

    public void SlowWorld(World world)
    {
        if (_failed) return;
        try
        {
            if (!WeatheredMod.Settings.On || !WorldOn)
            {
                Latest = null;
                _view = null;
                _hits.Clear();
                Info = new StatusInfo(WorldOn, _store.Count, world.GameHours, 0, 0, !CameraFocus, 0);
                return;
            }
            double now = world.GameHours;
            if (double.IsNaN(_last) || now < _last) _last = now;   // first tick, or a clock set back: start from here
            float hours = (float)(now - _last);
            if (hours < StepHours) return;
            _last = now;
            Update(world, Math.Min(hours * TimeScale, Rates.MaxHours));
            if (double.IsNaN(_forgotDay) || now - _forgotDay >= 24)
            {
                _forgotDay = now;
                var kept = world.LastingIds.KeptIds();
                int gone = _store.Forget(id => kept.Contains(new LastingId(id)));
                if (gone > 0) Counters.Add("store.forgot", gone);
            }
        }
        catch (Exception e)
        {
            _failed = true;
            Latest = null;
            _view = null;
            Log.Line("stops for this world: " + e.GetType().Name + ": " + e.Message);
        }
    }

    void Update(World world, float hours)
    {
        var preset = Preset.Named(WeatheredMod.Settings.Look);
        var hitCount = new Dictionary<CharacterId, int>();
        foreach (var v in _hits) hitCount[v] = hitCount.GetValueOrDefault(v) + 1;
        _hits.Clear();

        var table = world.Characters;
        var hot = table.Previous;
        var people = new List<Planner.Person>();
        var ids = new List<CharacterId>();
        var shown = new List<ShownCharacter>();
        var patches = new List<Patches.Item>();   // for the patchy look (every worn item, no cap)
        bool seats = !CameraFocus;
        var anchors = Anchors(table, hot);
        int hour = world.Hour;
        bool day = hour >= 7 && hour < 19;
        for (int slot = 0; slot < hot.Length; slot++)
        {
            ref readonly var h = ref hot[slot];
            if (!h.Alive || table.Cold(slot) is not { } cold || cold.Inventory is not { } inv) continue;
            var id = table.IdOf(slot);
            var pos = h.Position;
            bool player = cold.IsPlayer;
            if (!player && (!WeatheredMod.Settings.Npcs || !Near(pos, anchors, NpcReach))) continue;

            bool indoors = grounds?.Building(pos, true) is not null;
            var ground = indoors ? Ground.Floor : GroundOf(grounds?.Terrain(pos.X, pos.Z));
            var tints = new List<(Slot, Vector3, float)>();
            if (player)
            {
                var e = new Exposure
                {
                    Ground = ground,
                    Move = MoveOf(h.Velocity, h.WalkSpeed),
                    Storm = cold.Weather == WeatherAffecting.DustStorm ? WearCore.Unit(cold.WeatherStrength) * (1f - WearCore.Unit(cold.WeatherProtection)) : 0f,
                    Rain = cold.Weather is WeatherAffecting.Rain or WeatherAffecting.Acid && world.Weather?.At(pos.X, pos.Z) is { } here ? WearCore.Unit(here.Wetness) : 0f,
                    Wade = cold.WaterState switch { 0 => 0f, 1 => 0.3f, 2 => 0.95f, _ => 2.0f },
                    Indoors = indoors,
                    Resting = cold.InSomething == global::Meitou.Simulation.Locks.HeldState.Bed,
                    Hits = hitCount.GetValueOrDefault(id),
                    Sun = day && !indoors,
                };
                Counters.Add("ground." + ground.ToString().ToLowerInvariant());
                ulong owner = world.LastingIds.GetOrGive(id).Value;
                var worn = new HashSet<Slot>();
                foreach (var item in inv.Items)
                {
                    if (SlotOf(item.Section) is not { } s || !worn.Add(s)) continue;
                    var entry = _store.Wearing(owner, s, item.Record, Counters.Add, item);
                    entry.Wear = WearCore.Step(entry.Wear, e, s, hours, preset, r => Counters.Add("rule." + r));
                    var (c, share) = WearCore.Tint(entry.Wear, preset);
                    tints.Add((s, c, share));
                    patches.Add(new Patches.Item(ids.Count + 1, s, global::PZA.Weathered.Meitou.Patches.Value(entry.Wear, s, preset, (byte)((owner * 31) + (ulong)s))));
                }
                foreach (var s in Enum.GetValues<Slot>())
                    if (!worn.Contains(s) && _store.TryGet(owner, s, out _)) _store.Empty(owner, s);   // taken off: the next item there starts its own
                if (shown.Count < 512)
                    shown.Add(new ShownCharacter(id, cold.Name, worn.Order().Where(s => _store.TryGet(owner, s, out _))
                        .Select(s => { _store.TryGet(owner, s, out var en); return (s, en.Item, en.Wear); }).ToArray()));
            }
            else
            {
                ulong seed = Fnv(cold.RecordId + "|" + cold.Name);
                bool townsfolk = indoors || ground is Ground.Floor;
                var worn = new HashSet<Slot>();
                foreach (var item in inv.Items)
                {
                    if (SlotOf(item.Section) is not { } s || !worn.Add(s)) continue;
                    var npc = WearCore.Npc(ground, s, seed ^ (ulong)s, townsfolk);
                    var (c, share) = WearCore.Tint(npc, preset);
                    tints.Add((s, c, share));
                    patches.Add(new Patches.Item(ids.Count + 1, s, global::PZA.Weathered.Meitou.Patches.Value(npc, s, preset, (byte)(seed + (ulong)s))));
                }
                Counters.Add("npc.looked");
            }
            if (tints.Count == 0) continue;
            ids.Add(id);
            people.Add(new Planner.Person(ids.Count, player, pos, tints));
        }
        Latest = new Published(people, ids, _generation, patches);
        Shown = shown.ToArray();
        int planned = 0;
        if (WeatheredMod.NetRegistered)
        {
            // what a server sends its players: the same Planner, round the same anchors, so at most Planner.MaxTargets tints
            var view = TintView.Of(people, ids, Planner.Plan(people, anchors, NpcReach), _generation, ++_serial);
            _view = view;
            planned = view.Tints;
            Counters.Add("extra.made");
            if (view.Tints >= Planner.MaxTargets) Counters.Add("extra.capped");
        }
        int logHour = (int)Math.Floor(world.GameHours);
        if (logHour != _loggedHour)
        {
            _loggedHour = logHour;
            foreach (var line in _store.Items.GroupBy(i => i.Key.Owner).Take(4)
                         .Select(g => $"wear {g.Key:x}: " + string.Join(", ", g.OrderBy(i => i.Key.Slot).Select(i =>
                             $"{i.Key.Slot} d{i.Value.Wear.Dust:0.00} g{i.Value.Wear.Grime:0.00} f{i.Value.Wear.Fade:0.00}"))))
                Log.Line($"[game hour {logHour}] {line}");
        }
        Info = new StatusInfo(WorldOn, _store.Count, world.GameHours, people.Count, planned, seats, seats ? anchors.Count : 0);
        Counters.Add("update");
        if (!CameraFocus) Log.Tick(people.Sum(p => p.Slots.Count));   // no frame in this process (a server): the counter line comes from here
    }

    /// <summary>
    /// Where NPC looks are worked out round. With a camera (a frame set <see cref="Focus"/> lately: single player) the camera's target, as
    /// before. Without one (a dedicated server, the Host button's hidden server) every seat's characters: the characters of the human factions
    /// (CharacterCold.IsPlayer marks every seat's faction's characters, clans included), at most <see cref="MaxAnchors"/>.
    /// </summary>
    static List<Vector3> Anchors(CharacterTable table, ReadOnlySpan<CharacterHot> hot)
    {
        if (CameraFocus) { Counters.Add("focus.camera"); return [Focus]; }
        var list = new List<Vector3>();
        for (int slot = 0; slot < hot.Length && list.Count < MaxAnchors; slot++)
            if (hot[slot].Alive && table.Cold(slot) is { IsPlayer: true }) list.Add(hot[slot].Position);
        Counters.Add("focus.seats");
        return list;
    }

    /// <summary>Whether <paramref name="pos"/> is within <paramref name="reach"/> of any anchor (on the ground plane).</summary>
    public static bool Near(Vector3 pos, IReadOnlyList<Vector3> anchors, float reach)
    {
        foreach (var a in anchors)
            if (Vector2.Distance(new(pos.X, pos.Z), new(a.X, a.Z)) <= reach) return true;
        return false;
    }

    public static Ground GroundOf(GroundType? t) => t switch
    {
        GroundType.Sand => Ground.Sand,
        GroundType.Dirt => Ground.Dirt,
        (GroundType)9 => Ground.Ash,     // GroundType.Ash by value: named since Meitou 0.53.0
        GroundType.Grass => Ground.Grass,
        GroundType.Mud => Ground.Swamp,
        GroundType.Snow => Ground.Rock,
        GroundType.Concrete or GroundType.Wood or GroundType.Metal => Ground.Floor,
        GroundType.Water => Ground.None,
        null => Ground.Dirt,     // no ground types (an older game, a test world): plain dirt
        _ => Ground.Dirt,
    };

    /// <summary>The worn section an item lies in, as our slot; null for weapons, the grid and anything else.</summary>
    public static Slot? SlotOf(string? section) => section switch
    {
        "head" => Slot.Hat,
        "armour" => Slot.Body,
        "shirt" => Slot.Shirt,
        "legs" => Slot.Legs,
        "boots" => Slot.Boots,
        "belt" => Slot.Belt,
        "backpack_attach" => Slot.Backpack,
        _ => null,
    };

    /// <summary>The engine's slot for a tint target.</summary>
    public static AttachSlot AttachOf(Slot s) => s switch
    {
        Slot.Hat => AttachSlot.Hat,
        Slot.Body => AttachSlot.Body,
        Slot.Shirt => AttachSlot.Shirt,
        Slot.Legs => AttachSlot.Legs,
        Slot.Boots => AttachSlot.Boots,
        Slot.Belt => AttachSlot.Belt,
        Slot.Backpack => AttachSlot.Backpack,
        _ => AttachSlot.None,
    };

    /// <summary>0 standing, 1 walking, 1.6 running, from the speed over the character's walking speed.</summary>
    public static float MoveOf(Vector3 velocity, float walkSpeed)
    {
        float v = new Vector2(velocity.X, velocity.Z).Length();
        if (!float.IsFinite(v) || v <= 0f) return 0f;
        float walk = float.IsFinite(walkSpeed) && walkSpeed > 0f ? walkSpeed : v;
        float r = v / walk;
        return r < 0.15f ? 0f : r < 1.3f ? 1f : 1.6f;
    }

    static ulong Fnv(string s)
    {
        ulong h = 1469598103934665603UL;
        foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
        return h;
    }

    /// <summary>
    /// The tints for the players of a server (ISnapshotSource, published with every snapshot: the hub sends the newest snapshot at most every
    /// 200 ms, so a view left out of one would be lost). Only while the net shim registered its codec (Meitou 0.27.1+); an empty view while
    /// the mod is off, so the players' tints go too. A single player's world encodes no extras: the view stays on the machine, unused.
    /// </summary>
    public object? Publish(World world)
    {
        if (!WeatheredMod.NetRegistered || _failed) return null;
        if (!WeatheredMod.Settings.On || !WorldOn) return TintView.Off;
        return _view ?? TintView.Empty;
    }

    /// <summary>The wear records (WearStore), then the world's switch (a 0.2.0 reader stops after the records and never reads it).</summary>
    public void Write(Stream stream)
    {
        _store.Write(stream);
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(SwitchMagic);
        w.Write((byte)(WorldOn ? 1 : 0));
    }

    /// <summary>Whether the loaded save held our own wear (then the old mod's file is left alone).</summary>
    bool _read;

    /// <summary>The first load after Weathered Gear moved into Wildlife: its wear comes from the old mod's file in the save (OldSave.cs).</summary>
    public void Ready(World world, bool fromSave)
    {
        if (_read || !fromSave || world.Start.SaveFolder is not { } folder) return;
        TakeOld(OldSave.PathIn(folder));
    }

    /// <summary>Reads the old mod's file at <paramref name="path"/>; anything wrong leaves the wear clean, with one line.</summary>
    public bool TakeOld(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > OldSave.MaxBytes) return false;
            if (OldSave.Wear(File.ReadAllBytes(path), out string? why) is not { } data)
            {
                Log.Line($"save: the old Weathered Gear file was not read ({why}); worn items start clean");
                return false;
            }
            using var stream = new MemoryStream(data);
            Read(stream);
            Log.Line($"save: took over {_store.Count} worn items' wear from the old Weathered Gear mod; saved with Wildlife from now on");
            Counters.Add("save.carried");
            return true;
        }
        catch (Exception e)
        {
            Log.Line($"save: the old Weathered Gear file was not read ({e.GetType().Name}: {e.Message}); worn items start clean");
            return false;
        }
    }

    public void Read(Stream stream)
    {
        _read = true;
        WorldOn = true;
        if (_store.Read(stream) is { } why) Log.Line("save: kept what read cleanly (" + why + ")");
        else
        {
            try
            {
                using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
                if (r.ReadUInt32() == SwitchMagic && r.ReadByte() is var on && on <= 1) WorldOn = on == 1;
            }
            catch (EndOfStreamException) { }   // a save from 0.2.0: on
        }
        Log.Line($"save: {_store.Count} worn items' wear loaded; this world's wear is {(WorldOn ? "on" : "OFF (weathered on turns it back on)")}");
    }
}
