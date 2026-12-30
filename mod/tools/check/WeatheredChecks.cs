// PZA's Weathered Gear for Meitou: offline check of the built mod (author PZA, GPLv3 or later). Never shipped. It does not start the game.
// 1. Meitou's own manifest reader and rule set (CodeModManifest.Read, CodeModChecks.Check), the entry type, the Settings page's validation.
// 2. The language files staged in lang\: every key, nothing refused.
// 3. Every method of the mod compiled by the JIT against THIS Meitou's assemblies (a game member that moved or was renamed fails here, not
//    in the player's game), and the system built with the release's real types.
// 4. The wear rules, case by case, with the expectations written out by hand (docs/design.md "Rates").
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Content;
using PZA.Weathered.Meitou;
using Strings = PZA.Wildlife.Meitou.Strings;

static class WeatheredChecks
{
    static int s_bad;

    /// <summary>Weathered Gear's own checks; returns how many failed.</summary>
    public static int Run(string dir, CodeModManifest m)
    {
        Console.WriteLine("==== weathered gear");
        Log.Sink = s => Console.WriteLine("  log: " + s);
        foreach (var p in Preset.All) Expect(Preset.Named(p.Name) == p, $"the look '{p.Name}' names a ready-made preset");
        Expect(Preset.Named("nonsense") == Preset.RoadWorn, "an unknown look falls back to Road-Worn");
        Binding();
        Carried();
        Net(dir, m);
        Shader(dir);
        AdminChecks(m);
        Rules();
        return s_bad;
    }

    /// <summary>A save made with the old mod: its file, written by the game's own writer, gives its wear once; bad files leave clean gear.</summary>
    static void Carried()
    {
        Console.WriteLine("== the old mod's save");
        var old = new WearSystem(null) { WorldOn = false };
        old.Store.Wearing(7, Slot.Boots, "Leather Boots").Wear = new Wear { Dust = 0.5f, Grime = 0.25f, Fade = 0.1f };
        var bytes = new MemoryStream();
        old.Write(bytes);
        var writer = typeof(Meitou.Modding.ModContext).Assembly.GetTypes().First(t => t.Name == "ModSaveFile").GetMethod("Write", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        var file = (byte[])writer.Invoke(null, [new List<(string, byte[])> { ("something.else", [1, 2, 3]), (OldSave.System, bytes.ToArray()) }])!;
        string folder = Path.Combine(Path.GetTempPath(), "pza-wildlife-old-" + Environment.ProcessId), at = OldSave.PathIn(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        try
        {
            File.WriteAllBytes(at, file);
            var now = new WearSystem(null);
            Expect(now.TakeOld(at) && now.Store.Count == 1 && !now.WorldOn && now.Store.TryGet(7, Slot.Boots, out var e) && e.Item == "Leather Boots" && MathF.Abs(e.Wear.Dust - 0.5f) < 0.01f,
                "the old mod's wear and its world switch are taken over");
            Expect(File.ReadAllBytes(at).AsSpan().SequenceEqual(file), "the old file is only read");
            File.WriteAllBytes(at, file[..(file.Length / 2)]);
            var cut = new WearSystem(null);
            Expect(!cut.TakeOld(at) && cut.Store.Count == 0 && cut.WorldOn, "a cut file leaves clean gear");
            Expect(!new WearSystem(null).TakeOld(at + ".none"), "no old file: nothing happens");
        }
        finally { Directory.Delete(folder, true); }
        Expect(typeof(Meitou.Simulation.IWorldReady).IsAssignableFrom(typeof(WearSystem)), "WearSystem is told when a world is ready");
    }

    static void Expect(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) s_bad++;
    }

    static void Binding()
    {
        Console.WriteLine("== binding (every method JIT-compiled against this Meitou)");
        int n = 0, bad = 0;
        foreach (var t in typeof(WeatheredMod).Assembly.GetTypes())
            foreach (var mth in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mth.IsAbstract || mth.ContainsGenericParameters) continue;
                try { RuntimeHelpers.PrepareMethod(mth.MethodHandle); n++; }
                catch (Exception e) { bad++; Console.WriteLine($"  cannot bind {t.Name}.{mth.Name}: {e.GetBaseException().Message}"); }
            }
        Expect(bad == 0, $"{n} methods bind ({bad} do not)");
        var sys = new WearSystem(null);
        Expect(sys is Meitou.Simulation.ITickSystem && sys is Meitou.Modding.IModSaveData && sys is Meitou.Simulation.Combat.ICombatHitObserver,
            "WearSystem is a tick system, saves with the game and hears hits");
        Expect(WearSystem.SlotOf("armour") == Slot.Body && WearSystem.SlotOf("head") == Slot.Hat && WearSystem.SlotOf("hip") is null && WearSystem.SlotOf("backpack_attach") == Slot.Backpack,
            "worn sections map to slots (weapons and the grid are left out)");
        Expect(Enum.GetValues<Slot>().Where(s => s != Slot.Other).All(s => WearSystem.AttachOf(s) != Meitou.Data.Characters.AttachSlot.None), "every slot has an engine AttachSlot for its tint");
        Expect(WearSystem.GroundOf(Meitou.Data.World.GroundType.Sand) == Ground.Sand && WearSystem.GroundOf(Meitou.Data.World.GroundType.Mud) == Ground.Swamp
            && WearSystem.GroundOf(Meitou.Data.World.GroundType.Wood) == Ground.Floor && WearSystem.GroundOf(null) == Ground.Dirt, "ground types map to dust");
        Expect(WearSystem.GroundOf((Meitou.Data.World.GroundType)9) == Ground.Ash && (!Enum.TryParse<Meitou.Data.World.GroundType>("Ash", out var ash) || (int)ash == 9), "the Ashlands' ground gives ash");
        Expect(WearSystem.MoveOf(Vector3.Zero, 30) == 0 && WearSystem.MoveOf(new(30, 0, 0), 30) == 1 && WearSystem.MoveOf(new(60, 0, 0), 30) == 1.6f, "standing / walking / running read from the speed");
    }

    /// <summary>
    /// dirt.glsl through this Meitou's own steps: read and test-compiled as at start-up (CharacterSurfaceHooks.Install), then the game's whole character
    /// programs compiled with it, before and after DirtShape's patch. No window, no GPU: the game's shader compiler only.
    /// </summary>
    static void Shader(string dir)
    {
        Console.WriteLine("== dirt shader (this Meitou's own reader and compiler)");
        const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var game = typeof(Meitou.Modding.ModContext).Assembly;
        const string at = "Meitou.Game.Rendering.Characters.";
        var hooks = game.GetType(at + "CharacterSurfaceHooks");
        var source = hooks?.GetNestedType("Source", any);
        if (source is null) { Expect(false, "CharacterSurfaceHooks.Source not found"); return; }
        var ctor = source.GetConstructors(any).OrderByDescending(c => c.GetParameters().Length).First();
        string text = File.ReadAllText(Path.Combine(dir, "dirt.glsl"));
        var given = ctor.GetParameters().Select(p => p.ParameterType != typeof(string) ? null : p.Name!.Contains("mod", StringComparison.OrdinalIgnoreCase) ? "pza.wildlife" : (object)text).ToArray();
        var list = Array.CreateInstance(source, 1);
        list.SetValue(ctor.Invoke(given), 0);
        var refused = (System.Collections.IEnumerable)hooks!.GetMethod("Install", any)!.Invoke(null, [list])!;
        string why = string.Join("; ", refused.Cast<object>());
        Expect(why == "", "dirt.glsl is accepted" + (why == "" ? "" : ": " + why));
        if (why != "") return;

        CompilePrograms(game, "with dirt.glsl");
        string line = DirtShape.Apply();
        Console.WriteLine("  " + line);
        Expect(line.StartsWith("shape: dust settles", StringComparison.Ordinal), "the surface's direction reaches the shader on this Meitou");
        CompilePrograms(game, "with the direction added");
        Expect(DirtShape.Asked > 0, $"the patched text was asked for {DirtShape.Asked} times");
        // the birds' failure path takes off every patch under Wildlife's own id; the dirt's must stay
        new HarmonyLib.Harmony("pza.wildlife").UnpatchAll("pza.wildlife");
        Expect(HarmonyLib.Harmony.GetAllPatchedMethods().Count(x => HarmonyLib.Harmony.GetPatchInfo(x)!.Owners.Contains(DirtShape.PatchId)) == 2,
            "the dirt's two patches outlive Wildlife's own clean-up");
        new HarmonyLib.Harmony(DirtShape.PatchId).UnpatchAll(DirtShape.PatchId);
    }

    static void CompilePrograms(Assembly game, string what)
    {
        const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const string at = "Meitou.Game.Rendering.Characters.";
        var compilerType = game.GetTypes().First(t => t.Name == "GlslProgramCompiler");
        var optionsType = game.GetTypes().First(t => t.Name == "ShaderCompileOptions");
        object options = Activator.CreateInstance(optionsType)!;
        optionsType.GetProperty("UseDiskCache")?.SetValue(options, false);
        optionsType.GetProperty("DepthReversed")?.SetValue(options, true);
        object compiler = compilerType.GetConstructors(any).First(c => c.GetParameters().Length == 1).Invoke([options]);
        var native = compilerType.GetMethod("CompileNative", any)!;
        var shaders = game.GetType(at + "CharacterShaders")!;
        var albedo = game.GetTypes().First(t => t.Name == "GiResolveShaders").GetMethod("WithAlbedo", any)!;
        string Gi(string s) => (string)albedo.Invoke(null, albedo.GetParameters().Select((p, i) => i == 0 ? s : p.ParameterType == typeof(bool) ? true : Type.Missing).ToArray())!;
        void Try(string name, bool fragment, Func<string> make)
        {
            try
            {
                var spirv = (byte[])native.Invoke(compiler, [make(), fragment, options])!;
                Expect(spirv.Length > 1000, $"{name} {what} compiles ({spirv.Length} bytes)");
            }
            catch (Exception e)
            {
                string m = e.GetBaseException().Message;
                Expect(false, $"{name} {what}: {m[..Math.Min(m.Length, 600)]}");
            }
        }
        Try("vertex program", false, () => (string)shaders.GetMethod("Vertex", any, [])!.Invoke(null, null)!);
        Try("colour program", true, () => Gi((string)shaders.GetMethod("Fragment", any, [typeof(bool)])!.Invoke(null, [false])!));
        Try("visibility resolve", true, () => Gi((string)game.GetType(at + "CharacterVisibilityShaders")!.GetMethod("ResolveFragment", any, [])!.Invoke(null, null)!));
    }

    static void Net(string dir, CodeModManifest m)
    {
        Console.WriteLine("== multiplayer (net shim, tint view, focus)");
        Expect(File.Exists(Path.Combine(dir, NetHook.Assembly + ".dll")), $"{NetHook.Assembly}.dll staged at the folder's root (mod parity hashes it)");
        Expect(!m.Assemblies.Any(a => a.StartsWith(NetHook.Assembly, StringComparison.OrdinalIgnoreCase)), "the net shim is not listed in meitou.json's assemblies");
        bool api = NetHook.Available(typeof(Meitou.Modding.ModContext));
        var codecOpen = typeof(Meitou.Simulation.ISnapshotSource).Assembly.GetType("Meitou.Simulation.Network.ISnapshotExtraCodec`1");
        Expect(api == (codecOpen is not null), $"this Meitou {(api ? "has" : "has no")} RegisterSnapshotExtra and {(codecOpen is null ? "no" : "an")} ISnapshotExtraCodec");
        Expect(new WearSystem(null) is Meitou.Simulation.ISnapshotSource, "WearSystem is a snapshot source");
        WeatheredMod.NetRegistered = false;
        Expect(new WearSystem(null).Publish(null!) is null, "nothing is published while the shim has not registered (0.27.0, or a failed shim)");
        if (!api)
        {
            Console.WriteLine("  this Meitou: the shim is never loaded; the mod logs: " + NetHook.NoApiLine);
            Expect(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == NetHook.Assembly), "the shim was never loaded (binding the main assembly did not pull it in)");
        }
        else
        {
            try
            {
                var shim = NetHook.Shim()!;
                int n = 0, bad = 0;
                foreach (var t in shim.GetTypes())
                    foreach (var mth in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (mth.IsAbstract || mth.ContainsGenericParameters) continue;
                        try { RuntimeHelpers.PrepareMethod(mth.MethodHandle); n++; }
                        catch (Exception e) { bad++; Console.WriteLine($"  cannot bind {t.Name}.{mth.Name}: {e.GetBaseException().Message}"); }
                    }
                Expect(bad == 0 && n > 0, $"the shim's {n} methods bind against this Meitou ({bad} do not)");
                var hook = shim.GetType(NetHook.HookType);
                Expect(hook?.GetMethod("Register", new[] { typeof(Meitou.Modding.ModContext) }) is not null, "Hook.Register(ModContext) is there for NetHook.Load");
                var codecType = shim.GetType("PZA.Weathered.Net.TintCodec")!;
                var iface = codecOpen!.MakeGenericType(typeof(TintView));
                Expect(iface.IsAssignableFrom(codecType), "TintCodec is an ISnapshotExtraCodec<TintView>");
                var codec = Activator.CreateInstance(codecType)!;
                var view = SampleView(out _);
                var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) iface.GetMethod("Write")!.Invoke(codec, new object[] { w, view });
                ms.Position = 0;
                var back = (TintView)iface.GetMethod("Read")!.Invoke(codec, new object[] { new BinaryReader(ms) })!;
                Expect(Same(view, back), $"the codec writes and reads a view back ({ms.Length} bytes for {view.People.Count} characters, {view.Tints} tints)");
                var cmdIface = codecOpen.Assembly.GetType("Meitou.Simulation.Network.ICommandCodec`1")!.MakeGenericType(typeof(PzaAdminCommand));
                var adminCodecType = shim.GetType("PZA.Weathered.Net.AdminCodec")!;
                Expect(cmdIface.IsAssignableFrom(adminCodecType), "AdminCodec is an ICommandCodec<PzaAdminCommand>");
                var cmds = Activator.CreateInstance(codecOpen.Assembly.GetType("Meitou.Simulation.Network.ModCommands")!)!;
                var cmdEntryType = codecOpen.Assembly.GetType("Meitou.Simulation.Network.ModCommandType")!;
                var allowType = typeof(Func<,,>).MakeGenericType(typeof(Meitou.Simulation.World), typeof(PzaAdminCommand), typeof(bool));
                var allow = Delegate.CreateDelegate(allowType, shim.GetType(NetHook.HookType)!.GetMethod("Allow")!);
                var cmdEntry = cmdEntryType.GetMethod("Of")!.MakeGenericMethod(typeof(PzaAdminCommand)).Invoke(null, new object[] { m.Id, "admin", Activator.CreateInstance(adminCodecType)!, allow })!;
                cmds.GetType().GetMethod("Add")!.Invoke(cmds, new[] { cmdEntry });
                var sent = new PzaAdminCommand { Tick = 1234, Key = Admin.Key, Args = "reset --yes" };
                var enc = cmds.GetType().GetMethods().First(x => x.Name == "Encode" && x.GetParameters().Length == 1).Invoke(cmds, new object[] { sent });
                Expect(enc is byte[] { Length: > 0 }, $"ModCommands encodes the admin command under '{m.Id}:admin' ({(enc as byte[])?.Length} bytes)");
                var dec = cmds.GetType().GetMethods().First(x => x.Name == "TryDecode");
                var decArgs = new object?[dec.GetParameters().Length];
                decArgs[0] = enc; decArgs[1] = 2;
                bool ok = dec.Invoke(cmds, decArgs) is true;
                var got = decArgs.OfType<PzaAdminCommand>().FirstOrDefault();
                Expect(ok && got is { Tick: 1234, Key: Admin.Key, Args: "reset --yes" }, $"ModCommands decodes it back stamped with the sender's seat ({got?.Args})");
                // the engine's own wrapper, as the hub encodes and a replica decodes
                var extras = Activator.CreateInstance(typeof(Meitou.Simulation.ISnapshotSource).Assembly.GetType("Meitou.Simulation.Network.ModSnapshotExtras")!)!;
                var entryType = extras.GetType().Assembly.GetType("Meitou.Simulation.Network.ModExtraType")!;
                var entry = entryType.GetMethod("Of")!.MakeGenericMethod(typeof(TintView)).Invoke(null, new object[] { m.Id, TintView.Name, codec })!;
                extras.GetType().GetMethod("Add")!.Invoke(extras, new[] { entry });
                var blobs = extras.GetType().GetMethod("Encode")!.Invoke(extras, new object[] { new List<object> { view, "not ours" } })!;
                var decoded = (IReadOnlyList<object>)extras.GetType().GetMethod("Decode")!.Invoke(extras, new[] { blobs })!;
                Expect(decoded.Count == 1 && decoded[0] is TintView d && Same(view, d), $"ModSnapshotExtras encodes our view under '{m.Id}:{TintView.Name}' and decodes it back");
            }
            catch (Exception e)
            {
                Expect(false, "the net shim: " + e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message);
            }
        }

        // the tint view, on any Meitou
        var v = SampleView(out var people);
        Expect(v.Tints <= Planner.MaxTargets && v.Tints > 100, $"a crowd's view is capped at Planner.MaxTargets ({v.Tints} tints of {people.Sum(p => p.Slots.Count)})");
        Expect(v.People.Take(3).All(p => p.Player), "the view keeps the players' characters first");
        var ms2 = new MemoryStream();
        using (var w = new BinaryWriter(ms2, System.Text.Encoding.UTF8, true)) TintView.Write(w, v);
        ms2.Position = 0;
        Expect(Same(v, TintView.Read(new BinaryReader(ms2))), $"TintView round trip ({ms2.Length} bytes, {ms2.Length / Math.Max(1, v.Tints):0.0} bytes a tint)");
        int refused = 0;
        var rng = new Random(7);
        var bytes = ms2.ToArray();
        for (int i = 0; i < 200; i++)
        {
            var b = (byte[])bytes.Clone();
            b[rng.Next(b.Length)] ^= (byte)(1 << rng.Next(8));
            try { var r = TintView.Read(new BinaryReader(new MemoryStream(b.AsSpan(0, rng.Next(b.Length + 1)).ToArray()))); if (r.Tints > Planner.MaxTargets) refused = -9999; }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { refused++; }
        }
        Expect(refused >= 0, $"cut and flipped bytes never give more than MaxTargets tints and only refuse with InvalidData / EndOfStream ({refused} of 200 refused)");
        var replicaPlan = Planner.Plan(v.People, new Vector3(0, 0, 0), WearSystem.NpcReach);
        Expect(replicaPlan.Count <= Planner.MaxTargets && replicaPlan.All(t => t.Character >= 1 && t.Character <= v.Ids.Count), "a replica plans the view with the same Planner, within the cap");

        // focus: one eye is the single-eye plan exactly (single player unchanged); several eyes reach NPCs near any seat
        var eye = new Vector3(100, 0, 100);
        var one = Planner.Plan(people, eye, WearSystem.NpcReach);
        var many = Planner.Plan(people, new[] { eye }, WearSystem.NpcReach);
        Expect(one.SequenceEqual(many), "Planner round one eye = the single-eye plan (single player unchanged)");
        var far = new List<Planner.Person> { Person(1, true, new(0, 0, 0)), Person(2, false, new(5000, 0, 5000)), Person(3, false, new(9000, 0, 9000)) };
        var twoSeats = Planner.Plan(far, new[] { new Vector3(0, 0, 0), new Vector3(5050, 0, 5000) }, WearSystem.NpcReach);
        Expect(twoSeats.Any(t => t.Character == 2) && !twoSeats.Any(t => t.Character == 3), "an NPC near the second seat gets its look, one near no seat does not");
        Expect(WearSystem.Near(new(5000, 0, 5000), new[] { new Vector3(0, 0, 0), new Vector3(5050, 0, 5000) }, WearSystem.NpcReach)
               && !WearSystem.Near(new(9000, 0, 9000), new[] { new Vector3(0, 0, 0) }, WearSystem.NpcReach), "WearSystem.Near reads every anchor");
    }

    static void AdminChecks(CodeModManifest m)
    {
        Console.WriteLine("== admin console command (weathered)");
        var ids = AdminList.Parse("# PZA admins\r\nkey_00112233445566778899aabbccddeeff  # the host\n\n   steam_76561190000000000\n#steam_1\n");
        Expect(ids.SetEquals(new[] { "key_00112233445566778899aabbccddeeff", "steam_76561190000000000" }), $"pza-admins.txt: one identity a line, # comments and blanks ignored ({string.Join(", ", ids)})");
        var tmp = Path.Combine(Path.GetTempPath(), "pza-weathered-admins-" + Environment.ProcessId + ".txt");
        var list = new AdminList(() => tmp);
        if (File.Exists(tmp)) File.Delete(tmp);
        Expect(!list.Contains("steam_1") && list.Count() == 0, "a missing pza-admins.txt means nobody");
        File.WriteAllText(tmp, "steam_1\n");
        Expect(list.Contains("steam_1") && !list.Contains("steam_2") && !list.Contains(null), "the list is read when the file appears");
        File.WriteAllText(tmp, "steam_2   # changed\n");
        File.SetLastWriteTimeUtc(tmp, DateTime.UtcNow.AddSeconds(5));
        Expect(list.Contains("steam_2") && !list.Contains("steam_1"), "the list is re-read when the file changes");
        File.Delete(tmp);
        Expect(!list.Contains("steam_2"), "a deleted list means nobody again");

        Log.Sink = s => Console.WriteLine("  log: " + s);
        var lines = new List<string>();
        Log.Sink = s => { lines.Add(s); Console.WriteLine("  log: " + s); };
        Expect(Admin.Allowed(null!, new PzaAdminCommand { Tick = 1, Key = Admin.Key, Args = "off" }, 0, null, "off"), "seat 0 (the server's own console) is an admin");
        Expect(!Admin.Allowed(null!, new PzaAdminCommand { Tick = 1, Key = Admin.Key, Args = "off" }, 3, "steam_9", "off"), "a seat not on pza-admins.txt is refused");
        Expect(lines.Any(l => l.Contains("admin: refused \"weathered off\" from steam_9 (not on pza-admins.txt)")), "the refusal is logged in the guide's format");
        Expect(Admin.PendingReplies.TryDequeue(out var reply) && reply.Text == "admin command: you are not on this server's PZA admin list", "the refused player is answered at the next inputs phase");

        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) PzaAdminCommand.Write(w, new PzaAdminCommand { Tick = 5, Key = Admin.Key, Args = new string('x', 900) });
        ms.Position = 0;
        var back = PzaAdminCommand.Read(new BinaryReader(ms), 77);
        Expect(back.Tick == 77 && back.Key == Admin.Key && back.Args.Length == PzaAdminCommand.MaxArgs, "the admin command's bytes round-trip (args cut at MaxArgs)");

        var sys = new WearSystem(null);
        var e = sys.Store.Wearing(7, Slot.Boots, "Leather Boots");
        e.Wear = new Wear { Dust = 0.5f, Grime = 0.25f, Fade = 0.1f };
        sys.Store.Wearing(7, Slot.Hat, "Straw Hat");
        lines.Clear();
        Admin.Run(sys, null!, new PzaAdminCommand { Tick = 1, Key = Admin.Key, Args = "off" });
        Expect(!sys.WorldOn && lines.Any(l => l.Contains("admin: single player ran \"weathered off\" -> wear OFF for this world")), "`weathered off` switches the world off and logs who ran it");
        Admin.Run(sys, null!, new PzaAdminCommand { Tick = 1, Key = Admin.Key, Args = "reset" });
        Expect(sys.Store.Count == 2, "`reset` without --yes clears nothing");
        var save = new MemoryStream();
        sys.Write(save);
        save.Position = 0;
        var loaded = new WearSystem(null);
        loaded.Read(save);
        Expect(!loaded.WorldOn && loaded.Store.Count == 2, "on/off is saved with the world after the wear");
        var old = new MemoryStream();
        sys.Store.Write(old);   // a 0.2.0 save: the wear records only
        old.Position = 0;
        var fromOld = new WearSystem(null);
        fromOld.Read(old);
        Expect(fromOld.WorldOn && fromOld.Store.Count == 2, "a 0.2.0 save loads with the world on");
        Admin.Run(sys, null!, new PzaAdminCommand { Tick = 1, Key = Admin.Key, Args = "reset --yes" });
        Expect(sys.Store.Count == 0 && !sys.WorldOn, "`reset --yes` clears the kept wear and leaves on/off");
        Admin.Run(sys, null!, new PzaAdminCommand { Tick = 1, Key = Admin.Key, Args = "on" });
        Expect(sys.WorldOn && Admin.LastResult is { } lr && lr.StartsWith("weathered on: "), "`weathered on` switches it back; status shows the last result");

        var shown = new[] { new WearSystem.ShownCharacter(new Meitou.Simulation.CharacterId(12, 3), "Beep", new[] { (Slot.Boots, "Leather Boots", new Wear { Dust = 0.5f, Grime = 0.25f, Fade = 0.1f }) }) };
        string byName = Admin.Show(shown, "bee"), byId = Admin.Show(shown, "#12.3"), none = Admin.Show(shown, "Ruka");
        Expect(byName == byId && byName.Contains("Boots Leather Boots dust 0.50 grime 0.25 fade 0.10"), "`weathered show` by part of the name or #slot.generation: " + byName);
        Expect(none.Contains("not one of the players' characters"), "`weathered show` of someone else says so");
        Expect(Admin.Help().Contains("pza-admins.txt") && Admin.Help().Contains("reset [--yes]"), "`weathered help` lists the subcommands and the admin file");
        Expect(Strings.Table.Any(t => t.Key == "weathered.cmd.help") && Strings.Table.Any(t => t.Key == "weathered.cmd.summary"), "the help text is in the translatable string table");
        Log.Sink = s => Console.WriteLine("  log: " + s);
    }

    static Planner.Person Person(int key, bool player, Vector3 pos) =>
        new(key, player, pos, Enum.GetValues<Slot>().Where(s => s != Slot.Other).Select(s => (s, new Vector3(0.6f, 0.5f, 0.3f), 0.2f + 0.01f * key)).ToList());

    /// <summary>40 characters (3 players) of 7 slots: 280 tints before the cap.</summary>
    static TintView SampleView(out List<Planner.Person> people)
    {
        people = new List<Planner.Person>();
        var ids = new List<Meitou.Simulation.CharacterId>();
        for (int i = 1; i <= 40; i++)
        {
            people.Add(Person(i, i <= 3, new Vector3(i * 40f, 3f, -i * 20f)));
            ids.Add(new Meitou.Simulation.CharacterId(i * 3, i));
        }
        var plan = Planner.Plan(people, new[] { Vector3.Zero }, WearSystem.NpcReach * 10);
        return TintView.Of(people, ids, plan, 42, 7);
    }

    static bool Same(TintView a, TintView b) =>
        a.Generation == b.Generation && a.Serial == b.Serial && a.Ids.SequenceEqual(b.Ids) && a.People.Count == b.People.Count
        && a.People.Zip(b.People).All(p => p.First.Key == p.Second.Key && p.First.Player == p.Second.Player && p.First.Position == p.Second.Position
            && p.First.Slots.SequenceEqual(p.Second.Slots));

    static Wear Run(Wear w, Exposure e, Slot s, float hours, int steps = 60)
    {
        for (int i = 0; i < steps; i++) w = WearCore.Step(w, e, s, hours / steps, Preset.RoadWorn);
        return w;
    }

    static void Rules()
    {
        Console.WriteLine("== rules (Road-Worn)");
        var p = Preset.RoadWorn;
        var desert = new Exposure { Ground = Ground.Sand, Move = 1, Sun = true };
        var boots = Run(Wear.Clean, desert, Slot.Boots, 6);
        var hat = Run(Wear.Clean, desert, Slot.Hat, 6);
        Expect(boots.Dust > 0.6f && boots.Dust < 0.75f, $"6 h of desert walking: boots dust {boots.Dust:0.00} (expected 0.6-0.75)");
        Expect(hat.Dust < boots.Dust * 0.5f, $"the hat stays cleaner than the boots ({hat.Dust:0.00} vs {boots.Dust:0.00})");
        var storm = Run(Wear.Clean, new Exposure { Ground = Ground.Dirt, Storm = 1, Sun = true }, Slot.Body, 1);
        Expect(storm.Dust > 0.7f, $"1 h standing in a full dust storm: coat dust {storm.Dust:0.00} (> 0.7)");
        Expect(Vector3.Distance(storm.DustColour, Rates.GroundColour(Ground.Sand)) < 0.05f, "storm dust is sand-coloured");
        var rained = Run(boots, new Exposure { Ground = Ground.Sand, Rain = 1 }, Slot.Boots, 2);
        Expect(rained.Dust < boots.Dust * 0.35f, $"2 h of full rain: boots dust {boots.Dust:0.00} -> {rained.Dust:0.00}");
        var waded = Run(boots, new Exposure { Ground = Ground.None, Wade = 0.3f }, Slot.Boots, 0.1f);
        var dryHat = Run(hat, new Exposure { Ground = Ground.None, Wade = 0.3f }, Slot.Hat, 0.1f);
        Expect(waded.Dust < 0.15f && dryHat.Dust > hat.Dust * 0.9f, $"6 min wading knee-deep: boots {boots.Dust:0.00} -> {waded.Dust:0.00}, the hat stays ({hat.Dust:0.00} -> {dryHat.Dust:0.00})");
        // washed up to the depth (user 2026-12-05): shallow 0.3 m, waist 0.95 m, deep 2 m (CharacterCold.WaterState)
        var dusty = new Wear { Dust = 0.7f, Grime = 0.3f, DustColour = Rates.GroundColour(Ground.Sand) };
        float Left(Slot s, float depth) => Run(dusty, new Exposure { Ground = Ground.None, Wade = depth }, s, 0.25f).Dust / 0.7f;
        Expect(Left(Slot.Boots, 0.3f) < 0.05f && Left(Slot.Legs, 0.3f) > 0.65f && Left(Slot.Legs, 0.3f) < 0.8f && Left(Slot.Body, 0.3f) > 0.98f,
            $"shallow water: boots clean ({Left(Slot.Boots, 0.3f):P0} left), legs washed about a quarter ({Left(Slot.Legs, 0.3f):P0} left), the coat dry ({Left(Slot.Body, 0.3f):P0})");
        Expect(Left(Slot.Legs, 0.95f) < 0.1f && Left(Slot.Body, 0.95f) > 0.45f && Left(Slot.Body, 0.95f) < 0.6f && Left(Slot.Hat, 0.95f) > 0.98f,
            $"waist deep: legs clean ({Left(Slot.Legs, 0.95f):P0}), half the coat ({Left(Slot.Body, 0.95f):P0} left), the hat dry ({Left(Slot.Hat, 0.95f):P0})");
        Expect(Enum.GetValues<Slot>().All(s => Left(s, 2.0f) < 0.05f), "deep water (swimming): everything washed");
        var longer = Run(dusty, new Exposure { Ground = Ground.None, Wade = 0.3f }, Slot.Legs, 3f);
        Expect(longer.Dust > 0.7f * 0.65f, $"standing 3 h knee-deep does not wash the dry part of the legs ({longer.Dust:0.00} left of 0.70)");
        var fought = WearCore.Step(Wear.Clean, new Exposure { Ground = Ground.Dirt, Hits = 10 }, Slot.Body, 0.02f, p);
        Expect(fought.Grime > 0.2f && fought.Grime < 0.35f, $"10 hits in a fight: coat grime {fought.Grime:0.00} (0.2-0.35)");
        var slept = Run(fought, new Exposure { Ground = Ground.Floor, Indoors = true, Resting = true }, Slot.Body, 8);
        Expect(slept.Grime < fought.Grime * 0.8f && slept.Grime > fought.Grime * 0.6f, $"a night (8 h) in bed eases grime {fought.Grime:0.00} -> {slept.Grime:0.00}");
        var swamp = Run(Wear.Clean, new Exposure { Ground = Ground.Swamp, Move = 1 }, Slot.Legs, 4);
        Expect(swamp.Grime > 0.25f && swamp.Dust < 0.01f, $"4 h through the Swamp: muddy legs (grime {swamp.Grime:0.00}), no dust");
        var (c0, s0) = WearCore.Tint(Wear.Clean, p);
        var (c1, s1) = WearCore.Tint(boots, p);
        Expect(s0 == 0f && s1 > 0.2f && s1 <= Preset.MaxShare, $"clean boots draw no tint; dusty boots a {s1:0.00} share towards {c1}");
        var sunny = Run(Wear.Clean, new Exposure { Ground = Ground.Rock, Sun = true }, Slot.Hat, 24 * 10);
        Expect(sunny.Fade > 0.25f && sunny.Fade < 0.35f, $"10 game days of daylight: hat fade {sunny.Fade:0.00} (0.25-0.35)");
        var store = new WearStore();
        var e1 = store.Wearing(7, Slot.Body, "Leather Shirt");
        e1.Wear = boots;
        var e2 = store.Wearing(7, Slot.Body, "Samurai Armour");
        Expect(e2.Wear.Dust == 0f, "a different item in the slot starts clean");
    }
}
