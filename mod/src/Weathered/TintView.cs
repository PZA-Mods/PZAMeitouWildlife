// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The tints a server sends its players (handoff multiplayer how-to, section 5): WearSystem publishes it as an ISnapshotSource view, the net
// shim (PZAWeathered.Net.dll, Meitou 0.27.1+) registers its codec, and a replica's frame reads it with WorldSnapshot.Extra<TintView>() and draws
// it through the same Planner as single player. Immutable once made. Already capped at Planner.MaxTargets tints by the server's own plan, and
// rounded as the engine keeps a tint (colour 8 bits a channel, share 7 bits), so it costs about 5 bytes a tint plus 14 a character.
// The byte form lives here, with no networking type, so the check and the fuzz harness test it on any Meitou; the shim only forwards to it.
using System.Numerics;
using Meitou.Simulation;

namespace PZA.Weathered.Meitou;

public sealed class TintView
{
    /// <summary>The first byte of the byte form; a reader refuses any other.</summary>
    public const byte Version = 1;

    /// <summary>The snapshot extra's name (known everywhere as pza.weathered:tints).</summary>
    public const string Name = "tints";

    static readonly int SlotCount = Enum.GetValues<Slot>().Length;

    /// <summary>The server world's generation (a new world: the frame forgets what it sent).</summary>
    public long Generation { get; }

    /// <summary>Counts up with each new wear step on the server; a replica keeps the newest it saw between sends.</summary>
    public long Serial { get; }

    /// <summary>The characters, as the frame's Planner takes them (People[i].Key = i + 1).</summary>
    public IReadOnlyList<Planner.Person> People { get; }

    /// <summary>The game's id of each of <see cref="People"/>.</summary>
    public IReadOnlyList<CharacterId> Ids { get; }

    /// <summary>The number of tints (slots) in the view.</summary>
    public int Tints { get; }

    /// <summary>Whether the server's wear is on (its setting and this world's `weathered on|off`); an Off view carries no tints.</summary>
    public bool On { get; }

    public static readonly TintView Empty = new(0, 0, [], []);

    /// <summary>What a server sends while its wear is off, so its players' tints go and `weathered status` says so.</summary>
    public static readonly TintView Off = new(0, 0, [], [], on: false);

    TintView(long generation, long serial, Planner.Person[] people, CharacterId[] ids, bool on = true)
    {
        On = on;
        Generation = generation;
        Serial = serial;
        People = Array.AsReadOnly(people);
        Ids = Array.AsReadOnly(ids);
        Tints = people.Sum(p => p.Slots.Count);
    }

    /// <summary>
    /// The view of <paramref name="plan"/> (what Planner.Plan chose, at most Planner.MaxTargets tints) over <paramref name="people"/> and their
    /// <paramref name="ids"/> (People[i].Key = i + 1), rounded as the engine keeps a tint.
    /// </summary>
    public static TintView Of(IReadOnlyList<Planner.Person> people, IReadOnlyList<CharacterId> ids, IReadOnlyList<Planner.Target> plan, long generation, long serial)
    {
        var byKey = new Dictionary<int, List<(Slot, Vector3, float)>>();
        var order = new List<int>();
        foreach (var t in plan.Take(Planner.MaxTargets))
        {
            if (t.Character < 1 || t.Character > people.Count || t.Character > ids.Count) continue;
            if (!byKey.TryGetValue(t.Character, out var slots))
            {
                byKey[t.Character] = slots = [];
                order.Add(t.Character);
            }
            slots.Add((t.Slot, Colour(t.Colour), Share(t.Share)));
        }
        var outPeople = new Planner.Person[order.Count];
        var outIds = new CharacterId[order.Count];
        for (int i = 0; i < order.Count; i++)
        {
            var p = people[order[i] - 1];
            outPeople[i] = new Planner.Person(i + 1, p.Player, Ground(p.Position), Array.AsReadOnly(byKey[order[i]].ToArray()));
            outIds[i] = ids[order[i] - 1];
        }
        return new TintView(generation, serial, outPeople, outIds);
    }

    /// <summary>Writes the byte form.</summary>
    public static void Write(BinaryWriter w, TintView v)
    {
        w.Write(Version);
        w.Write7BitEncodedInt64(v.Generation);
        w.Write7BitEncodedInt64(v.Serial);
        w.Write((byte)(v.On ? 1 : 0));
        w.Write7BitEncodedInt(v.People.Count);
        for (int i = 0; i < v.People.Count; i++)
        {
            var p = v.People[i];
            w.Write7BitEncodedInt(v.Ids[i].Slot + 1);   // CharacterId.None's slot is -1
            w.Write7BitEncodedInt(v.Ids[i].Generation);
            w.Write((byte)(p.Player ? 1 : 0));
            w.Write(p.Position.X);
            w.Write(p.Position.Z);
            w.Write((byte)p.Slots.Count);
            foreach (var (slot, colour, share) in p.Slots)
            {
                w.Write((byte)slot);
                w.Write(Byte255(colour.X));
                w.Write(Byte255(colour.Y));
                w.Write(Byte255(colour.Z));
                w.Write((byte)Math.Clamp((int)MathF.Round(share * 127f), 0, 127));
            }
        }
    }

    /// <summary>Reads the byte form back; throws InvalidDataException on anything <see cref="Write"/> cannot have written or over the caps.</summary>
    public static TintView Read(BinaryReader r)
    {
        try
        {
            return ReadBody(r);
        }
        catch (FormatException e)
        {
            throw new InvalidDataException("a bad number in a tint view: " + e.Message, e);   // a 7-bit integer longer than it may be
        }
    }

    static TintView ReadBody(BinaryReader r)
    {
        if (r.ReadByte() is var version && version != Version) throw new InvalidDataException($"tint view version {version}, not {Version}");
        long generation = r.Read7BitEncodedInt64();
        long serial = r.Read7BitEncodedInt64();
        byte on = r.ReadByte();
        if (on > 1) throw new InvalidDataException($"tint view switch {on}");
        int count = r.Read7BitEncodedInt();
        if (count < 0 || count > Planner.MaxTargets) throw new InvalidDataException($"{count} characters in a tint view (at most {Planner.MaxTargets})");
        var people = new Planner.Person[count];
        var ids = new CharacterId[count];
        int tints = 0;
        for (int i = 0; i < count; i++)
        {
            int slot = r.Read7BitEncodedInt() - 1;
            int gen = r.Read7BitEncodedInt();
            byte flags = r.ReadByte();
            if (flags > 1) throw new InvalidDataException("unknown character flags in a tint view");
            float x = r.ReadSingle(), z = r.ReadSingle();
            if (!float.IsFinite(x) || !float.IsFinite(z)) throw new InvalidDataException("a non-finite place in a tint view");
            int n = r.ReadByte();
            if (n > SlotCount || (tints += n) > Planner.MaxTargets) throw new InvalidDataException("too many tints in a tint view");
            var slots = new (Slot, Vector3, float)[n];
            for (int k = 0; k < n; k++)
            {
                int s = r.ReadByte();
                if (s >= SlotCount) throw new InvalidDataException($"slot {s} in a tint view");
                var c = new Vector3(r.ReadByte(), r.ReadByte(), r.ReadByte()) / 255f;
                int share = r.ReadByte();
                if (share > 127) throw new InvalidDataException($"share {share} in a tint view");
                slots[k] = ((Slot)s, c, share / 127f);
            }
            people[i] = new Planner.Person(i + 1, flags == 1, new Vector3(x, 0f, z), Array.AsReadOnly(slots));
            ids[i] = new CharacterId(slot, gen);
        }
        if (on == 0 && count > 0) throw new InvalidDataException("an Off tint view with tints");
        return new TintView(generation, serial, people, ids, on == 1);
    }

    static byte Byte255(float c) => (byte)Math.Clamp((int)MathF.Round(WearCore.Unit(c) * 255f), 0, 255);

    static Vector3 Colour(Vector3 c) => new(Byte255(c.X) / 255f, Byte255(c.Y) / 255f, Byte255(c.Z) / 255f);

    static float Share(float s) => Math.Clamp((int)MathF.Round(s * 127f), 0, 127) / 127f;

    static Vector3 Ground(Vector3 p) => new(float.IsFinite(p.X) ? p.X : 0f, 0f, float.IsFinite(p.Z) ? p.Z : 0f);
}

