// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The player characters' wear, per character (lasting id) and worn slot, with the item it belongs to: a different item in the slot starts
// clean (a new coat is a clean coat). Saved with the game (WearSystem : IModSaveData). Capped: at most MaxEntries items, the oldest dropped.
using System.Numerics;
using System.Text;

namespace PZA.Weathered.Meitou;

public sealed class WearStore
{
    /// <summary>One worn item's record: which item (the game's own key for it) and its wear; Seen = the store's step count when last worn.</summary>
    public sealed class Entry
    {
        public string Item = "";
        public Wear Wear = Wear.Clean;
        public long Seen;
        /// <summary>The game's item object last seen in the slot (this session only, never saved): another object = another item.</summary>
        public object? Instance;
    }

    public const int MaxEntries = 4096;      // 512 characters x 8 slots
    public const int MaxItemKey = 160;
    const uint Magic = 0x57415A50;           // "PZAW"
    const int Version = 1;

    readonly Dictionary<(ulong Owner, Slot Slot), Entry> _items = new();
    long _clock;

    public int Count => _items.Count;
    public IEnumerable<KeyValuePair<(ulong Owner, Slot Slot), Entry>> Items => _items;

    /// <summary>The wear of the item <paramref name="item"/> worn by <paramref name="owner"/> in <paramref name="slot"/>; a new item starts clean.</summary>
    /// <paramref name="instance"/>: the game's item object, when known. A different object with the same record (a fresh copy of the same coat)
    /// is a new item too; after a load the first object seen is adopted with the saved wear.
    public Entry Wearing(ulong owner, Slot slot, string item, Action<string>? count = null, object? instance = null)
    {
        item = Key(item);
        _clock++;
        if (_items.TryGetValue((owner, slot), out var e))
        {
            if (e.Item != item)
            {
                e.Item = item;
                e.Wear = Wear.Clean;
                count?.Invoke("item.changed");
            }
            else if (instance != null && e.Instance != null && !ReferenceEquals(instance, e.Instance))
            {
                e.Wear = Wear.Clean;
                count?.Invoke("item.replaced");
            }
            if (instance != null) e.Instance = instance;
            e.Seen = _clock;
            return e;
        }
        if (_items.Count >= MaxEntries) DropOldest(count);
        e = new Entry { Item = item, Seen = _clock, Instance = instance };
        _items[(owner, slot)] = e;
        count?.Invoke("item.new");
        return e;
    }

    public bool TryGet(ulong owner, Slot slot, out Entry e) => _items.TryGetValue((owner, slot), out e!);

    /// <summary>Drops a character's slot that is now empty (the item taken off: it will be clean or its own when worn again).</summary>
    public void Empty(ulong owner, Slot slot) => _items.Remove((owner, slot));

    /// <summary>Drops every record of characters the game no longer keeps (LastingIds.KeptIds), now and then.</summary>
    public int Forget(Func<ulong, bool> kept)
    {
        var gone = _items.Keys.Where(k => !kept(k.Owner)).ToList();
        foreach (var k in gone) _items.Remove(k);
        return gone.Count;
    }

    void DropOldest(Action<string>? count)
    {
        var oldest = _items.MinBy(p => p.Value.Seen).Key;
        _items.Remove(oldest);
        count?.Invoke("cap.dropped");
    }

    public void Clear() => _items.Clear();

    static string Key(string? item)
    {
        item ??= "";
        if (item.Length > MaxItemKey) item = item[..MaxItemKey];
        return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(item));   // as the save will give it back (a lone surrogate becomes U+FFFD)
    }

    // ---- save: "PZAW", version, count, then per entry: owner u64, slot u8, item (u16 length + UTF-8), dust grime fade f32, colour 3 x u8 ----

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        var list = _items.OrderBy(p => p.Key.Owner).ThenBy(p => p.Key.Slot).Take(MaxEntries).ToList();
        w.Write(list.Count);
        foreach (var (k, e) in list)
        {
            w.Write(k.Owner);
            w.Write((byte)k.Slot);
            var bytes = Encoding.UTF8.GetBytes(e.Item);
            w.Write((ushort)bytes.Length);
            w.Write(bytes);
            w.Write(e.Wear.Dust);
            w.Write(e.Wear.Grime);
            w.Write(e.Wear.Fade);
            w.Write(Byte(e.Wear.DustColour.X));
            w.Write(Byte(e.Wear.DustColour.Y));
            w.Write(Byte(e.Wear.DustColour.Z));
        }
    }

    static byte Byte(float v) => (byte)MathF.Round(WearCore.Unit(v) * 255f);

    /// <summary>
    /// Reads a save's wear. Never throws on bad data: it keeps the good entries before the first bad byte and says why it stopped (null: all
    /// read). Every value is checked: a non-finite or out-of-range wear, an unknown slot, an owner of 0 or an over-long key ends the read.
    /// </summary>
    public string? Read(Stream stream)
    {
        _items.Clear();
        try
        {
            using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            if (r.ReadUInt32() != Magic) return "not a wear record";
            int version = r.ReadInt32();
            if (version != Version) return $"version {version}, this build reads {Version}";
            int n = r.ReadInt32();
            if (n < 0 || n > MaxEntries) return $"{n} entries (at most {MaxEntries})";
            for (int i = 0; i < n; i++)
            {
                ulong owner = r.ReadUInt64();
                byte slot = r.ReadByte();
                int len = r.ReadUInt16();
                if (owner == 0) return $"entry {i}: no owner";
                if (slot > (byte)Slot.Other) return $"entry {i}: slot {slot}";
                if (len > MaxItemKey * 4) return $"entry {i}: item key of {len} bytes";
                var bytes = r.ReadBytes(len);
                if (bytes.Length != len) return $"entry {i}: cut short";
                var wear = new Wear
                {
                    Dust = r.ReadSingle(),
                    Grime = r.ReadSingle(),
                    Fade = r.ReadSingle(),
                    DustColour = new Vector3(r.ReadByte(), r.ReadByte(), r.ReadByte()) / 255f,
                };
                if (!wear.Valid) return $"entry {i}: wear out of range";
                _items[(owner, (Slot)slot)] = new Entry { Item = Key(Encoding.UTF8.GetString(bytes)), Wear = wear };
            }
            return null;
        }
        catch (EndOfStreamException)
        {
            return "cut short";
        }
    }
}
